import { apiFetch } from "@/lib/api-client";
import { fetchAllEmployees, fetchJobRoleOptions } from "@/modules/employees/api/employees";
import { uniqueOnFloorRoleLabels } from "@/lib/on-floor-role";
import { attendanceMeta } from "@/modules/my-team/constants";
import { fetchLeaveCalendarHolidays } from "@/modules/settings/api/leave-calendar";
import type {
  AttendanceType,
  CompanyHoliday,
  MemberScheduleConfig,
  PoolAllocationStatus,
  PoolAllocationType,
  SelectableAttendanceType,
  ShiftType,
  TeamMember,
  TeamMemberProjectAllocation,
  TeamSchedule,
} from "@/modules/my-team/types";

const AVATAR_COLORS = ["#40aaf2", "#8b75c8", "#cf67bd", "#55b7a4", "#ef9b52", "#5a49b8"];

export interface TeamCalendarPayload {
  members: TeamMember[];
  schedule: TeamSchedule;
  configs: Record<string, MemberScheduleConfig>;
  companyHolidays: CompanyHoliday[];
  isPeerTeam?: boolean;
  hasDirectReports?: boolean;
}

interface CalendarResponse {
  isPeerTeam?: boolean;
  hasDirectReports?: boolean;
  members: Array<{
    id: string;
    name: string;
    initials: string;
    designation: string;
    department: string;
    jobRoleName?: string | null;
    jobRoleId?: string | null;
    directReport?: boolean;
    employeeCode?: string | null;
    reportingManagerId?: string | null;
    reportingManagerName?: string | null;
    status?: string | null;
    allocationStatus?: string | null;
    allocationType?: string | null;
    allocationStartDate?: string | null;
    allocationEndDate?: string | null;
    allocatedProjectName?: string | null;
    allocations?: Array<{
      projectId: string;
      projectName: string;
      allocationType: string;
      allocationStartDate: string;
      allocationEndDate: string;
      billability?: string | null;
      memberRole?: string | null;
    }> | null;
  }>;
  entries: Array<{
    employeeId: string;
    date: string;
    attendance?: string | null;
    shift?: string | null;
  }>;
  schedules: Array<{
    employeeId: string;
    workingDays: number[];
    notes?: string | null;
    holidays: Array<{ date: string; name: string; comment?: string | null }>;
  }>;
  companyHolidays?: Array<{
    id?: string;
    date: string;
    name: string;
  }> | null;
}

function avatarColor(id: string): string {
  let hash = 0;
  for (const ch of id) hash = (hash + ch.charCodeAt(0)) % AVATAR_COLORS.length;
  return AVATAR_COLORS[hash];
}

function isAttendance(value: string | null | undefined): value is AttendanceType {
  return value === "onsite" || value === "wfh" || value === "leave";
}

function isShift(value: string | null | undefined): value is ShiftType {
  return value === "Morning" || value === "Afternoon" || value === "Night" || value === "General";
}

function normalizeAllocationType(val?: string | null): PoolAllocationType | undefined {
  if (!val) return undefined;
  return val.toLowerCase().startsWith("shared") ? "Shared" : "Dedicated";
}

function normalizeAllocationStatus(val?: string | null): PoolAllocationStatus | undefined {
  if (val === "On Leave" || val === "Occupied" || val === "Under Shadow" || val === "Free") return val;
  return undefined;
}

type EmployeeOnFloorRoleLookup = {
  nameByEmployeeId: Map<string, string>;
  roleIdByEmployeeId: Map<string, string>;
  billableByEmployeeId: Map<string, string>;
};

let employeeOnFloorRoleById: Promise<EmployeeOnFloorRoleLookup> | null = null;

async function loadEmployeeOnFloorRoleById(): Promise<EmployeeOnFloorRoleLookup> {
  if (!employeeOnFloorRoleById) {
    employeeOnFloorRoleById = fetchAllEmployees()
      .then((rows) => {
        const nameByEmployeeId = new Map<string, string>();
        const roleIdByEmployeeId = new Map<string, string>();
        const billableByEmployeeId = new Map<string, string>();
        for (const row of rows) {
          const role = (row.jobRoleName ?? row.jobRole ?? "").trim();
          if (role) nameByEmployeeId.set(row.id, role);
          const roleId = row.jobRoleId?.trim();
          if (roleId) roleIdByEmployeeId.set(row.id, roleId);
          const billable = (row.billableStatus ?? "").trim();
          if (billable) billableByEmployeeId.set(row.id, billable);
        }
        return { nameByEmployeeId, roleIdByEmployeeId, billableByEmployeeId };
      })
      .catch((error) => {
        employeeOnFloorRoleById = null;
        throw error;
      });
  }
  return employeeOnFloorRoleById;
}

async function attachOnFloorRoles(members: TeamMember[]): Promise<TeamMember[]> {
  if (members.length === 0) return members;
  const needsRosterFields = members.some(
    (member) => !member.jobRoleName || !member.jobRoleId || !member.billableStatus,
  );
  if (!needsRosterFields) return members;

  let lookup: EmployeeOnFloorRoleLookup;
  try {
    lookup = await loadEmployeeOnFloorRoleById();
  } catch (error) {
    if (members.every((member) => member.jobRoleName && member.jobRoleId)) return members;
    throw error;
  }
  return members.map((member) => {
    const jobRoleName = member.jobRoleName ?? lookup.nameByEmployeeId.get(member.id);
    const jobRoleId = member.jobRoleId ?? lookup.roleIdByEmployeeId.get(member.id);
    const billableStatus = member.billableStatus ?? lookup.billableByEmployeeId.get(member.id);
    if (!jobRoleName && !jobRoleId && !billableStatus) return member;
    return {
      ...member,
      ...(jobRoleName ? { jobRoleName } : {}),
      ...(jobRoleId ? { jobRoleId } : {}),
      ...(billableStatus ? { billableStatus } : {}),
    };
  });
}

export const teamDataService = {
  /** Active on-floor role names from master.mst_roles. */
  async getOnFloorRoleNames(): Promise<string[]> {
    try {
      const fromTeam = await apiFetch<string[]>("/api/v1/my-team/on-floor-roles");
      const labels = uniqueOnFloorRoleLabels(fromTeam ?? []);
      if (labels.length > 0) return labels;
    } catch {
      // UAT images built before my-team/on-floor-roles still load via meta/roles.
    }
    try {
      const lookup = await loadEmployeeOnFloorRoleById();
      const fromRoster = uniqueOnFloorRoleLabels(lookup.nameByEmployeeId.values());
      if (fromRoster.length > 0) return fromRoster;
    } catch {
      // fall through to designation catalog
    }
    const catalog = await fetchJobRoleOptions();
    return uniqueOnFloorRoleLabels(catalog.map((row) => row.name));
  },

  async getCalendar(
    from: string,
    to: string,
    scope: "team" | "reportees" | "all" = "reportees",
    allEmployees = false,
  ): Promise<TeamCalendarPayload> {
    const scopeParam = scope ? `&scope=${encodeURIComponent(scope)}` : "";
    const allParam = allEmployees || scope === "all" ? "&all=true" : "";
    const data = await apiFetch<CalendarResponse>(
      `/api/v1/my-team/calendar?from=${encodeURIComponent(from)}&to=${encodeURIComponent(to)}${scopeParam}${allParam}`,
    );

    const members: TeamMember[] = data.members.map((member) => {
      const allocations: TeamMemberProjectAllocation[] = (member.allocations ?? []).map((a) => ({
        projectId: a.projectId,
        projectName: a.projectName,
        allocationType: normalizeAllocationType(a.allocationType) ?? "Dedicated",
        allocationStartDate: a.allocationStartDate.slice(0, 10),
        allocationEndDate: a.allocationEndDate.slice(0, 10),
        billability: a.billability ?? undefined,
        memberRole: a.memberRole ?? undefined,
      }));

      return {
        id: member.id,
        name: member.name,
        initials: member.initials,
        designation: member.designation,
        department: member.department,
        jobRoleName: member.jobRoleName?.trim() || undefined,
        jobRoleId: member.jobRoleId?.trim() || undefined,
        status: "Active",
        avatarColor: avatarColor(member.id),
        directReport: member.directReport !== false,
        employeeCode: member.employeeCode ?? undefined,
        reportingManagerId: member.reportingManagerId ?? undefined,
        reportingManagerName: member.reportingManagerName ?? undefined,
        employeeStatus: member.status ?? undefined,
        allocationStatus: normalizeAllocationStatus(member.allocationStatus),
        allocationType: normalizeAllocationType(member.allocationType),
        allocationStartDate: member.allocationStartDate?.slice(0, 10) ?? undefined,
        allocationEndDate: member.allocationEndDate?.slice(0, 10) ?? undefined,
        allocatedProjectName: member.allocatedProjectName ?? undefined,
        allocations,
      };
    });

    const schedule: TeamSchedule = {};
    for (const member of members) schedule[member.id] = {};
    for (const entry of data.entries) {
      if (!schedule[entry.employeeId]) continue;
      const type = isAttendance(entry.attendance) ? entry.attendance : undefined;
      const shift = isShift(entry.shift) ? entry.shift : undefined;
      if (!type && !shift) continue;
      schedule[entry.employeeId][entry.date] = {
        type,
        title: type ? attendanceMeta[type].label : undefined,
        shift,
      };
    }

    const scheduleByEmployee = new Map(data.schedules.map((row) => [row.employeeId, row]));
    const configs: Record<string, MemberScheduleConfig> = {};
    for (const member of members) {
      const saved = scheduleByEmployee.get(member.id);
      configs[member.id] = {
        workingDays: saved?.workingDays?.length ? saved.workingDays : [1, 2, 3, 4, 5],
        notes: saved?.notes ?? "",
        holidays: (saved?.holidays ?? []).map((holiday) => ({
          date: holiday.date,
          name: holiday.name,
          comment: holiday.comment ?? undefined,
        })),
      };
    }

    const membersWithRoles = await attachOnFloorRoles(members);

    // Map company-wide holidays from Holiday Calendar Master
    let companyHolidays: CompanyHoliday[] = [];
    if (data.companyHolidays && data.companyHolidays.length > 0) {
      companyHolidays = data.companyHolidays.map((h) => ({
        id: h.id,
        date: h.date,
        name: h.name,
      }));
    } else {
      try {
        const calYear = Number(from.slice(0, 4));
        const allHols = await fetchLeaveCalendarHolidays(calYear);
        companyHolidays = allHols.map((h) => ({
          id: h.id,
          date: h.date,
          name: h.name,
        }));
      } catch {
        companyHolidays = [];
      }
    }

    return {
      members: membersWithRoles,
      schedule,
      configs,
      companyHolidays,
      isPeerTeam: data.isPeerTeam,
      hasDirectReports: data.hasDirectReports,
    };
  },

  upsertDays(body: {
    employeeId: string;
    dates: string[];
    attendance?: SelectableAttendanceType;
    shift?: ShiftType;
  }): Promise<boolean> {
    return apiFetch<boolean>("/api/v1/my-team/days", {
      method: "PUT",
      body: JSON.stringify(body),
    });
  },

  saveSchedule(employeeId: string, config: MemberScheduleConfig): Promise<boolean> {
    return apiFetch<boolean>(`/api/v1/my-team/members/${employeeId}/schedule`, {
      method: "PUT",
      body: JSON.stringify({
        workingDays: config.workingDays,
        notes: config.notes ?? "",
        holidays: config.holidays.map((holiday) => ({
          date: holiday.date,
          name: holiday.name,
          comment: holiday.comment ?? null,
        })),
      }),
    });
  },
};

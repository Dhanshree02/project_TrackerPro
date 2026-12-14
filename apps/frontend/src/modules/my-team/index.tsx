// ─── My Team Page ─────────────────────────────────────────────────────────────

import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import {
  CalendarCog,
  ChevronLeft,
  ChevronRight,
  Eye,
  Search,
  UserPlus,
  Users,
  UsersRound,
  X,
  RotateCcw,
} from "lucide-react";
import { AppShell } from "@/components/app-shell";
import { SegmentedControl } from "@/components/ui/segmented-control";
import { SearchableSelect } from "@/components/creatable-catalog-select";
import { usePermissions } from "@/lib/permissions";
import { useRoleContext } from "@/lib/role-context";
import { RowsPerPageSelect } from "@/components/rows-per-page-select";
import { paginateSlice, paginationRange, totalPageCount } from "@/lib/pagination";
import { normalizeOnFloorRole, uniqueOnFloorRoleLabels } from "@/lib/on-floor-role";
import { cn, formatDateDMY } from "@/lib/utils";
import { toast } from "sonner";
import { fetchMyAssignedProjects } from "@/modules/projects/api/project-issues";
import { fetchProjects } from "@/modules/projects/api/projects";
import { requestProjectTeamMemberAllocation } from "@/modules/projects/api/project-team-members";
import {
  fetchReportingManagerCatalog,
  matchesReportingManagerFilter,
  type ApiMetaOption,
} from "@/modules/employees/api/employees";
import { teamDataService, type TeamCalendarPayload } from "./services/teamDataService";
import {
  attendanceMeta,
  CALENDAR_DAY_COL_PX,
  CALENDAR_END_PAD_PX,
  CALENDAR_HEADER_PX,
  CALENDAR_NAME_COL_PX,
  CALENDAR_ROW_PX,
  DEFAULT_SHIFT,
  monthFormatter,
  shiftKeyMap,
  shiftMeta,
  weekdayFormatter,
} from "./constants";
import {
  applyShiftToMemberDates,
  getDateKeysInRange,
  getDayIndicator,
  getMonFriKeys,
  isWeekendDate,
  makeDateKey,
  makeDateKeyFromDate,
  parseDateKey,
} from "./utils";
import type {
  CellRef,
  CompanyHoliday,
  MemberScheduleConfig,
  OpenCell,
  PoolAllocationStatus,
  PoolAllocationType,
  SelectableAttendanceType,
  ShiftType,
  TeamMember,
  TeamMemberProjectAllocation,
  TeamSchedule,
} from "./types";
import { DEFAULT_MEMBER_SCHEDULE_CONFIG } from "./types";
import { CalendarDayCell } from "./components/CalendarDayCell";
import { MemberScheduleDialog } from "./components/MemberScheduleDialog";
import { Legend, ShiftChipLegend } from "./components/Legend";
import { PresenceCard, type ActiveFilter } from "./components/PresenceCard";
import { ShiftCoverageCard } from "./components/ShiftCoverageCard";

type Roster = "team" | "reportees" | "all";

const rosterTabs = [
  { code: "my-team", name: "My Peers", scope: "team" },
  { code: "my-reportees", name: "Direct Reportees", scope: "reportees" },
  { code: "all-employees", name: "All Employees", scope: "all" },
] as const satisfies ReadonlyArray<{ code: string; name: string; scope: Roster }>;

function rosterCacheKey(month: Date, scope: Roster) {
  return `${month.getFullYear()}-${month.getMonth()}:${scope}`;
}

function getMemberLiveAllocationStatus(
  member: TeamMember,
  schedule: TeamSchedule,
  todayKey: string,
): PoolAllocationStatus {
  const todayEvent = schedule[member.id]?.[todayKey];
  if (todayEvent?.type === "leave" || member.employeeStatus === "On Leave") {
    return "On Leave";
  }
  const activeAllocations = member.allocations?.filter((a) => a.allocationEndDate >= todayKey) ?? [];
  if (activeAllocations.length > 0) {
    const hasRegularProject = activeAllocations.some(
      (a) => a.memberRole !== "ShadowTeam",
    );
    return hasRegularProject ? "Occupied" : "Under Shadow";
  }
  if (member.allocationEndDate && member.allocationEndDate >= todayKey) {
    return member.allocationStatus === "Under Shadow" ? "Under Shadow" : "Occupied";
  }
  if (member.allocationStatus === "Occupied" || member.allocationStatus === "Under Shadow") {
    return member.allocationStatus;
  }
  return "Free";
}

function billableBucket(status?: string | null): "Billable" | "Non-Billable" {
  const billable = (status ?? "").trim().toLowerCase();
  if (billable === "billable") return "Billable";
  return "Non-Billable";
}

type ToolbarSkip = "department" | "role" | "reportingManager" | "status" | "type" | "billable";

/** Keep a dropdown's own choice out of the check so the other values in the list stay selectable. */
function memberMatchesToolbar(
  member: TeamMember,
  args: {
    roster: Roster;
    searchQuery: string;
    deptFilter: string;
    onFloorRoleFilter: string;
    reportingManagerFilter: string;
    reportingManagerCatalog: ApiMetaOption[];
    allocStatusFilter: "" | PoolAllocationStatus;
    allocTypeFilter: "" | PoolAllocationType;
    billableFilter: "" | "Billable" | "Non-Billable";
    liveStatus: PoolAllocationStatus;
    skip?: ToolbarSkip;
  },
): boolean {
  if (args.roster !== "team") {
    if (args.skip !== "department" && args.deptFilter && member.department !== args.deptFilter) return false;
    if (
      args.skip !== "role" &&
      args.onFloorRoleFilter &&
      normalizeOnFloorRole(member.jobRoleName) !== normalizeOnFloorRole(args.onFloorRoleFilter)
    ) {
      return false;
    }
    if (
      args.skip !== "reportingManager" &&
      args.reportingManagerFilter &&
      !matchesReportingManagerFilter(
        member.reportingManagerId,
        member.reportingManagerName,
        args.reportingManagerFilter,
        args.reportingManagerCatalog,
      )
    ) {
      return false;
    }
    const statusFilter = args.roster === "reportees" && args.allocStatusFilter === "On Leave" ? "" : args.allocStatusFilter;
    if (args.skip !== "status" && statusFilter && args.liveStatus !== statusFilter) return false;
    if (args.skip !== "type" && args.allocTypeFilter && member.allocationType !== args.allocTypeFilter) return false;
    if (args.skip !== "billable" && args.billableFilter) {
      if (billableBucket(member.billableStatus) !== args.billableFilter) return false;
    }
  }

  const q = args.searchQuery.trim().toLowerCase();
  if (q) {
    const hay = [
      member.name,
      member.employeeCode,
      member.department,
      member.designation,
      member.jobRoleName,
      member.reportingManagerName,
      member.allocatedProjectName,
      args.liveStatus,
      member.allocationType,
    ]
      .filter(Boolean)
      .join(" ")
      .toLowerCase();
    if (!hay.includes(q)) return false;
  }
  return true;
}

function resolveDayAllocation(
  member: TeamMember,
  dateKey: string,
): TeamMemberProjectAllocation | undefined {
  if (member.allocations && member.allocations.length > 0) {
    const match = member.allocations.find(
      (a) => a.allocationStartDate <= dateKey && dateKey <= a.allocationEndDate,
    );
    if (match) return match;
  }
  if (
    member.allocationStartDate &&
    member.allocationEndDate &&
    member.allocationStartDate <= dateKey &&
    dateKey <= member.allocationEndDate
  ) {
    return {
      projectId: member.id,
      projectName: member.allocatedProjectName || "Assigned Project",
      allocationType: member.allocationType || "Dedicated",
      allocationStartDate: member.allocationStartDate,
      allocationEndDate: member.allocationEndDate,
    };
  }
  return undefined;
}

function TeamAllocationStatusBadge({
  status,
  compact = false,
}: {
  status: PoolAllocationStatus;
  compact?: boolean;
}) {
  const styles: Record<PoolAllocationStatus, string> = {
    Occupied: "border-amber-500/35 bg-amber-500/12 text-amber-700 dark:text-amber-400",
    "Under Shadow": "border-violet-500/35 bg-violet-500/12 text-violet-700 dark:text-violet-300",
    Free: "border-emerald-500/35 bg-emerald-500/12 text-emerald-700 dark:text-emerald-400",
    "On Leave": "border-rose-500/35 bg-rose-500/12 text-rose-700 dark:text-rose-400",
  };
  return (
    <span
      className={cn(
        "inline-flex items-center rounded-full border font-semibold tracking-wide shadow-2xs whitespace-nowrap",
        compact ? "px-1.5 py-0 text-[9.5px] leading-[15px]" : "px-2.5 py-0.5 text-[11px]",
        styles[status],
      )}
    >
      {status}
    </span>
  );
}

function TeamAllocationTypeBadge({
  type,
  compact = false,
}: {
  type?: PoolAllocationType;
  compact?: boolean;
}) {
  if (!type) return null;
  return (
    <span
      className={cn(
        "inline-flex items-center rounded-full border font-semibold whitespace-nowrap",
        compact ? "px-1.5 py-0 text-[9px] leading-[15px]" : "px-2.5 py-0.5 text-[11px]",
        type === "Dedicated"
          ? "border-indigo-500/30 bg-indigo-500/10 text-indigo-700 dark:text-indigo-300"
          : "border-sky-500/30 bg-sky-500/10 text-sky-700 dark:text-sky-300",
      )}
    >
      {type}
    </span>
  );
}

function TeamWorkloadTasksModal({
  member,
  liveStatus,
  onClose,
}: {
  member: TeamMember;
  liveStatus: PoolAllocationStatus;
  onClose: () => void;
}) {
  const isOnLeave = liveStatus === "On Leave";
  const allocations: TeamMemberProjectAllocation[] = useMemo(() => {
    if (member.allocations && member.allocations.length > 0) return member.allocations;
    if (member.allocationStartDate && member.allocationEndDate) {
      return [
        {
          projectId: member.id,
          projectName: member.allocatedProjectName || "Assigned Project",
          allocationType: member.allocationType || "Dedicated",
          allocationStartDate: member.allocationStartDate,
          allocationEndDate: member.allocationEndDate,
        },
      ];
    }
    return [];
  }, [member]);

  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center p-4">
      <div className="absolute inset-0 bg-black/40 backdrop-blur-[1px]" onClick={onClose} />
      <div
        className="relative w-full max-w-2xl rounded-xl border border-border bg-card p-6 shadow-2xl animate-in fade-in zoom-in-95 duration-150"
        onClick={(e) => e.stopPropagation()}
      >
        <div className="flex items-center justify-between border-b border-border pb-4 mb-5">
          <h2 className="text-base font-semibold text-foreground">
            {member.name} — Workload & Tasks
          </h2>
          <button
            type="button"
            onClick={onClose}
            className="rounded-md p-1 text-muted-foreground hover:bg-accent transition-colors"
          >
            <X className="h-5 w-5" />
          </button>
        </div>

        <div className="grid gap-6 md:grid-cols-3">
          <div className="space-y-4">
            <div className="flex items-center gap-3 rounded-lg border border-border bg-accent/25 p-3">
              <div
                className="flex h-10 w-10 shrink-0 items-center justify-center rounded-full text-xs font-bold text-white shadow-2xs"
                style={{ backgroundColor: member.avatarColor }}
              >
                {member.initials}
              </div>
              <div className="min-w-0">
                <div className="text-sm font-semibold truncate">{member.name}</div>
                <div className="text-[11px] text-muted-foreground">
                  {member.department || "—"} · {member.designation || "—"}
                </div>
                {member.employeeCode && (
                  <div className="text-[11px] text-muted-foreground font-mono">
                    {member.employeeCode}
                  </div>
                )}
                <div className="mt-1.5 flex flex-wrap items-center gap-1">
                  <TeamAllocationStatusBadge status={liveStatus} />
                  {member.allocationType && (
                    <TeamAllocationTypeBadge type={member.allocationType} />
                  )}
                </div>
                {isOnLeave && allocations.length > 0 && (
                  <div className="mt-1 text-[10px] text-muted-foreground">
                    Assigned to project (overridden by Leave today)
                  </div>
                )}
              </div>
            </div>
          </div>

          <div className="md:col-span-2 space-y-3">
            <h4 className="text-sm font-semibold tracking-wide text-muted-foreground">
              Active Project Allocation
            </h4>
            {allocations.length > 0 ? (
              <div className="space-y-2.5 max-h-[260px] overflow-y-auto pr-1">
                {allocations.map((alloc, idx) => (
                  <div
                    key={`${alloc.projectId}-${idx}`}
                    className="rounded-lg border border-border bg-card p-4 space-y-2"
                  >
                    <div className="flex flex-wrap items-center justify-between gap-2">
                      <div className="text-sm font-semibold text-foreground">
                        {alloc.projectName}
                      </div>
                      <TeamAllocationTypeBadge type={alloc.allocationType} />
                    </div>
                    <div className="text-xs text-muted-foreground">
                      <span className="font-medium text-foreground">Allocation Duration: </span>
                      {formatDateDMY(alloc.allocationStartDate)} → {formatDateDMY(alloc.allocationEndDate)}
                    </div>
                  </div>
                ))}
              </div>
            ) : (
              <p className="text-sm text-muted-foreground">
                No active project allocation. Resource is currently free.
              </p>
            )}
          </div>
        </div>
      </div>
    </div>
  );
}

function TeamRequestAllocationModal({
  member,
  colleagues,
  onClose,
  onSubmitted,
}: {
  member: TeamMember;
  colleagues: TeamMember[];
  onClose: () => void;
  onSubmitted?: () => void;
}) {
  const isIntern =
    (member.employeeCode ?? "").toUpperCase().startsWith("TKI-") ||
    (member.designation ?? "").toLowerCase().includes("intern") ||
    (member.jobRoleName ?? "").toLowerCase().includes("intern");

  const [projectId, setProjectId] = useState("");
  const [projects, setProjects] = useState<Array<{ id: string; name: string; projectCode?: string | null }>>([]);
  const [loadingProjects, setLoadingProjects] = useState(true);
  const [resourceType, setResourceType] = useState<"Dedicated" | "Shared Resource">(
    isIntern ? "Shared Resource" : "Dedicated",
  );
  const [billability, setBillability] = useState<"Billable" | "Non-Billable">(
    isIntern ? "Non-Billable" : "Billable",
  );
  const [startDate, setStartDate] = useState("");
  const [endDate, setEndDate] = useState("");
  const [comment, setComment] = useState("");
  const [submitting, setSubmitting] = useState(false);
  const [taggedPeople, setTaggedPeople] = useState<TeamMember[]>([]);
  const [mentionQuery, setMentionQuery] = useState<string | null>(null);
  const [mentionIndex, setMentionIndex] = useState(-1);
  const [showDropdown, setShowDropdown] = useState(false);
  const [dropdownPosition, setDropdownPosition] = useState({ top: 0, left: 0 });

  const textareaRef = useRef<HTMLTextAreaElement>(null);
  const managerDisplay = member.reportingManagerName?.trim() || "Reporting Manager";

  useEffect(() => {
    let active = true;
    setLoadingProjects(true);
    Promise.all([
      fetchMyAssignedProjects().catch(() => []),
      fetchProjects({ perPage: 200 }).then((r) => r.items ?? []).catch(() => []),
    ])
      .then(([assigned, all]) => {
        if (!active) return;
        const map = new Map<string, { id: string; name: string; projectCode?: string | null }>();
        [...assigned, ...all].forEach((p) => {
          if (p?.id && p?.name && !map.has(p.id)) {
            map.set(p.id, { id: p.id, name: p.name, projectCode: p.projectCode });
          }
        });
        const sorted = Array.from(map.values()).sort((a, b) => a.name.localeCompare(b.name));
        setProjects(sorted);
      })
      .finally(() => {
        if (active) setLoadingProjects(false);
      });
    return () => {
      active = false;
    };
  }, []);

  const filteredPeople = useMemo(() => {
    if (mentionQuery === null) return [];
    return colleagues
      .filter((p) => {
        return (
          p.name.toLowerCase().includes(mentionQuery.toLowerCase()) &&
          !taggedPeople.some((tp) => tp.id === p.id)
        );
      })
      .slice(0, 5);
  }, [mentionQuery, taggedPeople, colleagues]);

  const handleTextareaChange = (e: React.ChangeEvent<HTMLTextAreaElement>) => {
    const value = e.target.value;
    setComment(value);

    const selectionStart = e.target.selectionStart;
    const beforeCursor = value.slice(0, selectionStart);
    const match = beforeCursor.match(/@(\w*)$/);
    if (match) {
      setMentionQuery(match[1]);
      setShowDropdown(true);
      if (textareaRef.current) {
        const textLines = beforeCursor.split("\n");
        const currentLine = textLines.length;
        const currentCol = textLines[textLines.length - 1].length;
        setDropdownPosition({
          top: currentLine * 20 + 35,
          left: Math.min(250, currentCol * 8 + 10),
        });
      }
    } else {
      setShowDropdown(false);
      setMentionQuery(null);
    }
  };

  const handleSelectPerson = (person: TeamMember) => {
    if (!textareaRef.current) return;
    const value = comment;
    const selectionStart = textareaRef.current.selectionStart;
    const beforeCursor = value.slice(0, selectionStart);
    const afterCursor = value.slice(selectionStart);

    const newBeforeCursor = beforeCursor.replace(/@(\w*)$/, `@${person.name} `);
    const newValue = newBeforeCursor + afterCursor;

    setComment(newValue);
    setTaggedPeople((prev) => {
      if (prev.some((p) => p.id === person.id)) return prev;
      return [...prev, person];
    });
    setShowDropdown(false);
    setMentionQuery(null);

    setTimeout(() => {
      if (textareaRef.current) {
        textareaRef.current.focus();
        const newCursorPos = newBeforeCursor.length;
        textareaRef.current.setSelectionRange(newCursorPos, newCursorPos);
      }
    }, 0);
  };

  const handleKeyDown = (e: React.KeyboardEvent<HTMLTextAreaElement>) => {
    if (showDropdown && filteredPeople.length > 0) {
      if (e.key === "ArrowDown") {
        e.preventDefault();
        setMentionIndex((prev) => (prev + 1) % filteredPeople.length);
      } else if (e.key === "ArrowUp") {
        e.preventDefault();
        setMentionIndex((prev) => (prev - 1 + filteredPeople.length) % filteredPeople.length);
      } else if (e.key === "Enter" || e.key === "Tab") {
        e.preventDefault();
        const selected = filteredPeople[mentionIndex >= 0 ? mentionIndex : 0];
        if (selected) handleSelectPerson(selected);
      } else if (e.key === "Escape") {
        e.preventDefault();
        setShowDropdown(false);
        setMentionQuery(null);
      }
    }
  };

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!projectId) {
      toast.error("Please select a project");
      return;
    }
    if (!startDate || !endDate) {
      toast.error("Please enter both start and end dates");
      return;
    }
    if (new Date(startDate) > new Date(endDate)) {
      toast.error("Start date cannot be after end date");
      return;
    }
    setSubmitting(true);
    try {
      const created = await requestProjectTeamMemberAllocation(projectId, {
        employeeId: member.id,
        allocationStartDate: startDate,
        allocationEndDate: endDate,
        billability,
        resourceType,
        isTeamLead: false,
        isShadowTeam: isIntern,
        notes: comment.trim() || undefined,
        requireReportingManagerApproval: true,
      });
      if (created.status === "Approved") {
        toast.success(`${member.name} has been added to ${created.projectName || "the project team"}!`);
      } else {
        toast.success(
          `Allocation request for ${member.name} sent to ${created.approverName || managerDisplay}!`,
        );
      }
      onSubmitted?.();
      onClose();
    } catch (err) {
      toast.error(err instanceof Error ? err.message : "Failed to send allocation request");
    } finally {
      setSubmitting(false);
    }
  };

  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center p-4">
      <div className="absolute inset-0 bg-black/40 backdrop-blur-[1px]" onClick={onClose} />
      <div
        className="relative w-full max-w-lg rounded-xl border border-border bg-card p-6 shadow-2xl animate-in fade-in zoom-in-95 duration-150"
        onClick={(e) => e.stopPropagation()}
      >
        <div className="flex items-center justify-between border-b border-border pb-4">
          <div>
            <h2 className="text-base font-semibold text-foreground">Request Allocation</h2>
            <p className="text-xs text-muted-foreground">
              Request allocation of {member.name}
              {member.employeeCode ? ` (ID: ${member.employeeCode})` : ""}
            </p>
          </div>
          <button
            type="button"
            onClick={onClose}
            className="rounded-md p-1 text-muted-foreground hover:bg-accent transition-colors"
          >
            <X className="h-5 w-5" />
          </button>
        </div>

        <div className="my-4 rounded-lg bg-primary/5 border border-primary/10 p-3.5 flex items-center justify-between">
          <div>
            <div className="text-[10px] uppercase font-bold tracking-wider text-primary/80">
              Routing To:
            </div>
            <div className="mt-0.5 text-sm font-semibold text-foreground">
              {managerDisplay}
            </div>
            <div className="text-[11px] text-muted-foreground font-medium">
              Reporting Manager Action Center
            </div>
          </div>
          <span className="inline-flex rounded-full bg-primary/10 px-2 py-0.5 text-[10px] font-medium text-primary">
            Auto-Routed
          </span>
        </div>

        <form autoComplete="off" onSubmit={(e) => void handleSubmit(e)} className="space-y-4">
          <div className="block">
            <span className="mb-1 block text-xs font-medium text-muted-foreground">
              Project <span className="text-destructive">*</span>
            </span>
            <SearchableSelect
              value={projectId}
              onChange={setProjectId}
              disabled={loadingProjects}
              placeholder={loadingProjects ? "Loading projects..." : "Select project..."}
              options={projects.map((p) => ({
                value: p.id,
                label: p.projectCode ? `${p.name} (${p.projectCode})` : p.name,
              }))}
            />
          </div>

          <div className="grid grid-cols-1 sm:grid-cols-2 gap-3">
            <div className="block">
              <span className="mb-1 block text-xs font-medium text-muted-foreground">
                Resource Type
              </span>
              <SearchableSelect
                value={resourceType}
                onChange={(v) => setResourceType((v || "Dedicated") as "Dedicated" | "Shared Resource")}
                clearable={false}
                options={[
                  { value: "Dedicated", label: "Dedicated" },
                  { value: "Shared Resource", label: "Shared Resource" },
                ]}
              />
            </div>
            <div className="block">
              <span className="mb-1 block text-xs font-medium text-muted-foreground">
                Billability
              </span>
              <SearchableSelect
                value={billability}
                onChange={(v) => setBillability((v || "Billable") as "Billable" | "Non-Billable")}
                clearable={false}
                options={[
                  { value: "Billable", label: "Billable" },
                  { value: "Non-Billable", label: "Non-Billable" },
                ]}
              />
            </div>
          </div>

          <div className="grid grid-cols-1 sm:grid-cols-2 gap-3">
            <label className="block">
              <span className="mb-1 block text-xs font-medium text-muted-foreground">
                Start Date
              </span>
              <input
                autoComplete="off"
                type="date"
                value={startDate}
                onChange={(e) => setStartDate(e.target.value)}
                className="h-9 w-full rounded-md border border-input bg-card px-3 text-sm text-foreground outline-none focus:ring-1 focus:ring-ring"
                required
              />
            </label>
            <label className="block">
              <span className="mb-1 block text-xs font-medium text-muted-foreground">End Date</span>
              <input
                autoComplete="off"
                type="date"
                value={endDate}
                onChange={(e) => setEndDate(e.target.value)}
                className="h-9 w-full rounded-md border border-input bg-card px-3 text-sm text-foreground outline-none focus:ring-1 focus:ring-ring"
                required
              />
            </label>
          </div>

          <div className="relative">
            <label className="block">
              <span className="mb-1 block text-xs font-medium text-muted-foreground">
                Comments (Type @ to tag team members)
              </span>
              <textarea
                autoComplete="off"
                ref={textareaRef}
                value={comment}
                onChange={handleTextareaChange}
                onKeyDown={handleKeyDown}
                placeholder="Type @ to tag people from the directory..."
                className="w-full rounded-md border border-input bg-card p-3 text-sm text-foreground outline-none focus:ring-1 focus:ring-ring min-h-[100px] resize-none"
              />
            </label>

            {showDropdown && filteredPeople.length > 0 && (
              <div
                className="absolute z-50 w-56 rounded-md border border-border bg-popover text-popover-foreground shadow-lg overflow-hidden py-1"
                style={{ top: `${dropdownPosition.top}px`, left: `${dropdownPosition.left}px` }}
              >
                {filteredPeople.map((p, idx) => (
                  <button
                    key={p.id}
                    type="button"
                    onClick={() => handleSelectPerson(p)}
                    onMouseEnter={() => setMentionIndex(idx)}
                    className={cn(
                      "w-full text-left px-3 py-1.5 text-xs flex items-center gap-2 hover:bg-accent hover:text-accent-foreground",
                      (mentionIndex === idx || (mentionIndex === -1 && idx === 0)) &&
                        "bg-accent text-accent-foreground",
                    )}
                  >
                    <span
                      className="flex h-5 w-5 shrink-0 items-center justify-center rounded-full text-[9px] font-bold text-white"
                      style={{ backgroundColor: p.avatarColor }}
                    >
                      {p.initials}
                    </span>
                    <span className="truncate">{p.name}</span>
                  </button>
                ))}
              </div>
            )}
          </div>

          {taggedPeople.length > 0 && (
            <div>
              <span className="block text-xs font-medium text-muted-foreground mb-1.5">
                Tagged CC's ({taggedPeople.length}):
              </span>
              <div className="flex flex-wrap gap-1.5">
                {taggedPeople.map((p) => (
                  <span
                    key={p.id}
                    className="inline-flex items-center gap-1.5 rounded-full border border-primary/20 bg-primary/5 px-2.5 py-0.5 text-xs text-primary font-medium shadow-xs"
                  >
                    <span>{p.name}</span>
                    <button
                      type="button"
                      onClick={() => setTaggedPeople((prev) => prev.filter((item) => item.id !== p.id))}
                      className="ml-1 rounded-full p-0.5 hover:bg-primary/10 text-primary/70 hover:text-primary transition-colors"
                    >
                      <X className="h-3 w-3" />
                    </button>
                  </span>
                ))}
              </div>
            </div>
          )}

          <div className="flex items-center justify-end gap-2 border-t border-border pt-4 mt-2">
            <button
              type="button"
              onClick={onClose}
              disabled={submitting}
              className="rounded-md border border-input bg-card px-4 py-2 text-sm font-medium text-foreground hover:bg-accent transition-colors disabled:opacity-50"
            >
              Cancel
            </button>
            <button
              type="submit"
              disabled={submitting || !projectId}
              className="rounded-md bg-primary px-4 py-2 text-sm font-medium text-primary-foreground hover:bg-primary/90 shadow-sm transition-all disabled:opacity-50 disabled:cursor-not-allowed"
            >
              {submitting ? "Sending..." : "Send Request"}
            </button>
          </div>
        </form>
      </div>
    </div>
  );
}

export function MyTeamPage() {
  const { permissions, canView, canManage } = usePermissions();
  const { user, isDhanshree } = useRoleContext();
  const isAdmin = user.role.toLowerCase() === "admin";

  const [roster, setRoster] = useState<Roster>(() => {
    try {
      const saved = sessionStorage.getItem("pms_active_roster") as Roster | null;
      if (saved && (saved === "team" || saved === "reportees" || saved === "all")) return saved;
    } catch {
      // ignore
    }
    return "team";
  });
  const [hasDirectReports, setHasDirectReports] = useState<boolean | null>(null);
  const userHasPickedRoster = useRef(false);

  const hasChildRosterConfig = useMemo(() => {
    return permissions.some((p) => {
      const id = p.itemId?.toLowerCase();
      return (
        id === "b1e81c2a-34de-4dd4-b1f3-47387b8ed52b" ||
        id === "552f9f86-4eb0-473a-8e39-9863cfefcea4" ||
        id === "9854b7f3-0001-4000-8000-000000000001"
      );
    });
  }, [permissions]);

  const isPeerTeamView = roster === "team";
  const activeRosterCode =
    roster === "all" ? "all-employees" : roster === "team" ? "9854b7f3-0001-4000-8000-000000000001" : "my-reportees";

  const canManageActiveRoster =
    roster === "reportees" &&
    (isAdmin ||
      isDhanshree ||
      hasDirectReports === true ||
      (hasChildRosterConfig
        ? canManage("my-reportees")
        : canManage("my-reportees") || canManage("team-dashboard")));

  const visibleRosterTabs = useMemo(() => {
    return rosterTabs.filter((tab) => {
      if (tab.scope === "team") {
        if (isAdmin || isDhanshree) return true;
        return (
          canView("9854b7f3-0001-4000-8000-000000000001") ||
          canView("my-team-tab") ||
          canView("team-roster") ||
          canView("team-dashboard") ||
          canView("my-team")
        );
      }
      if (tab.scope === "reportees") {
        // A person with no one reporting to them does not get this tab.
        if (hasDirectReports === false) return false;
        // Someone who is a reporting manager sees their own people even when the role
        // leaves the My Reportees choice empty.
        if (hasDirectReports === true) return true;
        if (isAdmin || isDhanshree) return true;
        return canView("my-reportees") || canView("b1e81c2a-34de-4dd4-b1f3-47387b8ed52b");
      }
      if (tab.scope === "all") {
        if (isAdmin || isDhanshree) return true;
        return canView("all-employees") || canView("552f9f86-4eb0-473a-8e39-9863cfefcea4");
      }
      return false;
    });
  }, [isAdmin, isDhanshree, canView, hasDirectReports]);

  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(15);
  const [teamMembers, setTeamMembers] = useState<TeamMember[]>([]);
  const [teamSchedule, setTeamSchedule] = useState<TeamSchedule>({});
  const [memberConfigs, setMemberConfigs] = useState<Record<string, MemberScheduleConfig>>({});
  const [companyHolidays, setCompanyHolidays] = useState<CompanyHoliday[]>([]);
  const [isPeerTeam, setIsPeerTeam] = useState(false);
  const [loading, setLoading] = useState(true);

  // ── UI state ─────────────────────────────────────────────────────────────────
  const [selectedMonth, setSelectedMonth] = useState(() => {
    const now = new Date();
    return new Date(now.getFullYear(), now.getMonth(), 1);
  });

  const [scheduleDialogMember, setScheduleDialogMember] = useState<TeamMember | null>(null);
  const [workloadMember, setWorkloadMember] = useState<TeamMember | null>(null);
  const [allocRequestMember, setAllocRequestMember] = useState<TeamMember | null>(null);

  const [searchQuery, setSearchQuery] = useState("");
  const [deptFilter, setDeptFilter] = useState("");
  const [onFloorRoleFilter, setOnFloorRoleFilter] = useState("");
  const [reportingManagerFilter, setReportingManagerFilter] = useState("");
  const [reportingManagerCatalog, setReportingManagerCatalog] = useState<ApiMetaOption[]>([]);
  const [allocStatusFilter, setAllocStatusFilter] = useState<"" | PoolAllocationStatus>("");
  const [allocTypeFilter, setAllocTypeFilter] = useState<"" | PoolAllocationType>("");
  const [billableFilter, setBillableFilter] = useState<"" | "Billable" | "Non-Billable">("Billable");

  useEffect(() => {
    let active = true;
    fetchReportingManagerCatalog()
      .then((rows) => {
        if (active) setReportingManagerCatalog(rows);
      })
      .catch(() => {
        if (active) setReportingManagerCatalog([]);
      });
    return () => {
      active = false;
    };
  }, []);

  const [activeFilter, setActiveFilter] = useState<ActiveFilter>({ kind: "all" });
  const [openCell, setOpenCell] = useState<OpenCell>(null);
  const teamCalendarRef = useRef<HTMLDivElement>(null);
  const [focusedCell, setFocusedCell] = useState<CellRef | null>(null);
  const [rangeAnchor, setRangeAnchor] = useState<CellRef | null>(null);
  const [lastUsedShift, setLastUsedShift] = useState<ShiftType | null>(null);

  // ── Derived calendar values ──────────────────────────────────────────────────
  const year = selectedMonth.getFullYear();
  const monthIndex = selectedMonth.getMonth();
  const daysInMonth = new Date(year, monthIndex + 1, 0).getDate();
  const calendarMinWidth = CALENDAR_NAME_COL_PX + daysInMonth * CALENDAR_DAY_COL_PX + CALENDAR_END_PAD_PX;
  const dayGridTemplate = `repeat(${daysInMonth}, minmax(${CALENDAR_DAY_COL_PX}px, 1fr))`;

  /** Hover `title` tooltips sit above the attendance popover and cover the name column. */
  useEffect(() => {
    if (!openCell) return;
    const root = teamCalendarRef.current;
    if (!root) return;
    root.querySelectorAll("[title]").forEach((el) => el.removeAttribute("title"));
  }, [openCell]);

  // today at midnight — locks past dates
  const today = useMemo(() => {
    const d = new Date();
    d.setHours(0, 0, 0, 0);
    return d;
  }, []);

  const days = useMemo(
    () => Array.from({ length: daysInMonth }, (_, i) => i + 1),
    [daysInMonth],
  );

  // ── Summary counts ───────────────────────────────────────────────────────────
  // Active today = everyone NOT on leave (default state for all employees).
  //   Onsite and WFH employees are still "active".
  //   Only "leave" removes someone from the active count.
  // WFH today   = explicitly marked wfh on today's date.
  // On leave    = explicitly marked leave on today's date.
  const totalMembers = teamMembers.length;

  // todayKey built from local date parts — avoids UTC timezone shift
  const todayKey = useMemo(() => {
    const d = today;
    return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, "0")}-${String(d.getDate()).padStart(2, "0")}`;
  }, [today]);

  const { activeMembers, onsiteMembers, offsiteMembers, wfhMembers, onLeaveMembers } = useMemo(() => {
    const onsite: typeof teamMembers = [];
    const offsite: typeof teamMembers = [];
    const wfh: typeof teamMembers = [];
    const leave: typeof teamMembers = [];
    const active: typeof teamMembers = [];

    teamMembers.forEach((m) => {
      const event = teamSchedule[m.id]?.[todayKey];
      const type = event?.type;
      if (type === "leave") {
        leave.push(m);
      } else if (type === "wfh") {
        wfh.push(m);
        active.push(m);
      } else if (type === "onsite") {
        onsite.push(m);
        active.push(m);
      } else {
        // Default white (unmarked cell) is Offsite
        offsite.push(m);
        active.push(m);
      }
    });

    return {
      activeMembers: active,
      onsiteMembers: onsite,
      offsiteMembers: offsite,
      wfhMembers: wfh,
      onLeaveMembers: leave,
    };
  }, [teamMembers, teamSchedule, todayKey]);

  const shiftMembers = useMemo(() => {
    const map: Record<ShiftType, typeof teamMembers> = {
      General: [],
      Morning: [],
      Afternoon: [],
      Night: [],
    };
    teamMembers.forEach((m) => {
      const event = teamSchedule[m.id]?.[todayKey];
      const shift = event?.shift ?? DEFAULT_SHIFT;
      if (map[shift]) {
        map[shift].push(m);
      }
    });
    return map;
  }, [teamMembers, teamSchedule, todayKey]);

  const listedBase = useMemo(() => {
    if (activeFilter.kind === "presence") {
      if (activeFilter.status === "onsite") return onsiteMembers;
      if (activeFilter.status === "offsite") return offsiteMembers;
      if (activeFilter.status === "wfh") return wfhMembers;
      if (activeFilter.status === "leave") return onLeaveMembers;
    }
    if (activeFilter.kind === "shift") return shiftMembers[activeFilter.shift as ShiftType] ?? teamMembers;
    return teamMembers;
  }, [activeFilter, teamMembers, onsiteMembers, offsiteMembers, wfhMembers, onLeaveMembers, shiftMembers]);

  const matchesListed = useCallback(
    (member: TeamMember, skip?: ToolbarSkip) =>
      memberMatchesToolbar(member, {
        roster,
        searchQuery,
        deptFilter,
        onFloorRoleFilter,
        reportingManagerFilter,
        reportingManagerCatalog,
        allocStatusFilter,
        allocTypeFilter,
        billableFilter,
        liveStatus: getMemberLiveAllocationStatus(member, teamSchedule, todayKey),
        skip,
      }),
    [
      roster,
      searchQuery,
      deptFilter,
      onFloorRoleFilter,
      reportingManagerFilter,
      reportingManagerCatalog,
      allocStatusFilter,
      allocTypeFilter,
      billableFilter,
      teamSchedule,
      todayKey,
    ],
  );

  const departmentOptions = useMemo(
    () =>
      [
        ...new Set(
          listedBase
            .filter((member) => matchesListed(member, "department"))
            .map((member) => member.department)
            .filter(Boolean),
        ),
      ].sort((a, b) => a.localeCompare(b, undefined, { sensitivity: "base" })),
    [listedBase, matchesListed],
  );

  const onFloorRoleOptions = useMemo(
    () =>
      uniqueOnFloorRoleLabels(
        listedBase.filter((member) => matchesListed(member, "role")).map((member) => member.jobRoleName),
      ),
    [listedBase, matchesListed],
  );

  const reportingManagerOptions = useMemo(
    () => reportingManagerCatalog.map((rm) => ({ value: rm.id, label: rm.name })),
    [reportingManagerCatalog],
  );

  const allocStatusOptions = useMemo(() => {
    const present = new Set(
      listedBase
        .filter((member) => matchesListed(member, "status"))
        .map((member) => getMemberLiveAllocationStatus(member, teamSchedule, todayKey)),
    );
    const order: PoolAllocationStatus[] =
      roster === "reportees"
        ? ["Free", "Occupied", "Under Shadow"]
        : ["Free", "Occupied", "Under Shadow", "On Leave"];
    return order.filter((status) => present.has(status)).map((status) => ({ value: status, label: status }));
  }, [listedBase, matchesListed, teamSchedule, todayKey, roster]);

  const allocTypeOptions = useMemo(() => {
    const present = new Set(
      listedBase
        .filter((member) => matchesListed(member, "type"))
        .map((member) => member.allocationType)
        .filter((type): type is PoolAllocationType => type === "Dedicated" || type === "Shared"),
    );
    const order: PoolAllocationType[] = ["Dedicated", "Shared"];
    return order.filter((type) => present.has(type)).map((type) => ({ value: type, label: type }));
  }, [listedBase, matchesListed]);

  const billableOptions = useMemo(() => {
    const present = new Set(
      listedBase
        .filter((member) => matchesListed(member, "billable"))
        .map((member) => billableBucket(member.billableStatus))
        .filter((bucket): bucket is "Billable" | "Non-Billable" => bucket === "Billable" || bucket === "Non-Billable"),
    );
    return (["Billable", "Non-Billable"] as const)
      .filter((bucket) => present.has(bucket))
      .map((bucket) => ({ value: bucket, label: bucket }));
  }, [listedBase, matchesListed]);

  useEffect(() => {
    if (loading || listedBase.length === 0) return;
    if (deptFilter && !departmentOptions.includes(deptFilter)) setDeptFilter("");
    if (
      onFloorRoleFilter &&
      !onFloorRoleOptions.some((role) => normalizeOnFloorRole(role) === normalizeOnFloorRole(onFloorRoleFilter))
    ) {
      setOnFloorRoleFilter("");
    }
    if (allocStatusFilter && !allocStatusOptions.some((option) => option.value === allocStatusFilter)) {
      setAllocStatusFilter("");
    }
    if (allocTypeFilter && !allocTypeOptions.some((option) => option.value === allocTypeFilter)) {
      setAllocTypeFilter("");
    }
    if (billableFilter && !billableOptions.some((option) => option.value === billableFilter)) {
      setBillableFilter("");
    }
  }, [
    loading,
    listedBase.length,
    deptFilter,
    departmentOptions,
    onFloorRoleFilter,
    onFloorRoleOptions,
    allocStatusFilter,
    allocStatusOptions,
    allocTypeFilter,
    allocTypeOptions,
    billableFilter,
    billableOptions,
  ]);

  const filteredMembers = useMemo(
    () => listedBase.filter((member) => matchesListed(member)),
    [listedBase, matchesListed],
  );

  const paginateRoster = roster === "all";
  const totalPages = totalPageCount(filteredMembers.length, pageSize);
  const currentPage = Math.min(page, totalPages);
  const visibleMembers = useMemo(
    () => (paginateRoster ? paginateSlice(filteredMembers, currentPage, pageSize) : filteredMembers),
    [paginateRoster, filteredMembers, currentPage, pageSize],
  );
  const pageRange = paginationRange(currentPage, pageSize, filteredMembers.length);

  useEffect(() => {
    setPage(1);
  }, [roster, activeFilter, pageSize, searchQuery, deptFilter, onFloorRoleFilter, reportingManagerFilter, allocStatusFilter, allocTypeFilter, billableFilter]);

  const rosterCache = useRef(new Map<string, TeamCalendarPayload>());
  const rosterInflight = useRef(new Map<string, Promise<TeamCalendarPayload>>());
  const liveRoster = useRef({ roster, month: selectedMonth, members: teamMembers, schedule: teamSchedule, configs: memberConfigs });
  liveRoster.current = { roster, month: selectedMonth, members: teamMembers, schedule: teamSchedule, configs: memberConfigs };

  const rememberLiveRoster = useCallback(() => {
    const live = liveRoster.current;
    if (live.members.length === 0) return;
    rosterCache.current.set(rosterCacheKey(live.month, live.roster), {
      members: live.members,
      schedule: live.schedule,
      configs: live.configs,
    });
  }, []);

  const showRoster = useCallback((data: TeamCalendarPayload) => {
    setTeamMembers(data.members);
    setTeamSchedule(data.schedule);
    setMemberConfigs(data.configs);
    if (data.companyHolidays) {
      setCompanyHolidays(data.companyHolidays);
    }
    setIsPeerTeam(Boolean(data.isPeerTeam));
    if (data.hasDirectReports !== undefined) {
      setHasDirectReports(data.hasDirectReports);
    }
  }, []);

  const fetchRoster = useCallback((month: Date, scope: Roster) => {
    const key = rosterCacheKey(month, scope);
    const cached = rosterCache.current.get(key);
    if (cached) return Promise.resolve(cached);
    const pending = rosterInflight.current.get(key);
    if (pending) return pending;
    const start = new Date(month.getFullYear(), month.getMonth(), 1);
    const end = new Date(month.getFullYear(), month.getMonth() + 1, 0);
    let from = makeDateKeyFromDate(start);
    let to = makeDateKeyFromDate(end);
    if (todayKey < from) from = todayKey;
    if (todayKey > to) to = todayKey;
    const request = teamDataService.getCalendar(from, to, scope, scope === "all").then((data) => {
      rosterCache.current.set(key, data);
      rosterInflight.current.delete(key);
      return data;
    }).catch((error: unknown) => {
      rosterInflight.current.delete(key);
      throw error;
    });
    rosterInflight.current.set(key, request);
    return request;
  }, [todayKey]);

  const loadCalendar = useCallback(async (month: Date) => {
    const scope = liveRoster.current.roster;
    const key = rosterCacheKey(month, scope);
    rosterCache.current.delete(key);
    const data = await fetchRoster(month, scope);
    rosterCache.current.set(key, data);
    const live = liveRoster.current;
    if (
      live.roster === scope
      && live.month.getFullYear() === month.getFullYear()
      && live.month.getMonth() === month.getMonth()
    ) {
      showRoster(data);
    }
  }, [fetchRoster, showRoster]);

  const selectRoster = (next: Roster) => {
    userHasPickedRoster.current = true;
    try {
      sessionStorage.setItem("pms_active_roster", next);
    } catch {
      // ignore
    }
    if (next === "team") {
      setDeptFilter("");
      setOnFloorRoleFilter("");
      setReportingManagerFilter("");
      setAllocStatusFilter("");
      setAllocTypeFilter("");
    }
    if (next === roster) return;
    rememberLiveRoster();
    const cached = rosterCache.current.get(rosterCacheKey(selectedMonth, next));
    setRoster(next);
    setPage(1);
    if (cached) showRoster(cached);
  };

  useEffect(() => {
    const canSeeReportees = hasDirectReports === true || isAdmin || isDhanshree || canView("my-reportees") || canView("b1e81c2a-34de-4dd4-b1f3-47387b8ed52b");
    if (hasDirectReports === true && canSeeReportees && !userHasPickedRoster.current && roster === "team") {
      let saved: string | null = null;
      try {
        saved = sessionStorage.getItem("pms_active_roster");
      } catch {
        // ignore
      }
      if (!saved) {
        setRoster("reportees");
      }
    }
  }, [hasDirectReports, roster, isAdmin, isDhanshree, canView]);

  useEffect(() => {
    if (visibleRosterTabs.length > 0 && !visibleRosterTabs.some((t) => t.scope === roster)) {
      selectRoster(visibleRosterTabs[0].scope);
    }
  }, [visibleRosterTabs, roster]);

  useEffect(() => {
    let cancelled = false;
    const key = rosterCacheKey(selectedMonth, roster);
    const cached = rosterCache.current.get(key);
    if (cached) {
      showRoster(cached);
      setLoading(false);
    } else {
      setLoading(true);
      setTeamMembers([]);
      fetchRoster(selectedMonth, roster)
        .then((data) => {
          if (!cancelled) showRoster(data);
        })
        .catch((error: unknown) => {
          if (!cancelled) {
            toast.error(error instanceof Error ? error.message : "Could not load the team calendar");
          }
        })
        .finally(() => {
          if (!cancelled) setLoading(false);
        });
    }
    const other: Roster = roster === "all" ? "reportees" : "all";
    void fetchRoster(selectedMonth, other).catch(() => undefined);
    return () => {
      cancelled = true;
    };
  }, [selectedMonth, roster, fetchRoster, showRoster]);

  const reportSaveError = useCallback((error: unknown) => {
    toast.error(error instanceof Error ? error.message : "Could not save the team calendar");
    void loadCalendar(selectedMonth).catch(() => undefined);
  }, [loadCalendar, selectedMonth]);

  const companyHolidaysMap = useMemo(() => {
    return new Map(companyHolidays.map((h) => [h.date, h]));
  }, [companyHolidays]);

  useEffect(() => {
    const handleLeaveCalendarUpdate = () => {
      void loadCalendar(selectedMonth);
    };
    window.addEventListener("tk:leave-calendar-updated", handleLeaveCalendarUpdate);
    return () => {
      window.removeEventListener("tk:leave-calendar-updated", handleLeaveCalendarUpdate);
    };
  }, [loadCalendar, selectedMonth]);

  // ── Handlers ─────────────────────────────────────────────────────────────────
  const isLockedMemberKey = (memberId: string, dateKey: string) => {
    if (roster !== "reportees") return true;
    if (isAdmin) return false;
    if (!canManageActiveRoster) return true;
    const memberConfig = memberConfigs[memberId] || DEFAULT_MEMBER_SCHEDULE_CONFIG;
    const isHoliday = memberConfig.holidays.some((h) => h.date === dateKey) || companyHolidaysMap.has(dateKey);
    const date = parseDateKey(dateKey);
    date.setHours(0, 0, 0, 0);
    return date < today || isHoliday;
  };

  const handleSaveMemberSchedule = (memberId: string, updatedConfig: MemberScheduleConfig) => {
    if (roster !== "reportees" || !canManageActiveRoster) {
      toast.error("You don't have permission to modify schedules");
      return;
    }
    setMemberConfigs((prev) => ({
      ...prev,
      [memberId]: updatedConfig,
    }));

    const workingDaysSet = new Set(updatedConfig.workingDays ?? [1, 2, 3, 4, 5]);

    // Synchronize schedule entries for this member
    setTeamSchedule((current) => {
      const next = { ...current };
      const memberSched = { ...(next[memberId] ?? {}) };

      // Clear removed custom holidays (preserve explicit attendance / shifts)
      const activeHolidayDates = new Set(updatedConfig.holidays.map((h) => h.date));
      for (const [dateKey, evt] of Object.entries(memberSched)) {
        if (evt.type === "holiday" && !activeHolidayDates.has(dateKey)) {
          delete memberSched[dateKey];
        }
      }

      // If dates are now weekly offs, clear any old weekday attendance so they show as Weekly Off
      for (const [dateKey, evt] of Object.entries(memberSched)) {
        const d = parseDateKey(dateKey);
        if (!workingDaysSet.has(d.getDay()) && evt.type !== "holiday") {
          delete memberSched[dateKey];
        }
      }

      // Add or update configured holidays
      for (const h of updatedConfig.holidays) {
        memberSched[h.date] = {
          type: "holiday",
          title: h.name,
        };
      }

      next[memberId] = memberSched;
      return next;
    });

    void teamDataService.saveSchedule(memberId, updatedConfig).catch(reportSaveError);
  };

  const changeMonth = (amount: number) => {
    setOpenCell(null);
    setFocusedCell(null);
    setRangeAnchor(null);
    setSelectedMonth(
      (c) => new Date(c.getFullYear(), c.getMonth() + amount, 1),
    );
  };

  const focusCell = (memberId: string, dateKey: string) => {
    setFocusedCell({ memberId, dateKey });
    requestAnimationFrame(() => {
      const button = document.querySelector<HTMLButtonElement>(`[data-cell="${memberId}-${dateKey}"]`);
      button?.focus();
    });
  };

  const writeShift = (memberId: string, dateKeys: string[], shift: ShiftType | undefined) => {
    if (!canManageActiveRoster) return;
    setTeamSchedule((current) =>
      applyShiftToMemberDates(current, memberId, dateKeys, shift, (dateKey) =>
        isLockedMemberKey(memberId, dateKey),
      ),
    );
    if (shift) setLastUsedShift(shift);
    const unlocked = dateKeys.filter((dateKey) => !isLockedMemberKey(memberId, dateKey));
    if (!shift || unlocked.length === 0) return;
    void teamDataService.upsertDays({ employeeId: memberId, dates: unlocked, shift }).catch(reportSaveError);
  };

  const handleCellToggle = (memberId: string, date: Date, shiftKey: boolean) => {
    if (!canManageActiveRoster) return;
    const dateKey = makeDateKeyFromDate(date);
    if (isLockedMemberKey(memberId, dateKey)) return;

    if (shiftKey && rangeAnchor?.memberId === memberId) {
      if (lastUsedShift) {
        writeShift(memberId, getDateKeysInRange(rangeAnchor.dateKey, dateKey), lastUsedShift);
        setOpenCell(null);
        return;
      }
      setOpenCell({ memberId, dateKey });
      return;
    }

    setRangeAnchor({ memberId, dateKey });
    setOpenCell((current) => {
      if (current?.memberId === memberId && current.dateKey === dateKey) return null;
      return { memberId, dateKey };
    });
  };

  const handleAttendanceSelect = (
    memberId: string,
    date: Date,
    type: SelectableAttendanceType,
  ) => {
    if (!canManageActiveRoster) return;
    const dateKey = makeDateKeyFromDate(date);
    const existing = teamSchedule[memberId]?.[dateKey];
    setTeamSchedule((current) => {
      const currentEvent = current[memberId]?.[dateKey];
      const memberSchedule = { ...current[memberId] };
      if (type === "clear") {
        if (currentEvent?.shift) {
          memberSchedule[dateKey] = { shift: currentEvent.shift };
        } else {
          delete memberSchedule[dateKey];
        }
      } else if (type === "leave") {
        // Leave has NO shift data: completely clear shift and remove "G"
        memberSchedule[dateKey] = {
          type: "leave",
          title: attendanceMeta.leave.label,
          shift: undefined,
        };
      } else {
        memberSchedule[dateKey] = {
          ...currentEvent,
          type,
          title: attendanceMeta[type].label,
          shift: currentEvent?.shift ?? DEFAULT_SHIFT,
        };
      }
      return { ...current, [memberId]: memberSchedule };
    });

    // When clicked on leave, directly mark and close menu immediately (no waiting for shift)
    if (type === "leave") {
      setOpenCell(null);
    }

    if (!isLockedMemberKey(memberId, dateKey)) {
      void teamDataService
        .upsertDays({
          employeeId: memberId,
          dates: [dateKey],
          attendance: type,
          ...(type === "clear" || type === "leave"
            ? {}
            : { shift: existing?.shift ?? DEFAULT_SHIFT }),
        })
        .catch(reportSaveError);
    }
  };

  const handleShiftSelect = (
    memberId: string,
    date: Date,
    shift: ShiftType | "clear",
  ) => {
    if (!canManageActiveRoster) return;
    const dateKey = makeDateKeyFromDate(date);
    const currentEvent = teamSchedule[memberId]?.[dateKey];
    // If user assigns a shift to a day that was on leave, clear leave so it becomes active
    if (currentEvent?.type === "leave") {
      setTeamSchedule((current) => {
        const memberSchedule = { ...current[memberId] };
        memberSchedule[dateKey] = {
          type: undefined,
          shift: shift === "clear" ? DEFAULT_SHIFT : shift,
        };
        return { ...current, [memberId]: memberSchedule };
      });
      void teamDataService
        .upsertDays({
          employeeId: memberId,
          dates: [dateKey],
          attendance: "clear",
          shift: shift === "clear" ? DEFAULT_SHIFT : shift,
        })
        .catch(reportSaveError);
    } else {
      writeShift(memberId, [dateKey], shift === "clear" ? DEFAULT_SHIFT : shift);
    }
    setOpenCell(null);
  };

  const handleApplyWeek = (memberId: string, date: Date) => {
    if (!canManageActiveRoster) return;
    const keys = getMonFriKeys(date);
    const existingShift = teamSchedule[memberId]?.[makeDateKeyFromDate(date)]?.shift;
    const shift = existingShift ?? lastUsedShift ?? DEFAULT_SHIFT;
    writeShift(memberId, keys, shift);
    setOpenCell(null);
  };

  useEffect(() => {
    if (!focusedCell) return;

    const handler = (event: KeyboardEvent) => {
      if (event.target instanceof HTMLInputElement || event.target instanceof HTMLTextAreaElement) {
        return;
      }

      if (event.key === "Escape") {
        setOpenCell(null);
        setRangeAnchor(null);
        return;
      }

      const mappedShift = shiftKeyMap[event.key.toLowerCase()];
      if (mappedShift && !event.metaKey && !event.ctrlKey && !event.altKey) {
        if (!isLockedMemberKey(focusedCell.memberId, focusedCell.dateKey)) {
          event.preventDefault();
          writeShift(focusedCell.memberId, [focusedCell.dateKey], mappedShift);
          setOpenCell(null);
        }
        return;
      }

      if (event.key === "Backspace" || event.key === "Delete") {
        if (!isLockedMemberKey(focusedCell.memberId, focusedCell.dateKey)) {
          event.preventDefault();
          writeShift(focusedCell.memberId, [focusedCell.dateKey], DEFAULT_SHIFT);
        }
        return;
      }

      const memberIndex = visibleMembers.findIndex((member) => member.id === focusedCell.memberId);
      const currentDay = parseDateKey(focusedCell.dateKey).getDate();
      if (memberIndex < 0) return;

      let nextMemberIndex = memberIndex;
      let nextDay = currentDay;
      if (event.key === "ArrowLeft") nextDay = currentDay - 1;
      else if (event.key === "ArrowRight") nextDay = currentDay + 1;
      else if (event.key === "ArrowUp") nextMemberIndex = memberIndex - 1;
      else if (event.key === "ArrowDown") nextMemberIndex = memberIndex + 1;
      else return;

      event.preventDefault();
      if (nextDay < 1 || nextDay > daysInMonth) return;
      if (nextMemberIndex < 0 || nextMemberIndex >= visibleMembers.length) return;

      setOpenCell(null);
      focusCell(visibleMembers[nextMemberIndex].id, makeDateKey(year, monthIndex, nextDay));
    };

    document.addEventListener("keydown", handler);
    return () => document.removeEventListener("keydown", handler);
  }, [focusedCell, visibleMembers, daysInMonth, year, monthIndex, memberConfigs, today, reportSaveError]);

  const hasActiveToolbarFilters = Boolean(
    searchQuery.trim() ||
      (roster !== "team" &&
        (deptFilter ||
          onFloorRoleFilter ||
          reportingManagerFilter ||
          allocStatusFilter ||
          allocTypeFilter ||
          billableFilter !== "Billable")) ||
      activeFilter.kind !== "all",
  );

  const clearToolbarFilters = () => {
    setSearchQuery("");
    setDeptFilter("");
    setOnFloorRoleFilter("");
    setReportingManagerFilter("");
    setAllocStatusFilter("");
    setAllocTypeFilter("");
    setBillableFilter("Billable");
    setActiveFilter({ kind: "all" });
  };

  // ── Render ────────────────────────────────────────────────────────────────────
  if (!isAdmin && !isDhanshree && visibleRosterTabs.length === 0) {
    return (
      <AppShell
        title="Team Dashboard"
        subtitle="Reporting team, availability, and leave visibility"
      >
        <div className="flex h-96 flex-col items-center justify-center p-8 text-center text-muted-foreground">
          <p className="text-base font-semibold text-foreground">Access Restricted</p>
          <p className="mt-1 text-sm">You do not have permission to view the team dashboard or rosters.</p>
        </div>
      </AppShell>
    );
  }

  return (
    <AppShell
      title="Team Dashboard"
      subtitle="Reporting team, availability, and leave visibility"
    >
      <div className="space-y-4">
        <SegmentedControl
          size="sm"
          value={roster}
          onChange={selectRoster}
          options={visibleRosterTabs.map((tab) => {
            const Icon = tab.scope === "all" ? UsersRound : Users;
            return { value: tab.scope, label: <><Icon className="h-3.5 w-3.5" /> {tab.name}</> };
          })}
        />
        {loading && teamMembers.length === 0 && (
          <p className="text-sm text-muted-foreground">Loading team calendar…</p>
        )}
        {!loading && teamMembers.length === 0 && (
          <p className="text-sm text-muted-foreground">
            {roster === "all"
              ? "No employees are in the database yet."
              : roster === "team"
                ? "No team members found under your manager."
                : "No employees report to you yet."}
          </p>
        )}
        {/* Consolidated Minimalist Command Cards (Presence & Shift Coverage) */}
        <section className="grid gap-3.5 grid-cols-1 md:grid-cols-2">
          <PresenceCard
            totalMembers={totalMembers}
            activeMembers={activeMembers}
            onsiteMembers={onsiteMembers}
            offsiteMembers={offsiteMembers}
            wfhMembers={wfhMembers}
            onLeaveMembers={onLeaveMembers}
            activeFilter={activeFilter}
            onSelectFilter={setActiveFilter}
          />
          <ShiftCoverageCard
            totalMembers={totalMembers}
            shiftMembers={shiftMembers}
            activeFilter={activeFilter}
            onSelectFilter={setActiveFilter}
          />
        </section>

        {/* Team calendar */}
        <section>
          <div className="flex items-center justify-between gap-2 flex-wrap mb-3">
            <div>
              <h2 className="text-sm font-semibold">Team calendar & resource pool</h2>
            </div>

            {/* Filter badge if active */}
            {activeFilter.kind !== "all" && (
              <div className="flex items-center gap-2 rounded-full bg-primary/10 border border-primary/20 px-3 py-1 text-xs font-semibold text-primary">
                <span>
                  Filtered:{" "}
                  <strong>
                    {activeFilter.kind === "presence"
                      ? activeFilter.status === "onsite"
                        ? "Onsite"
                        : activeFilter.status === "offsite"
                        ? "Offsite"
                        : activeFilter.status === "wfh"
                        ? "WFH"
                        : "On Leave"
                      : `${activeFilter.shift} Shift`}
                  </strong>{" "}
                  ({filteredMembers.length} member{filteredMembers.length === 1 ? "" : "s"})
                </span>
                <button
                  type="button"
                  onClick={() => setActiveFilter({ kind: "all" })}
                  className="flex h-4 w-4 items-center justify-center rounded-full hover:bg-primary/20 transition-colors"
                  title="Clear filter"
                >
                  <X className="h-3 w-3" />
                </button>
              </div>
            )}
          </div>

          {/* Team calendar & resource pool filters (matches Employee Directory bar) */}
          <div className="mb-3 rounded-xl border border-border bg-card p-3.5 shadow-xs">
            <div className="flex flex-col flex-wrap md:flex-row md:items-center items-stretch gap-2.5">
              <div className={cn("relative flex-1 min-w-[220px]", roster === "team" && "max-w-md")}>
                <Search className="pointer-events-none absolute left-3 top-1/2 h-4 w-4 -translate-y-1/2 text-muted-foreground" />
                <input
                  type="text"
                  value={searchQuery}
                  onChange={(e) => setSearchQuery(e.target.value)}
                  placeholder="Search resource, ID, or project…"
                  className="h-9 w-full rounded-md border border-input bg-background pl-9 pr-8 text-xs font-normal text-foreground placeholder:text-muted-foreground outline-none focus-visible:ring-2 focus-visible:ring-ring focus-visible:border-primary transition-all"
                />
                {searchQuery && (
                  <button
                    type="button"
                    onClick={() => setSearchQuery("")}
                    className="absolute right-2.5 top-1/2 -translate-y-1/2 text-muted-foreground hover:text-foreground p-0.5"
                    title="Clear search"
                  >
                    <X className="h-3.5 w-3.5" />
                  </button>
                )}
              </div>

              {roster !== "team" && (
                <>
                  <div className="w-full md:w-44 shrink-0">
                    <SearchableSelect
                      value={deptFilter}
                      onChange={setDeptFilter}
                      placeholder="All Departments"
                      options={departmentOptions}
                      className="w-full"
                    />
                  </div>

                  <div className="w-full md:w-48 shrink-0">
                    <SearchableSelect
                      value={onFloorRoleFilter}
                      onChange={setOnFloorRoleFilter}
                      placeholder="All On Floor Roles"
                      options={onFloorRoleOptions}
                      className="w-full"
                    />
                  </div>

                  <div className="w-full md:w-52 shrink-0">
                    <SearchableSelect
                      value={reportingManagerFilter}
                      onChange={setReportingManagerFilter}
                      placeholder="All Reporting Managers"
                      options={reportingManagerOptions}
                      className="w-full"
                    />
                  </div>

                  <div className="w-full md:w-48 shrink-0">
                    <SearchableSelect
                      value={allocStatusFilter}
                      onChange={(value) => setAllocStatusFilter(value as "" | PoolAllocationStatus)}
                      placeholder="All Allocation Statuses"
                      options={allocStatusOptions}
                      className="w-full"
                    />
                  </div>

                  <div className="w-full md:w-44 shrink-0">
                    <SearchableSelect
                      value={allocTypeFilter}
                      onChange={(value) => setAllocTypeFilter(value as "" | PoolAllocationType)}
                      placeholder="All Allocation Types"
                      options={allocTypeOptions}
                      className="w-full"
                    />
                  </div>

                  <div className="w-full md:w-44 shrink-0">
                    <SearchableSelect
                      value={billableFilter}
                      onChange={(value) =>
                        setBillableFilter(
                          (!value || value === billableFilter ? "" : value) as "" | "Billable" | "Non-Billable",
                        )
                      }
                      placeholder="All Billability"
                      options={billableOptions}
                      className="w-full"
                    />
                  </div>

                  <div className="w-20 shrink-0 flex items-center">
                    {hasActiveToolbarFilters && (
                      <button
                        type="button"
                        onClick={clearToolbarFilters}
                        className="h-9 inline-flex items-center justify-center gap-1.5 rounded-md border border-dashed border-border px-3 text-xs font-medium text-muted-foreground hover:bg-muted hover:text-foreground transition-colors"
                      >
                        <RotateCcw className="h-3.5 w-3.5" />
                        <span>Reset</span>
                      </button>
                    )}
                  </div>
                </>
              )}
            </div>
          </div>

          <div className="relative z-0 mt-5 isolate overflow-hidden rounded-[22px] border border-border bg-card shadow-sm">
            <div className="border-b border-border bg-muted/40 px-5 py-3.5">
              <div className="flex items-center gap-3">
                <button
                  type="button"
                  aria-label="Previous month"
                  onClick={() => changeMonth(-1)}
                  className="flex h-6 w-6 items-center justify-center rounded-[3px] bg-primary text-primary-foreground transition hover:bg-primary/80"
                >
                  <ChevronLeft className="h-3.5 w-3.5" />
                </button>
                <span className="min-w-[76px] text-center text-xs font-semibold text-foreground">
                  {monthFormatter.format(selectedMonth)}
                </span>
                <button
                  type="button"
                  aria-label="Next month"
                  onClick={() => changeMonth(1)}
                  className="flex h-6 w-6 items-center justify-center rounded-[3px] bg-primary text-primary-foreground transition hover:bg-primary/80"
                >
                  <ChevronRight className="h-3.5 w-3.5" />
                </button>
              </div>
            </div>

            <div className="overflow-x-auto">
            <div
              ref={teamCalendarRef}
              data-team-calendar=""
              className="w-full"
              style={{ minWidth: calendarMinWidth }}
            >
              <div className="flex w-full border-b border-border">
                <aside
                  className={`sticky left-0 flex shrink-0 flex-col border-r border-border bg-card ${
                    openCell
                      ? "z-[560]"
                      : "z-10"
                  }`}
                  style={{ width: CALENDAR_NAME_COL_PX }}
                >
                  <div
                    className="shrink-0 border-b border-border"
                    style={{ height: CALENDAR_HEADER_PX }}
                  />
                  {visibleMembers.map((member, memberIdx) => {
                    const isReporteesRoster = roster === "reportees";
                    const canManageReportee =
                      isReporteesRoster &&
                      (isAdmin || (canManageActiveRoster && member.directReport !== false));
                    const canRequestAlloc =
                      roster !== "team" &&
                      (isAdmin ||
                        isDhanshree ||
                        canManage("all-employees") ||
                        canManage("my-reportees") ||
                        canManage("resource-requests") ||
                        canManage("allocations") ||
                        canManage("team-dashboard"));
                    const liveStatus = getMemberLiveAllocationStatus(member, teamSchedule, todayKey);
                    const isNameRowActive = openCell?.memberId === member.id;
                    const suppressNativeTitle = Boolean(openCell);
                    return (
                    <div
                      key={member.id}
                      className={`flex items-center gap-2.5 px-3 ${
                        memberIdx < visibleMembers.length - 1 ? "border-b border-border" : ""
                      } ${isNameRowActive ? "relative z-[561] bg-accent" : ""}`}
                      style={{ height: CALENDAR_ROW_PX }}
                    >
                      <div
                        className="flex h-8 w-8 shrink-0 items-center justify-center rounded-full text-[10px] font-bold text-white shadow-2xs"
                        style={{ backgroundColor: member.avatarColor }}
                      >
                        {member.initials}
                      </div>
                      <div className="min-w-0 flex-1">
                        <div className="flex items-center justify-between gap-1">
                          <p
                            className="truncate text-[13px] font-semibold leading-tight text-foreground"
                            title={suppressNativeTitle ? undefined : member.name}
                          >
                            {member.name}
                          </p>
                          <div className="flex shrink-0 items-center gap-1">
                            {canRequestAlloc && (
                              <button
                                type="button"
                                onClick={() => setAllocRequestMember(member)}
                                className="flex h-6 w-6 shrink-0 items-center justify-center rounded-md border border-primary/20 bg-primary/5 text-primary hover:bg-primary/15 transition-colors"
                                title={`Request Allocation for ${member.name}`}
                                aria-label={`Request allocation for ${member.name}`}
                              >
                                <UserPlus className="h-3.5 w-3.5" />
                              </button>
                            )}
                            <button
                              type="button"
                              onClick={() => setWorkloadMember(member)}
                              className="flex h-6 w-6 shrink-0 items-center justify-center rounded-md border border-border bg-card text-muted-foreground transition-colors hover:bg-accent hover:text-primary"
                              title={`Workload & Tasks for ${member.name}`}
                              aria-label={`Workload and tasks for ${member.name}`}
                            >
                              <Eye className="h-3.5 w-3.5" />
                            </button>
                            {canManageReportee && (
                              <button
                                type="button"
                                onClick={() => setScheduleDialogMember(member)}
                                className="flex h-6 w-6 shrink-0 items-center justify-center rounded-md border border-transparent text-muted-foreground transition-all hover:border-border hover:bg-accent hover:text-primary"
                                title={`Configure working days, holidays & comments for ${member.name}`}
                                aria-label={`Configure schedule for ${member.name}`}
                              >
                                <CalendarCog className="h-3.5 w-3.5" />
                              </button>
                            )}
                          </div>
                        </div>
                        <p
                          className="mt-0.5 truncate text-[10.5px] leading-tight text-muted-foreground"
                          title={suppressNativeTitle ? undefined : member.designation}
                        >
                          {member.designation}
                        </p>
                        <div className="mt-1 flex items-center gap-1 flex-wrap">
                          <TeamAllocationStatusBadge status={liveStatus} compact />
                          {member.allocationType && (
                            <TeamAllocationTypeBadge type={member.allocationType} compact />
                          )}
                        </div>
                      </div>
                    </div>
                    );
                  })}
                </aside>

                <div
                  className="min-w-0 flex-1"
                  style={{ minWidth: daysInMonth * CALENDAR_DAY_COL_PX, paddingRight: CALENDAR_END_PAD_PX }}
                >
                  <div
                    className="grid w-full items-center border-b border-border"
                    style={{ height: CALENDAR_HEADER_PX, gridTemplateColumns: dayGridTemplate }}
                  >
                      {days.map((day) => {
                        const date = new Date(year, monthIndex, day);
                        const weekday = weekdayFormatter.format(date).slice(0, 2);
                        const dateKey = makeDateKey(year, monthIndex, day);
                        const indicatorColor = getDayIndicator(teamSchedule, teamMembers, year, monthIndex, day);
                        const weekend = isWeekendDate(date);
                        const isToday = dateKey === todayKey;
                        const isPast = date < today && !isToday;
                        const isCompanyHoliday = companyHolidaysMap.has(dateKey);
                        const companyHol = companyHolidaysMap.get(dateKey);
                        return (
                          <div
                            key={day}
                            title={companyHol ? `Holiday: ${companyHol.name}` : undefined}
                            className={`relative flex h-full items-center justify-center border-b border-r border-border text-[11px] font-bold ${
                              isToday
                                ? "bg-primary/15 text-primary"
                                : isCompanyHoliday
                                  ? "font-extrabold text-foreground"
                                  : isPast
                                    ? "bg-muted/80 text-muted-foreground"
                                    : weekend
                                      ? "bg-muted/60 text-muted-foreground"
                                      : "bg-card text-foreground"
                            }`}
                            style={isCompanyHoliday ? { backgroundColor: `${attendanceMeta.holiday.solid}18` } : undefined}
                          >
                            {weekday}
                            {isCompanyHoliday ? (
                              <span
                                className="absolute bottom-1 left-1/2 h-[4px] w-[4px] -translate-x-1/2 rounded-full"
                                style={{ backgroundColor: attendanceMeta.holiday.solid }}
                              />
                            ) : indicatorColor ? (
                              <span className="absolute bottom-1 left-1/2 h-[3px] w-[3px] -translate-x-1/2 rounded-full"
                                style={{ backgroundColor: indicatorColor }} />
                            ) : null}
                          </div>
                        );
                      })}
                  </div>

                  {visibleMembers.map((member, memberIdx) => {
                    const isReporteesRoster = roster === "reportees";
                    const canManageReportee =
                      isReporteesRoster &&
                      (isAdmin || (canManageActiveRoster && member.directReport !== false));
                    const viewOnly = !canManageReportee;
                    const isLastRow = memberIdx === visibleMembers.length - 1;
                    const isRowActive = openCell?.memberId === member.id;
                    const memberConfig = memberConfigs[member.id] || DEFAULT_MEMBER_SCHEDULE_CONFIG;
                    const memberHolidaysMap = new Map(memberConfig.holidays.map((h) => [h.date, h]));
                    const workingDaysSet = new Set(memberConfig.workingDays ?? [1, 2, 3, 4, 5]);

                    return (
                      <div
                        key={member.id}
                        className={`grid w-full overflow-visible border-b border-border last:border-b-0 ${
                          isRowActive ? "relative z-10" : "relative z-0"
                        }`}
                        style={{ height: CALENDAR_ROW_PX, gridTemplateColumns: dayGridTemplate }}
                      >
                        {days.map((day) => {
                          const date = new Date(year, monthIndex, day);
                          const dateKey = makeDateKeyFromDate(date);
                          const isOpen = openCell?.memberId === member.id && openCell.dateKey === dateKey;
                          const companyHoliday = companyHolidaysMap.get(dateKey);
                          const memberHoliday = memberHolidaysMap.get(dateKey);
                          const holidayEntry = companyHoliday || memberHoliday;
                          const isHoliday = Boolean(holidayEntry);
                          const isWeeklyOff = !workingDaysSet.has(date.getDay());
                          const monFri = getMonFriKeys(date);
                          const dayAllocation = resolveDayAllocation(member, dateKey);

                          const holidayName = holidayEntry?.name;
                          const holidayComment = memberHoliday?.comment;

                          return (
                            <CalendarDayCell
                              key={`${member.id}-${dateKey}`}
                              memberId={member.id}
                              memberName={member.name}
                              date={date}
                              schedule={teamSchedule}
                              isOpen={isOpen}
                              isFocused={focusedCell?.memberId === member.id && focusedCell.dateKey === dateKey}
                              isPast={date < today}
                              readOnly={viewOnly}
                              isHoliday={isHoliday}
                              isAdmin={isAdmin && isReporteesRoster}
                              isToday={dateKey === todayKey}
                              isLastRow={isLastRow}
                              holidayName={holidayName}
                              holidayComment={holidayComment}
                              isWeeklyOff={isWeeklyOff}
                              weekRangeLabel={`${formatDateDMY(monFri[0])} to ${formatDateDMY(monFri[4])}`}
                              dayAllocation={dayAllocation}
                              onToggle={(shiftKey) => handleCellToggle(member.id, date, shiftKey)}
                              onClose={() => setOpenCell(null)}
                              onFocusCell={() => setFocusedCell({ memberId: member.id, dateKey })}
                              onSelectAttendance={(type) => handleAttendanceSelect(member.id, date, type)}
                              onSelectShift={(shift) => handleShiftSelect(member.id, date, shift)}
                              onApplyWeek={() => handleApplyWeek(member.id, date)}
                            />
                          );
                        })}
                      </div>
                    );
                  })}
                </div>
              </div>
            </div>
            </div>

              <div className="flex flex-wrap items-center gap-x-7 gap-y-4 border-t border-border bg-card px-5 py-4 text-[11px] font-medium text-muted-foreground">
                <Legend color={attendanceMeta.onsite.solid}    text="Onsite" />
                <Legend color={attendanceMeta.wfh.solid}       text="Work From Home" />
                <Legend color={attendanceMeta.leave.solid}     text="Leave" />
                <Legend color={attendanceMeta.weeklyOff.solid} text="Weekly Off" />
                <Legend color={attendanceMeta.holiday.solid}   text="Holiday" />
                <span className="h-3 w-px bg-border" />
                <ShiftChipLegend chip={shiftMeta.Morning.chip}   text="Morning" />
                <ShiftChipLegend chip={shiftMeta.Afternoon.chip} text="Afternoon" />
                <ShiftChipLegend chip={shiftMeta.Night.chip}     text="Night" />
                <ShiftChipLegend chip={shiftMeta.General.chip}   text="General (default)" />
                <span className="h-3 w-px bg-border" />
                <div className="flex items-center gap-1.5 whitespace-nowrap">
                  <span className="rounded bg-[#4f46e5] px-1.5 py-0.5 text-[8.5px] font-bold uppercase text-white">
                    DED
                  </span>
                  <span>Dedicated Project</span>
                </div>
                <div className="flex items-center gap-1.5 whitespace-nowrap">
                  <span className="rounded bg-[#0284c7] px-1.5 py-0.5 text-[8.5px] font-bold uppercase text-white">
                    SHR
                  </span>
                  <span>Shared Project</span>
                </div>
              </div>
              {paginateRoster && (
                <div className="flex flex-col sm:flex-row items-center justify-between gap-3 border-t border-border bg-card/95 px-4 py-3 text-xs text-muted-foreground">
                  <div className="flex items-center gap-3">
                    <span>
                      Showing{" "}
                      <strong className="font-semibold text-foreground">{pageRange.from}</strong>
                      {" - "}
                      <strong className="font-semibold text-foreground">{pageRange.to}</strong>
                      {" of "}
                      <strong className="font-semibold text-foreground">{filteredMembers.length}</strong>
                      {" employees"}
                    </span>
                    <span className="text-border">|</span>
                    <div className="flex items-center gap-1.5">
                      <span>Per page:</span>
                      <RowsPerPageSelect
                        value={pageSize}
                        onChange={setPageSize}
                      />
                    </div>
                  </div>
                  <div className="flex items-center gap-1.5">
                    <button
                      type="button"
                      onClick={() => setPage((p) => Math.max(1, p - 1))}
                      disabled={currentPage <= 1}
                      className="inline-flex items-center gap-1 rounded-md border border-border bg-background px-2.5 py-1 text-xs font-medium text-foreground hover:bg-accent disabled:opacity-40 disabled:pointer-events-none shadow-2xs transition-colors"
                    >
                      <ChevronLeft className="h-3.5 w-3.5" /> Previous
                    </button>
                    <span className="px-2 tabular-nums font-semibold text-foreground">
                      {currentPage} / {totalPages}
                    </span>
                    <button
                      type="button"
                      onClick={() => setPage((p) => Math.min(totalPages, p + 1))}
                      disabled={currentPage >= totalPages}
                      className="inline-flex items-center gap-1 rounded-md border border-border bg-background px-2.5 py-1 text-xs font-medium text-foreground hover:bg-accent disabled:opacity-40 disabled:pointer-events-none shadow-2xs transition-colors"
                    >
                      Next <ChevronRight className="h-3.5 w-3.5" />
                    </button>
                  </div>
                </div>
              )}
          </div>
        </section>

        {/* Per-Employee Working Days & Holidays Configuration Dialog */}
        <MemberScheduleDialog
          member={scheduleDialogMember}
          open={Boolean(scheduleDialogMember)}
          onOpenChange={(open) => {
            if (!open) setScheduleDialogMember(null);
          }}
          config={scheduleDialogMember ? memberConfigs[scheduleDialogMember.id] : undefined}
          onSave={handleSaveMemberSchedule}
        />

        {workloadMember && (
          <TeamWorkloadTasksModal
            member={workloadMember}
            liveStatus={getMemberLiveAllocationStatus(workloadMember, teamSchedule, todayKey)}
            onClose={() => setWorkloadMember(null)}
          />
        )}

        {allocRequestMember && (
          <TeamRequestAllocationModal
            member={allocRequestMember}
            colleagues={teamMembers}
            onClose={() => setAllocRequestMember(null)}
            onSubmitted={() => {
              void loadCalendar(selectedMonth);
            }}
          />
        )}
      </div>
    </AppShell>
  );
}

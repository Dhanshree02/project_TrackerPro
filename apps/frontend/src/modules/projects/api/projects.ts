import { apiFetch, apiFetchBlob } from "@/lib/api-client";
import { deriveProjectDates } from "@/lib/project-dates";

export interface ApiProject {
  id: string;
  projectCode: string;
  wbsId?: string | null;
  name: string;
  description?: string | null;
  clientId: string;
  clientName: string;
  clientLogo?: string | null;
  subVentureId?: string | null;
  subVentureName?: string | null;
  status: string;
  health: string;
  progress: number;
  contractType?: string | null;
  projectType?: string | null;
  currency: string;
  taxPercent: number;
  startDate?: string | null;
  endDate?: string | null;
  budget?: number | null;
  spent: number;
  totalHours?: number | null;
  totalDays?: number | null;
  invoiceValue?: number | null;
  projectManagerId?: string | null;
  projectManagerName?: string | null;
  teamLeadId?: string | null;
  teamLeadName?: string | null;
  engagementManager?: string | null;
  engagementManagerId?: string | null;
  salesPerson?: string | null;
  salesPersonId?: string | null;
  projectIssuedDate?: string | null;
  sectionAComments?: string | null;
  sectionBComments?: string | null;
  wbsStatus: string;
  wbsSubStatus?: string | null;
  renewedFromProjectId?: string | null;
  renewedFromWbsId?: string | null;
  poStatus?: string | null;
  poNumber?: string | null;
  poDate?: string | null;
  billingModel?: string | null;
  paymentTerms?: string | null;
  targetDate?: string | null;
  accountContactName?: string | null;
  accountContactPhone?: string | null;
  accountContactEmail?: string | null;
  createdAtUtc: string;
  updatedAtUtc?: string | null;
  projectManagers?: { employeeId: string; name: string }[] | null;
  seniorProjectManagers?: { employeeId: string; name: string }[] | null;
  teamLeads?: { employeeId: string; name: string }[] | null;
}

export interface NextProjectCodeResult {
  projectSeqId: string;
  wbsId: string;
  financialYear: string;
  clientProjectCount: number;
  formattedClientProjectCount: string;
}

export interface ProjectQueryParams {
  clientId?: string;
  employeeId?: string;
  status?: string;
  wbsStatus?: string;
  search?: string;
  page?: number;
  perPage?: number;
  sortBy?: string;
  sortDescending?: boolean;
}

export interface PagedResult<T> {
  items: T[];
  page: number;
  perPage: number;
  total: number;
  totalPages: number;
}

export interface CreateProjectPayload {
  clientId: string;
  subVentureId?: string | null;
  name?: string | null;
  description?: string | null;
  status?: string;
  health?: string;
  projectCode?: string | null;
  wbsId?: string | null;
  contractType?: string | null;
  projectType?: string | null;
  currency?: string;
  taxPercent?: number;
  startDate?: string | null;
  endDate?: string | null;
  budget?: number | null;
  totalHours?: number | null;
  totalDays?: number | null;
  invoiceValue?: number | null;
  projectManagerId?: string | null;
  teamLeadId?: string | null;
  engagementManager?: string | null;
  engagementManagerId?: string | null;
  salesPerson?: string | null;
  salesPersonId?: string | null;
  projectIssuedDate?: string | null;
  sectionAComments?: string | null;
  sectionBComments?: string | null;
  wbsStatus?: string;
  wbsSubStatus?: string | null;
  renewedFromProjectId?: string | null;
  renewedFromWbsId?: string | null;
  poStatus?: string | null;
  poNumber?: string | null;
  poDate?: string | null;
  billingModel?: string | null;
  paymentTerms?: string | null;
  targetDate?: string | null;
  accountContactName?: string | null;
  accountContactPhone?: string | null;
  accountContactEmail?: string | null;
  subDepartmentNames?: string[] | null;
}

export interface UpdateProjectPayload {
  name: string;
  description?: string | null;
  status?: string | null;
  health?: string | null;
  progress?: number | null;
  contractType?: string | null;
  projectType?: string | null;
  currency?: string | null;
  taxPercent?: number | null;
  startDate?: string | null;
  endDate?: string | null;
  budget?: number | null;
  spent?: number | null;
  totalHours?: number | null;
  totalDays?: number | null;
  invoiceValue?: number | null;
  projectManagerId?: string | null;
  teamLeadId?: string | null;
  engagementManager?: string | null;
  engagementManagerId?: string | null;
  salesPerson?: string | null;
  salesPersonId?: string | null;
  projectIssuedDate?: string | null;
  sectionAComments?: string | null;
  sectionBComments?: string | null;
  wbsStatus?: string | null;
  wbsSubStatus?: string | null;
  poStatus?: string | null;
  poNumber?: string | null;
  poDate?: string | null;
  billingModel?: string | null;
  paymentTerms?: string | null;
  targetDate?: string | null;
  accountContactName?: string | null;
  accountContactPhone?: string | null;
  accountContactEmail?: string | null;
}

// ── Project Services ──

export interface ApiProjectService {
  id: string;
  projectId: string;
  serviceCatalogId?: string | null;
  taskId?: string | null;
  department: string;
  subDepartment?: string | null;
  serviceName: string;
  qty: number;
  description?: string | null;
  resourceLevel?: string | null;
  frequency?: string | null;
  location?: string | null;
  locationText?: string | null;
  serviceModel?: string | null;
  deliveryModel?: string | null;
  finalDeliveryFormat?: string | null;
  billingModel?: string | null;
  tools?: string | null;
  startDate?: string | null;
  endDate?: string | null;
  durationDays?: number | null;
  durationHours?: number | null;
  totalDays?: number | null;
  totalHours?: number | null;
  unitPrice?: number | null;
  total?: number | null;
  sortOrder: number;
  collectionStatus?: string | null;
  validationStatus?: string | null;
  billingStatus?: string | null;
  isReady?: boolean | null;
  changeStatus?: string | null;
  originalQty?: number | null;
  pendingQty?: number | null;
  pendingResourceLevel?: string | null;
  pendingUnitPrice?: number | null;
  modCollectionStatus?: string | null;
  modValidationStatus?: string | null;
  modBillingStatus?: string | null;
  modIsReady?: boolean | null;
  deletedAtUtc?: string | null;
  isDeleted?: boolean;
  serviceAbbreviation?: string | null;
}

export interface UpdateServicePrerequisitePayload {
  collectionStatus?: string | null;
  validationStatus?: string | null;
  billingStatus?: string | null;
  isReady?: boolean | null;
  modCollectionStatus?: string | null;
  modValidationStatus?: string | null;
  modBillingStatus?: string | null;
  modIsReady?: boolean | null;
}

export interface CreateProjectServicePayload {
  serviceCatalogId?: string | null;
  serviceAbbreviation?: string | null;
  taskId?: string | null;
  department: string;
  subDepartment?: string | null;
  serviceName: string;
  qty?: number;
  description?: string | null;
  resourceLevel?: string | null;
  frequency?: string | null;
  location?: string | null;
  locationText?: string | null;
  serviceModel?: string | null;
  deliveryModel?: string | null;
  finalDeliveryFormat?: string | null;
  billingModel?: string | null;
  tools?: string | null;
  startDate?: string | null;
  endDate?: string | null;
  durationDays?: number | null;
  unitPrice?: number | null;
  sortOrder?: number;
  changeStatus?: string | null;
  generateInvoices?: boolean;
}

export interface UpdateProjectServicePayload extends Partial<CreateProjectServicePayload> {
  asPendingModification?: boolean;
}

export interface ServiceModificationImpactDto {
  serviceId: string;
  serviceName: string;
  currentQty: number;
  targetQty: number;
  removedBranchesCount: number;
  removedBranchPhases: string[];
  assignedTasksAffected: number;
  hoursUtilizedInAffectedBranches: number;
  hasCompletedWork: boolean;
}

// ── Project Tasks & Assignments ──

export interface ApiProjectTask {
  id: string;
  projectId: string;
  projectServiceId?: string | null;
  serviceName?: string | null;
  title: string;
  description?: string | null;
  period?: string | null;
  phase?: string | null;
  stage: string;
  priority: string;
  plannedStartDate?: string | null;
  plannedEndDate?: string | null;
  actualStartDate?: string | null;
  actualEndDate?: string | null;
  estimatedHours?: number | null;
  utilizedHours: number;
  progress: number;
  sortOrder: number;
  assignments: ApiProjectTaskAssignment[];
  deletedAtUtc?: string | null;
  isDeleted?: boolean;
  serviceAbbreviation?: string | null;
  taskType?: string | null;
}

export interface CreateProjectTaskPayload {
  projectServiceId?: string | null;
  title: string;
  description?: string | null;
  period?: string | null;
  phase?: string | null;
  stage?: string;
  priority?: string;
  plannedStartDate?: string | null;
  plannedEndDate?: string | null;
  actualStartDate?: string | null;
  actualEndDate?: string | null;
  estimatedHours?: number | null;
  progress?: number;
  sortOrder?: number;
  taskType?: string | null;
  insertAfterTaskId?: string | null;
}

export interface UpdateProjectTaskPayload {
  title: string;
  description?: string | null;
  period?: string | null;
  phase?: string | null;
  stage?: string;
  priority?: string;
  plannedStartDate?: string | null;
  plannedEndDate?: string | null;
  actualStartDate?: string | null;
  actualEndDate?: string | null;
  estimatedHours?: number | null;
  progress?: number;
  sortOrder?: number;
  taskType?: string | null;
}

export interface ApiProjectTaskAssignment {
  id: string;
  taskId: string;
  employeeId: string;
  employeeName: string;
  employeeCode: string;
  workEmail: string;
  role: string;
  allocatedHours?: number | null;
  utilizedHours: number;
  timerStartedAtUtc?: string | null;
  timerAccumulatedSeconds: number;
  isTimerRunning: boolean;
  currentElapsedSeconds: number;
  isActive: boolean;
}

export interface CreateTaskAssignmentPayload {
  employeeId: string;
  role?: string;
  allocatedHours?: number | null;
}

export interface UpdateTaskAssignmentPayload {
  role?: string;
  allocatedHours?: number | null;
  utilizedHours?: number;
  isActive?: boolean;
}

// ── Project Invoices ──

export interface ApiProjectInvoice {
  id: string;
  projectId: string;
  milestoneName: string;
  percentage?: number | null;
  amount: number;
  taxAmount: number;
  totalAmount: number;
  status: string;
  invoiceNumber?: string | null;
  invoiceDate?: string | null;
  dueDate?: string | null;
  paymentDate?: string | null;
  remarks?: string | null;
  sortOrder: number;
  createdAtUtc: string;
  serviceName?: string | null;
  qty?: number | null;
  unitPrice?: number | null;
  currency?: string | null;
  resourceLevel?: string | null;
  paymentStatus?: string | null;
  projectServiceId?: string | null;
  deletedAtUtc?: string | null;
  isDeleted?: boolean;
  serviceAbbreviation?: string | null;
}

export interface CreateProjectInvoicePayload {
  milestoneName: string;
  percentage?: number | null;
  amount: number;
  taxAmount?: number;
  totalAmount?: number;
  status?: string;
  invoiceNumber?: string | null;
  invoiceDate?: string | null;
  dueDate?: string | null;
  paymentDate?: string | null;
  remarks?: string | null;
  sortOrder?: number;
  serviceName?: string | null;
  qty?: number | null;
  unitPrice?: number | null;
  currency?: string | null;
  resourceLevel?: string | null;
  paymentStatus?: string | null;
  projectServiceId?: string | null;
}

export type UpdateProjectInvoicePayload = Partial<CreateProjectInvoicePayload>;

// ── Project Documents ──

export interface ApiProjectDocument {
  id: string;
  projectId: string;
  documentType?: string | null;
  fileName: string;
  originalFileName?: string | null;
  filePath?: string | null;
  contentType?: string | null;
  sizeBytes?: number;
  description?: string | null;
  createdAtUtc?: string;
  category?: string;
  size?: number;
  uploadedBy?: string;
  poNumber?: string | null;
  poDate?: string | null;
  uploadedAtUtc?: string;
}

// ── WBS Draft & Publishing ──

export interface SaveWbsDraftPayload {
  sectionAComments?: string | null;
  sectionBComments?: string | null;
  wbsSubStatus?: string;
  services?: CreateProjectServicePayload[] | null;
  tasks?: CreateProjectTaskPayload[] | null;
}

export interface WbsPublishResult {
  projectId: string;
  wbsId: string;
  wbsStatus: string;
  wbsSubStatus: string;
  serviceCount: number;
  taskCount: number;
  totalBudget: number;
  totalHours: number;
  publishedAtUtc: string;
}

// ── API Caller Functions ──

/** GET /api/v1/projects */
export async function fetchProjects(params?: ProjectQueryParams): Promise<PagedResult<ApiProject>> {
  const query = new URLSearchParams();
  if (params?.clientId) query.set("clientId", params.clientId);
  if (params?.employeeId) query.set("employeeId", params.employeeId);
  if (params?.status) query.set("status", params.status);
  if (params?.wbsStatus) query.set("wbsStatus", params.wbsStatus);
  if (params?.search) query.set("search", params.search);
  if (params?.page) query.set("page", String(params.page));
  if (params?.perPage) {
    query.set("perPage", String(params.perPage));
    query.set("pageSize", String(params.perPage));
  }
  if (params?.sortBy) query.set("sortBy", params.sortBy);
  if (params?.sortDescending !== undefined) query.set("sortDescending", String(params.sortDescending));

  const qs = query.toString();
  const res = await apiFetch<PagedResult<ApiProject>>(`/api/v1/projects${qs ? `?${qs}` : ""}`);
  return res ?? { items: [], page: 1, perPage: 20, total: 0, totalPages: 0 };
}

export interface TaskSearchHit {
  id: string;
  projectId: string;
  title: string;
  projectName: string;
  wbsId?: string | null;
  projectCode?: string | null;
  plannedStartDate?: string | null;
  plannedEndDate?: string | null;
  projectStartDate?: string | null;
  projectEndDate?: string | null;
}

/** GET /api/v1/projects/task-search — tasks whose title, project, or WBS id matches. */
export async function searchProjectTasks(search: string, limit = 5): Promise<TaskSearchHit[]> {
  const params = new URLSearchParams({ search, limit: String(limit) });
  return (await apiFetch<TaskSearchHit[]>(`/api/v1/projects/task-search?${params.toString()}`)) ?? [];
}

/** Map backend ApiProject to frontend Project model */
export function mapApiProjectToProject(
  ap: ApiProject,
  apiServices?: ApiProjectService[],
  apiInvoices?: ApiProjectInvoice[]
): any {
  const rawServices: any[] = (apiServices ?? (ap as any).services ?? (ap as any).projectServices ?? []);
  const activeRawServices = rawServices.filter((s: any) => !s.isDeleted && s.changeStatus !== "Deleted");
  const hasServiceStarts = activeRawServices.some((s: any) => Boolean(s.startDate));
  const hasServiceEnds = activeRawServices.some((s: any) => Boolean(s.endDate));
  const projectDates = deriveProjectDates(
    activeRawServices.map((s: any) => ({
      startDate: s.startDate ? String(s.startDate) : "",
      endDate: s.endDate ? String(s.endDate) : "",
    })),
    ap.startDate ? String(ap.startDate) : "",
    ap.endDate ? String(ap.endDate) : "",
  );
  const services = rawServices.map((s: any, idx: number) => ({
    id: s.id ?? s.taskId ?? `s-${idx}`,
    taskId: s.taskId || "",
    serviceCatalogId: s.serviceCatalogId || undefined,
    serviceAbbreviation: s.serviceAbbreviation || s.abbreviation || undefined,
    abbreviation: s.serviceAbbreviation || s.abbreviation || undefined,
    department: s.department || "Engineering",
    subDepartment: s.subDepartment || "",
    serviceName: s.serviceName || `Service ${idx + 1}`,
    description: s.description || "",
    resourceLevel: s.resourceLevel || "",
    qty: s.qty || 1,
    frequency: s.frequency || "Once",
    serviceModel: s.serviceModel || "Initial Test",
    deliveryModel: s.deliveryModel || "Offshore",
    location: s.location || "Offshore",
    locationText: s.locationText || "",
    finalDeliveryFormat: s.finalDeliveryFormat || "Report",
    tools: s.tools || "Jira",
    billingModel: s.billingModel || ap.billingModel || "Fixed Price",
    startDate: s.startDate ? String(s.startDate).slice(0, 10) : "",
    endDate: s.endDate ? String(s.endDate).slice(0, 10) : "",
    duration: s.durationDays || 30,
    durationDays: s.durationDays || 30,
    durationHours: s.durationHours || ((s.durationDays || 30) * 8),
    totalDays: s.totalDays || s.durationDays || 30,
    totalHrs: s.totalHours || s.durationHours || ((s.totalDays || s.durationDays || 30) * 8),
    unitPrice: s.unitPrice || 0,
    total: s.total || ((s.unitPrice || 0) * (s.qty || 1)),
    collectionStatus: s.collectionStatus || "Pending To Collect",
    validationStatus: s.validationStatus || "Pending To Validate",
    billingStatus: s.billingStatus || "Advance Pending",
    isReady: Boolean(s.isReady),
    changeStatus: s.changeStatus || (s.isDeleted ? "Deleted" : "Active"),
    originalQty: s.originalQty,
    pendingQty: s.pendingQty,
    pendingResourceLevel: s.pendingResourceLevel,
    pendingUnitPrice: s.pendingUnitPrice,
    modCollectionStatus: s.modCollectionStatus,
    modValidationStatus: s.modValidationStatus,
    modBillingStatus: s.modBillingStatus,
    modIsReady: s.modIsReady,
    isDeleted: Boolean(s.isDeleted),
    deletedAtUtc: s.deletedAtUtc,
  }));

  const rawInvoices: any[] = (apiInvoices ?? (ap as any).invoices ?? (ap as any).projectInvoices ?? []);
  const invoices = rawInvoices.map((inv: any, idx: number) =>
    mapApiInvoiceToScheduleRow(inv, idx, ap.currency || "INR"),
  );

  const wbsDetails = {
    contractType: ap.contractType ?? undefined,
    projectType: ap.projectType ?? undefined,
    engagementManager: ap.engagementManager ?? undefined,
    salesPerson: ap.salesPerson ?? undefined,
    currency: ap.currency ?? "INR",
    taxPercent: ap.taxPercent ?? 18,
    services,
    accounts: {
      poStatus: ap.poStatus || undefined,
      poNumber: ap.poNumber || undefined,
      poDate: ap.poDate ? String(ap.poDate) : undefined,
      billingModel: ap.billingModel || undefined,
      paymentTerms: ap.paymentTerms || undefined,
      targetDate: ap.targetDate ? String(ap.targetDate) : undefined,
      contactName: ap.accountContactName || undefined,
      contactNumber: ap.accountContactPhone || undefined,
      contactEmail: ap.accountContactEmail || undefined,
      invoices,
    },
  };

  const explicitStart = ap.startDate ? String(ap.startDate).slice(0, 10) : "";
  const explicitEnd = ap.endDate ? String(ap.endDate).slice(0, 10) : "";
  const projectStartDate = hasServiceStarts ? projectDates.startDate : explicitStart;
  const projectEndDate = hasServiceEnds ? projectDates.endDate : explicitEnd;

  return {
    id: ap.id,
    name: ap.name || ap.projectCode || "Untitled Project",
    clientId: ap.clientId,
    status: (ap.status?.toLowerCase() as any) || "ongoing",
    health: (ap.health?.toLowerCase() as any) || "green",
    progress: ap.progress ?? 0,
    pmId: ap.projectManagerId ?? "",
    tlId: ap.teamLeadId ?? "",
    teamIds: [],
    startDate: projectStartDate,
    endDate: projectEndDate,
    budget: ap.budget ?? ap.invoiceValue ?? 0,
    spent: ap.spent ?? 0,
    description: ap.description || "",
    wbs: [],
    tasks: [],
    wbsDetails,
    wbsId: ap.wbsId ?? undefined,
    projectSeqId: ap.projectCode,
    subVenture: ap.subVentureName ?? undefined,
    contractType: ap.contractType ?? undefined,
    projectType: ap.projectType ?? undefined,
    engagementManager: ap.engagementManager ?? undefined,
    salesPerson: ap.salesPerson ?? undefined,
    projectIssuedDate: ap.projectIssuedDate ? String(ap.projectIssuedDate) : undefined,
    currency: ap.currency ?? "INR",
    taxPercent: ap.taxPercent ?? 18,
    sectionAComments: ap.sectionAComments ?? undefined,
    sectionBComments: ap.sectionBComments ?? undefined,
    totalHours: ap.totalHours != null ? Number(ap.totalHours) : undefined,
    totalDays: ap.totalDays != null ? Number(ap.totalDays) : undefined,
    invoiceValue: ap.invoiceValue != null ? Number(ap.invoiceValue) : undefined,
    wbsStatus: (ap.wbsStatus?.toLowerCase() as any) || "draft",
    wbsSubStatus: ap.wbsSubStatus ?? undefined,
    renewedFromProjectId: ap.renewedFromProjectId ?? undefined,
    renewedFromWbsId: ap.renewedFromWbsId ?? undefined,
    projectManagerId: ap.projectManagerId ?? undefined,
    projectManagerName: ap.projectManagerName ?? undefined,
    projectManagers: ap.projectManagers ?? [],
    seniorProjectManagers: ap.seniorProjectManagers ?? [],
    teamLeads: ap.teamLeads ?? [],
    teamLeadId: ap.teamLeadId ?? undefined,
    teamLeadName: ap.teamLeadName ?? undefined,
    createdAtUtc: ap.createdAtUtc,
  };
}

/** GET /api/v1/projects/{id} */
export async function fetchProject(id: string): Promise<ApiProject | null> {
  return apiFetch<ApiProject>(`/api/v1/projects/${id}`);
}

/** GET /api/v1/projects/next-code?clientId=&subVentureId= */
export async function fetchNextProjectCode(
  clientId: string,
  subVentureId?: string | null,
): Promise<NextProjectCodeResult | null> {
  const params = new URLSearchParams({ clientId });
  if (subVentureId) params.set("subVentureId", subVentureId);
  return apiFetch<NextProjectCodeResult>(`/api/v1/projects/next-code?${params.toString()}`);
}

/** POST /api/v1/projects */
export async function createProject(payload: CreateProjectPayload): Promise<ApiProject> {
  return apiFetch<ApiProject>("/api/v1/projects", {
    method: "POST",
    body: JSON.stringify(payload),
  });
}

/** PUT /api/v1/projects/{id} */
export async function updateProject(id: string, payload: UpdateProjectPayload): Promise<ApiProject> {
  return apiFetch<ApiProject>(`/api/v1/projects/${id}`, {
    method: "PUT",
    body: JSON.stringify(payload),
  });
}

/** DELETE /api/v1/projects/{id} */
export async function deleteProject(id: string): Promise<boolean> {
  return apiFetch<boolean>(`/api/v1/projects/${id}`, { method: "DELETE" });
}

/** PATCH /api/v1/projects/{id}/status */
export async function updateProjectStatus(id: string, status: string): Promise<ApiProject> {
  return apiFetch<ApiProject>(`/api/v1/projects/${id}/status`, {
    method: "PATCH",
    body: JSON.stringify({ status }),
  });
}

/** PATCH /api/v1/projects/{id}/wbs-status */
export async function updateWbsStatus(id: string, wbsStatus: string, wbsSubStatus?: string): Promise<ApiProject> {
  return apiFetch<ApiProject>(`/api/v1/projects/${id}/wbs-status`, {
    method: "PATCH",
    body: JSON.stringify({ wbsStatus, wbsSubStatus }),
  });
}

// ── Project Services Methods ──

/** GET /api/v1/projects/{projectId}/services */
export async function fetchProjectServices(projectId: string, includeDeleted = false): Promise<ApiProjectService[]> {
  const query = includeDeleted ? "?includeDeleted=true" : "";
  return (await apiFetch<ApiProjectService[]>(`/api/v1/projects/${projectId}/services${query}`)) ?? [];
}

/** POST /api/v1/projects/{projectId}/services */
export async function addProjectService(projectId: string, payload: CreateProjectServicePayload): Promise<ApiProjectService> {
  return apiFetch<ApiProjectService>(`/api/v1/projects/${projectId}/services`, {
    method: "POST",
    body: JSON.stringify(payload),
  });
}

/** PUT /api/v1/projects/{projectId}/services/{serviceId} */
export async function updateProjectService(
  projectId: string,
  serviceId: string,
  payload: UpdateProjectServicePayload
): Promise<ApiProjectService> {
  return apiFetch<ApiProjectService>(`/api/v1/projects/${projectId}/services/${serviceId}`, {
    method: "PUT",
    body: JSON.stringify(payload),
  });
}

/** PATCH /api/v1/projects/{projectId}/services/{serviceId}/prerequisite */
export async function updateServicePrerequisite(
  projectId: string,
  serviceId: string,
  payload: UpdateServicePrerequisitePayload,
): Promise<ApiProjectService> {
  return apiFetch<ApiProjectService>(`/api/v1/projects/${projectId}/services/${serviceId}/prerequisite`, {
    method: "PATCH",
    body: JSON.stringify(payload),
  });
}

/** DELETE /api/v1/projects/{projectId}/services/{serviceId} */
export async function deleteProjectService(
  projectId: string,
  serviceId: string,
): Promise<boolean> {
  const res = await apiFetch<boolean>(`/api/v1/projects/${projectId}/services/${serviceId}`, {
    method: "DELETE",
  });
  return res ?? true;
}

/** GET /api/v1/projects/{projectId}/services/{serviceId}/modification-impact */
export async function fetchServiceModificationImpact(
  projectId: string,
  serviceId: string,
  targetQty: number
): Promise<ServiceModificationImpactDto> {
  return (
    (await apiFetch<ServiceModificationImpactDto>(
      `/api/v1/projects/${projectId}/services/${serviceId}/modification-impact?targetQty=${targetQty}`
    )) ?? {
      serviceId,
      serviceName: "",
      currentQty: 0,
      targetQty,
      removedBranchesCount: 0,
      removedBranchPhases: [],
      assignedTasksAffected: 0,
      hoursUtilizedInAffectedBranches: 0,
      hasCompletedWork: false,
    }
  );
}

/** POST /api/v1/projects/{projectId}/services/{serviceId}/apply-modification */
export async function applyServiceModification(
  projectId: string,
  serviceId: string
): Promise<ApiProjectService> {
  return apiFetch<ApiProjectService>(
    `/api/v1/projects/${projectId}/services/${serviceId}/apply-modification`,
    {
      method: "POST",
    }
  );
}

const PREREQ_IMPORT_KEY = "trackerpro_prereq_db_import_v1";

function readImportedPrereqProjects(): string[] {
  if (typeof window === "undefined") return [];
  try {
    const raw = window.localStorage.getItem(PREREQ_IMPORT_KEY);
    const parsed = raw ? JSON.parse(raw) : [];
    return Array.isArray(parsed) ? parsed.filter((id) => typeof id === "string") : [];
  } catch {
    return [];
  }
}

function markPrereqImported(projectId: string) {
  const ids = new Set(readImportedPrereqProjects());
  ids.add(projectId);
  window.localStorage.setItem(PREREQ_IMPORT_KEY, JSON.stringify([...ids]));
}

/** Copy older browser prerequisite rows onto the service once, then the database is the source. */
export async function copyStoredServicePrereqsOnce(
  projectId: string,
  services: ApiProjectService[],
  stored: Array<{
    serviceId: string;
    serviceName?: string;
    collectionStatus?: string;
    validationStatus?: string;
    billingStatus?: string;
    isReady?: boolean;
  }>,
): Promise<{ services: ApiProjectService[]; applied: boolean }> {
  if (typeof window === "undefined") return { services, applied: false };
  if (readImportedPrereqProjects().includes(projectId)) return { services, applied: true };

  const next = services.map((row) => ({ ...row }));
  let failed = false;
  for (let i = 0; i < next.length; i++) {
    const api = next[i];
    const storedRow = stored.find(
      (row) =>
        row.serviceId === api.id ||
        (api.taskId && row.serviceId === api.taskId) ||
        (row.serviceName && api.serviceName && row.serviceName === api.serviceName),
    );
    if (!storedRow) continue;
    const payload: UpdateServicePrerequisitePayload = {};
    if (
      storedRow.collectionStatus &&
      storedRow.collectionStatus !== "NA" &&
      storedRow.collectionStatus !== (api.collectionStatus || "Pending To Collect")
    ) {
      payload.collectionStatus = storedRow.collectionStatus;
    }
    if (
      storedRow.validationStatus &&
      storedRow.validationStatus !== "NA" &&
      storedRow.validationStatus !== (api.validationStatus || "Pending To Validate")
    ) {
      payload.validationStatus = storedRow.validationStatus;
    }
    if (
      storedRow.billingStatus &&
      storedRow.billingStatus !== (api.billingStatus || "Advance Pending")
    ) {
      payload.billingStatus = storedRow.billingStatus;
    }
    if (storedRow.isReady && !api.isReady) payload.isReady = true;
    if (Object.keys(payload).length === 0) continue;
    try {
      next[i] = await updateServicePrerequisite(projectId, api.id, payload);
    } catch {
      failed = true;
    }
  }
  if (!failed) markPrereqImported(projectId);
  return { services: next, applied: !failed };
}

// ── Project Tasks Methods ──

/** GET /api/v1/projects/{projectId}/tasks */
export async function fetchProjectTasks(
  projectId: string,
  period?: string,
  phase?: string,
  stage?: string,
  includeDeleted = false,
  employeeId?: string
): Promise<ApiProjectTask[]> {
  const query = new URLSearchParams();
  if (period) query.set("period", period);
  if (phase) query.set("phase", phase);
  if (stage) query.set("stage", stage);
  if (includeDeleted) query.set("includeDeleted", "true");
  if (employeeId) query.set("employeeId", employeeId);
  const qs = query.toString();

  return (await apiFetch<ApiProjectTask[]>(`/api/v1/projects/${projectId}/tasks${qs ? `?${qs}` : ""}`)) ?? [];
}

/** POST /api/v1/projects/{projectId}/tasks */
export async function createProjectTask(projectId: string, payload: CreateProjectTaskPayload): Promise<ApiProjectTask> {
  return apiFetch<ApiProjectTask>(`/api/v1/projects/${projectId}/tasks`, {
    method: "POST",
    body: JSON.stringify(payload),
  });
}

/** PUT /api/v1/projects/{projectId}/tasks/{taskId} */
export async function updateProjectTask(projectId: string, taskId: string, payload: UpdateProjectTaskPayload): Promise<ApiProjectTask> {
  return apiFetch<ApiProjectTask>(`/api/v1/projects/${projectId}/tasks/${taskId}`, {
    method: "PUT",
    body: JSON.stringify(payload),
  });
}

export interface AssignableTaskResource {
  employeeId: string;
  employeeName: string;
  employeeCode: string;
  employeeRole?: string | null;
  teamType: string;
  isAssigned: boolean;
}

export async function generateProjectTasks(projectId: string) {
  return apiFetch<{ projectId: string; tasksCreated: number }>(
    `/api/v1/projects/${projectId}/tasks/auto-generate`,
    { method: "POST" },
  );
}

export async function fetchAssignableTaskResources(projectId: string, taskId: string) {
  return (await apiFetch<AssignableTaskResource[]>(
    `/api/v1/projects/${projectId}/tasks/${taskId}/assignable-resources`,
  )) ?? [];
}

export async function syncTaskAssignments(projectId: string, taskId: string, employeeIds: string[], priority?: string) {
  return (await apiFetch<ApiProjectTaskAssignment[]>(
    `/api/v1/projects/${projectId}/tasks/${taskId}/assignments`,
    { method: "PUT", body: JSON.stringify({ employeeIds, priority }) },
  )) ?? [];
}

export interface ApiTaskAssignmentHistoryEntry {
  id: string;
  taskId: string;
  employeeId: string;
  resourceName: string;
  action: string;
  teamType: string;
  timestamp: string;
}

export async function fetchTaskAssignmentHistory(projectId: string, taskId: string) {
  return (await apiFetch<ApiTaskAssignmentHistoryEntry[]>(
    `/api/v1/projects/${projectId}/tasks/${taskId}/assignment-history`,
  )) ?? [];
}

/** PATCH /api/v1/projects/{projectId}/tasks/{taskId}/stage */
export async function updateTaskStage(projectId: string, taskId: string, stage: string): Promise<ApiProjectTask> {
  return apiFetch<ApiProjectTask>(`/api/v1/projects/${projectId}/tasks/${taskId}/stage`, {
    method: "PATCH",
    body: JSON.stringify({ stage }),
  });
}

/** DELETE /api/v1/projects/{projectId}/tasks/{taskId} */
export async function deleteProjectTask(projectId: string, taskId: string): Promise<boolean> {
  return apiFetch<boolean>(`/api/v1/projects/${projectId}/tasks/${taskId}`, { method: "DELETE" });
}

// ── Task Assignments & Timer Methods ──

/** POST /api/v1/projects/{projectId}/tasks/{taskId}/assignments */
export async function addTaskAssignment(
  projectId: string,
  taskId: string,
  payload: CreateTaskAssignmentPayload
): Promise<ApiProjectTaskAssignment> {
  return apiFetch<ApiProjectTaskAssignment>(`/api/v1/projects/${projectId}/tasks/${taskId}/assignments`, {
    method: "POST",
    body: JSON.stringify(payload),
  });
}

/** POST /api/v1/projects/{projectId}/tasks/{taskId}/assignments/{assignmentId}/timer/start */
export async function startTaskTimer(
  projectId: string,
  taskId: string,
  assignmentId: string
): Promise<ApiProjectTaskAssignment> {
  return apiFetch<ApiProjectTaskAssignment>(`/api/v1/projects/${projectId}/tasks/${taskId}/assignments/${assignmentId}/timer/start`, {
    method: "POST",
  });
}

/** POST /api/v1/projects/{projectId}/tasks/{taskId}/assignments/{assignmentId}/timer/stop */
export async function stopTaskTimer(
  projectId: string,
  taskId: string,
  assignmentId: string
): Promise<ApiProjectTaskAssignment> {
  return apiFetch<ApiProjectTaskAssignment>(`/api/v1/projects/${projectId}/tasks/${taskId}/assignments/${assignmentId}/timer/stop`, {
    method: "POST",
  });
}

// ── Project Invoices Methods ──

/** GET /api/v1/projects/{projectId}/invoices */
export async function fetchProjectInvoices(projectId: string, includeDeleted = false): Promise<ApiProjectInvoice[]> {
  const query = includeDeleted ? "?includeDeleted=true" : "";
  return (await apiFetch<ApiProjectInvoice[]>(`/api/v1/projects/${projectId}/invoices${query}`)) ?? [];
}

/** POST /api/v1/projects/{projectId}/invoices */
export async function createProjectInvoice(projectId: string, payload: CreateProjectInvoicePayload): Promise<ApiProjectInvoice> {
  return apiFetch<ApiProjectInvoice>(`/api/v1/projects/${projectId}/invoices`, {
    method: "POST",
    body: JSON.stringify(payload),
  });
}

/** PUT /api/v1/projects/{projectId}/invoices/{invoiceId} */
export async function updateProjectInvoice(
  projectId: string,
  invoiceId: string,
  payload: UpdateProjectInvoicePayload
): Promise<ApiProjectInvoice> {
  return apiFetch<ApiProjectInvoice>(`/api/v1/projects/${projectId}/invoices/${invoiceId}`, {
    method: "PUT",
    body: JSON.stringify(payload),
  });
}

/** DELETE /api/v1/projects/{projectId}/invoices/{invoiceId} */
export async function deleteProjectInvoice(projectId: string, invoiceId: string): Promise<boolean> {
  return apiFetch<boolean>(`/api/v1/projects/${projectId}/invoices/${invoiceId}`, { method: "DELETE" });
}

// ── Project Documents Methods ──

/** GET /api/v1/projects/{projectId}/documents */
export async function fetchProjectDocuments(projectId: string): Promise<ApiProjectDocument[]> {
  return (await apiFetch<ApiProjectDocument[]>(`/api/v1/projects/${projectId}/documents`)) ?? [];
}

/** POST /api/v1/projects/{projectId}/documents */
export async function uploadProjectDocument(
  projectId: string,
  file: File,
  category = "PO",
  poNumber?: string,
  poDate?: string
): Promise<ApiProjectDocument> {
  const formData = new FormData();
  formData.append("file", file);
  formData.append("category", category);
  if (poNumber) formData.append("poNumber", poNumber);
  if (poDate) formData.append("poDate", poDate);

  return apiFetch<ApiProjectDocument>(`/api/v1/projects/${projectId}/documents`, {
    method: "POST",
    body: formData,
  });
}

/** Download Project Document URL */
export function getProjectDocumentDownloadUrl(projectId: string, documentId: string): string {
  return `/api/v1/projects/${projectId}/documents/${documentId}/download`;
}

export async function fetchProjectDocumentBlob(projectId: string, documentId: string): Promise<Blob> {
  return apiFetchBlob(getProjectDocumentDownloadUrl(projectId, documentId));
}

export function latestPoDocument(docs: ApiProjectDocument[]): ApiProjectDocument | null {
  const pos = docs.filter((doc) => {
    const kind = (doc.documentType || doc.category || "").trim().toLowerCase();
    return kind === "po";
  });
  pos.sort((a, b) => (b.createdAtUtc || b.uploadedAtUtc || "").localeCompare(a.createdAtUtc || a.uploadedAtUtc || ""));
  return pos[0] ?? null;
}

export function poDocumentFileName(doc: ApiProjectDocument): string {
  return doc.originalFileName || doc.fileName || "PO document";
}

/** Shape stored on `project.tbl_project_invoices` and shown on the WBS schedule. */
export function mapApiInvoiceToScheduleRow(inv: any, idx: number, projectCurrency = "INR") {
  const status = String(inv.status ?? inv.invoiceStatus ?? "");
  const paymentReceived =
    inv.paymentStatus === "Received" ||
    status === "Paid" ||
    Boolean(inv.paymentDate || inv.paymentReceivedDate);
  const raised =
    paymentReceived ||
    status === "Raised" ||
    status === "Paid" ||
    inv.invoiceStatus === "Raised";
  const invoiceNumber = String(inv.invoiceNumber ?? "").trim();
  const targetDate = String(inv.dueDate ?? inv.invoiceDate ?? inv.targetDate ?? inv.invoiceTargetDate ?? "").slice(0, 10);
  const paymentDate = paymentReceived
    ? String(inv.paymentDate ?? inv.paymentReceivedDate ?? "").slice(0, 10)
    : "";
  const amount = Number(inv.amount ?? inv.invoiceAmount ?? 0);
  const qty = Number(inv.qty ?? 1) || 1;
  const unitPrice = inv.unitPrice != null && inv.unitPrice !== "" ? Number(inv.unitPrice) : amount;
  return {
    id: inv.id ?? `inv-${idx}`,
    serviceId: inv.projectServiceId ?? inv.serviceId ?? "",
    serviceName: inv.serviceName ?? "",
    milestone: inv.milestoneName ?? inv.milestone ?? `Milestone ${idx + 1}`,
    targetDate,
    invoiceDate: targetDate,
    invoiceTargetDate: targetDate,
    unitPrice,
    qty,
    currency: inv.currency || projectCurrency || "INR",
    amount,
    invoiceAmount: amount,
    status: paymentReceived ? "Paid" : raised ? "Raised" : status || "Pending",
    invoiceStatus: raised ? "Raised" : "Not Raised",
    invoiceNumber,
    paymentStatus: paymentReceived ? "Received" : "Not Received",
    paymentDate,
    paymentReceivedDate: paymentDate,
    remarks: invoiceNumber,
    resourceLevel: inv.resourceLevel ?? "",
    projectServiceId: inv.projectServiceId ?? inv.serviceId ?? null,
    deletedAtUtc: inv.deletedAtUtc ?? null,
    isDeleted: Boolean(inv.isDeleted || inv.deletedAtUtc),
  };
}

const PROJECT_SERVICE_GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

/** The invoice link must be a project-service id. Onboarding row keys are service codes. */
function asProjectServiceId(value?: string | null): string | null {
  const raw = (value ?? "").trim();
  return PROJECT_SERVICE_GUID.test(raw) ? raw : null;
}

/** DateOnly columns accept yyyy-mm-dd. Screen values may already be dd-mm-yyyy. */
function toIsoDateOnly(value?: string | null): string | null {
  const raw = (value ?? "").trim();
  if (!raw) return null;
  const iso = raw.match(/^(\d{4})-(\d{2})-(\d{2})/);
  if (iso) return `${iso[1]}-${iso[2]}-${iso[3]}`;
  const dmy = raw.match(/^(\d{1,2})[/-](\d{1,2})[/-](\d{4})$/);
  if (!dmy) return null;
  return `${dmy[3]}-${dmy[2].padStart(2, "0")}-${dmy[1].padStart(2, "0")}`;
}

export function toCreateInvoicePayload(
  inv: {
    milestone?: string;
    milestoneName?: string;
    amount?: number;
    unitPrice?: number;
    qty?: number;
    currency?: string;
    serviceName?: string;
    resourceLevel?: string;
    invoiceStatus?: string;
    paymentStatus?: string;
    status?: string;
    invoiceNumber?: string;
    targetDate?: string;
    invoiceDate?: string;
    paymentDate?: string;
    paymentReceivedDate?: string;
    remarks?: string;
    projectServiceId?: string | null;
    serviceId?: string | null;
  },
  sortOrder = 0,
  taxPercent = 18,
): CreateProjectInvoicePayload {
  const amount = Number(inv.amount) || 0;
  const paymentReceived = inv.paymentStatus === "Received" || inv.status === "Paid";
  const raised =
    paymentReceived || inv.invoiceStatus === "Raised" || inv.status === "Raised" || inv.status === "Paid";
  const date = toIsoDateOnly(inv.targetDate || inv.invoiceDate);
  const payDate = toIsoDateOnly(inv.paymentDate || inv.paymentReceivedDate);
  const taxAmount = Math.round(amount * (taxPercent / 100) * 100) / 100;
  const currencyCode = (inv.currency || "").replace(/[()]/g, "").trim().split(/\s+/)[0] || "";
  return {
    milestoneName: (inv.milestone || inv.milestoneName || "Milestone").trim() || "Milestone",
    amount,
    unitPrice: inv.unitPrice ?? null,
    qty: inv.qty == null ? null : Math.round(Number(inv.qty)),
    currency: currencyCode ? currencyCode.slice(0, 10) : null,
    serviceName: inv.serviceName || null,
    resourceLevel: inv.resourceLevel || null,
    projectServiceId: asProjectServiceId(inv.projectServiceId) ?? asProjectServiceId(inv.serviceId),
    taxAmount,
    totalAmount: Math.round((amount + taxAmount) * 100) / 100,
    status: paymentReceived ? "Paid" : raised ? "Raised" : "Pending",
    paymentStatus: paymentReceived ? "Received" : "Not Received",
    invoiceNumber: raised ? inv.invoiceNumber?.trim() || null : null,
    invoiceDate: date || null,
    dueDate: date || null,
    paymentDate: paymentReceived ? payDate || null : null,
    remarks: null,
    sortOrder,
  };
}

// ── WBS Draft & Renewal Methods ──

/** POST /api/v1/projects/{projectId}/wbs/draft */
export async function saveWbsDraft(projectId: string, payload: SaveWbsDraftPayload): Promise<ApiProject> {
  return apiFetch<ApiProject>(`/api/v1/projects/${projectId}/wbs/draft`, {
    method: "POST",
    body: JSON.stringify(payload),
  });
}

/** POST /api/v1/projects/{projectId}/wbs/publish */
export async function publishWbs(projectId: string, publishComments?: string): Promise<WbsPublishResult> {
  return apiFetch<WbsPublishResult>(`/api/v1/projects/${projectId}/wbs/publish`, {
    method: "POST",
    body: JSON.stringify({ publishComments }),
  });
}

/** POST /api/v1/projects/{projectId}/renew */
export async function renewProject(
  projectId: string,
  payload: { name?: string; startDate?: string; endDate?: string; budget?: number }
): Promise<ApiProject> {
  return apiFetch<ApiProject>(`/api/v1/projects/${projectId}/renew`, {
    method: "POST",
    body: JSON.stringify(payload),
  });
}

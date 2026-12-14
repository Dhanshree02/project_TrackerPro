import { apiFetch } from "@/lib/api-client";

export type AuditModuleSlug = "customers" | "projects" | "settings";

export interface ModuleActivityLog {
  id: string;
  module: string;
  entityType: string;
  entityId: string;
  entityName: string;
  action: "Created" | "Updated" | "Deleted" | string;
  performedByUserId?: string | null;
  performedByName: string;
  performedByEmail?: string | null;
  details?: string | null;
  createdAtUtc: string;
}

export interface FetchModuleActivityLogsParams {
  entityId?: string;
  action?: string;
  search?: string;
  limit?: number;
}

/**
 * Fetches Admin-only audit logs for Customers, Projects, or Settings.
 */
export async function fetchModuleActivityLogs(
  module: AuditModuleSlug,
  params: FetchModuleActivityLogsParams = {},
): Promise<ModuleActivityLog[]> {
  const qs = new URLSearchParams();
  if (params.entityId) qs.set("entityId", params.entityId);
  if (params.action && params.action !== "all") qs.set("action", params.action);
  if (params.search?.trim()) qs.set("search", params.search.trim());
  if (params.limit) qs.set("limit", String(params.limit));
  const query = qs.toString();
  return apiFetch<ModuleActivityLog[]>(
    `/api/v1/activity-logs/${module}${query ? `?${query}` : ""}`,
  );
}


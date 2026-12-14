import { apiFetch, API_BASE } from "@/lib/api-client";
import {
  clientLogo,
  type Client,
  type ClientContact,
  type ClientSubVenture,
} from "@/lib/domain-models";

import {
  allClients,
  formatCustomerId,
  registerClientCode,
  registerClients,
  getNextClientCode,
} from "@/lib/workspace-store";

export { formatCustomerId, registerClientCode, registerClients, getNextClientCode };

/** Wire shape returned by GET /api/v1/clients (camelCase JSON). */
export interface ApiClientContact {
  name?: string | null;
  email?: string | null;
  phone?: string | null;
  designation?: string | null;
  contactType?: string | null;
  country?: string | null;
  phoneCode?: string | null;
}

/** Wire shape of a sub-venture: id + name + its own SPOC contacts + notes + KYC. */
export interface ApiSubVenture {
  id: string;
  name: string;
  contacts: ApiClientContact[];
  notes?: string | null;
  kycDocumentName?: string | null;
  kycDocumentPath?: string | null;
  subVentureCode?: string | null;
}

export interface ApiClient {
  id: string;
  name: string;
  industry: string;
  logo?: string | null;
  contactEmail?: string | null;
  clientType: "NEW" | "OLD";
  status: string;
  engagementManager?: string | null;
  salesManager?: string | null;
  contactName?: string | null;
  contactPhone?: string | null;
  contactDesignation?: string | null;
  contactType?: string | null;
  city?: string | null;
  country?: string | null;
  businessType?: string | null;
  billingMedium?: string | null;
  groupSpocName?: string | null;
  groupSpocContact?: string | null;
  groupSpocPhoneCode?: string | null;
  createdByName?: string | null;
  notes?: string | null;
  kycDocumentName?: string | null;
  kycDocumentPath?: string | null;
  subVentures: ApiSubVenture[];
  contacts: ApiClientContact[];
  customerSince?: string | null;
  createdAtUtc: string;
  clientCode?: string | null;
}

interface PagedEnvelope<T> {
  items: T[];
  page: number;
  perPage: number;
  total: number;
  totalPages: number;
}

/** Maps the wire DTO to the frontend Client shape used by the customers pages. */
export function mapApiClient(c: ApiClient): Client {
  return {
    id: c.id,
    name: c.name,
    industry: c.industry,
    // Logo is derived from the name (first + last letter) when the API omits it.
    logo: (c.logo ?? clientLogo(c.name)) || "•",
    contact: c.contactEmail ?? "",
    clientType: c.clientType,
    engagementManager: c.engagementManager ?? undefined,
    salesManager: c.salesManager ?? undefined,
    contactName: c.groupSpocName ?? c.contactName ?? undefined,
    contactPhone: c.groupSpocContact ?? c.contactPhone ?? undefined,
    contactDesignation: c.contactDesignation ?? undefined,
    contactType: c.contactType ?? undefined,
    city: c.city ?? undefined,
    country: c.country ?? undefined,
    businessType: c.businessType ?? undefined,
    billingMedium: c.billingMedium ?? undefined,
    groupSpocName: c.groupSpocName ?? c.contactName ?? undefined,
    groupSpocContact: c.groupSpocContact ?? c.contactPhone ?? undefined,
    groupSpocPhoneCode: c.groupSpocPhoneCode ?? undefined,
    createdByName: c.createdByName ?? undefined,
    notes: c.notes ?? undefined,
    kycDocumentName: c.kycDocumentName ?? undefined,
    kycDocumentPath: c.kycDocumentPath ?? undefined,
    customerSince: c.customerSince ? c.customerSince.slice(0, 10) : c.createdAtUtc?.slice(0, 10),
    clientCode: c.clientCode ?? undefined,
    status: c.status,
    createdAtUtc: c.createdAtUtc,
    subVentures: (c.subVentures ?? []).map((sv) => ({
      id: sv.id,
      name: sv.name,
      subVentureCode: sv.subVentureCode ?? undefined,
      notes: sv.notes ?? undefined,
      kycDocumentName: sv.kycDocumentName ?? undefined,
      kycDocumentPath: sv.kycDocumentPath ?? undefined,
      // A sub-venture SPOC is identified by name — phone is the primary field for
      // per-sub-venture contacts, so don't drop phone-only contacts.
      contacts: (sv.contacts ?? [])
        .filter((x): x is ApiClientContact & { name: string } => Boolean(x.name))
        .map((x) => ({
          name: x.name,
          email: x.email ?? "",
          phone: x.phone ?? undefined,
          designation: x.designation ?? undefined,
          contactType: x.contactType ?? undefined,
          country: x.country ?? undefined,
          phoneCode: x.phoneCode ?? undefined,
        })),
    })),
    contacts: (c.contacts ?? [])
      .filter((x): x is ApiClientContact & { name: string; email: string } =>
        Boolean(x.name && x.email),
      )
      .map((x) => ({
        name: x.name,
        email: x.email,
        phone: x.phone ?? undefined,
        designation: x.designation ?? undefined,
        contactType: x.contactType ?? undefined,
        country: x.country ?? undefined,
        phoneCode: x.phoneCode ?? undefined,
      })) as ClientContact[],
  };
}

/** GET /api/v1/clients?page=&perPage=&search= — returns the client list (role-scoped). */
export async function fetchClients(page = 1, perPage = 100, search?: string): Promise<ApiClient[]> {
  const params = new URLSearchParams({
    page: String(page),
    perPage: String(perPage),
  });
  const needle = search?.trim();
  if (needle) params.set("search", needle);
  const data = await apiFetch<PagedEnvelope<ApiClient>>(`/api/v1/clients?${params.toString()}`);
  const items = data?.items ?? [];
  registerClients(items);
  return items;
}

/** GET /api/v1/clients/{id} */
export async function fetchClient(id: string): Promise<ApiClient | null> {
  const client = await apiFetch<ApiClient>(`/api/v1/clients/${id}`);
  if (client) registerClients([client]);
  return client;
}

/** GET /api/v1/clients/next-code — returns the next sequential customer ID e.g. "C018". */
export async function fetchNextClientCode(): Promise<string> {
  try {
    const res = await apiFetch<string>("/api/v1/clients/next-code");
    if (res && typeof res === "string") return res;
  } catch {}
  return getNextClientCode();
}

/** Payload for creating / updating a client (mirrors backend CreateClientRequest). */
export interface ClientContactInput {
  name?: string | null;
  email?: string | null;
  phone?: string | null;
  designation?: string | null;
  contactType?: string | null;
  country?: string | null;
  phoneCode?: string | null;
}

export interface CreateClientInput {
  name: string;
  industry: string;
  logo?: string | null;
  clientType?: "NEW" | "OLD";
  contactEmail?: string | null;
  engagementManager?: string | null;
  salesManager?: string | null;
  contactName?: string | null;
  contactPhone?: string | null;
  contactDesignation?: string | null;
  contactType?: string | null;
  city?: string | null;
  country?: string | null;
  businessType?: string | null;
  billingMedium?: string | null;
  groupSpocName?: string | null;
  groupSpocContact?: string | null;
  groupSpocPhoneCode?: string | null;
  notes?: string | null;
  kycDocumentName?: string | null;
  clientCode?: string | null;
  subVentures?: ClientSubVenture[];
  contacts?: ClientContactInput[];
}

/** POST /api/v1/clients — creates a client in the database. */
export async function createClient(input: CreateClientInput): Promise<ApiClient> {
  const created = await apiFetch<ApiClient>("/api/v1/clients", {
    method: "POST",
    body: JSON.stringify(input),
  });
  if (created) registerClients([created]);
  return created;
}

/** PUT /api/v1/clients/{id} — updates a client (e.g. adds a sub-venture). */
export async function updateClient(
  id: string,
  input: Partial<CreateClientInput>,
): Promise<ApiClient> {
  const updated = await apiFetch<ApiClient>(`/api/v1/clients/${id}`, {
    method: "PUT",
    body: JSON.stringify(input),
  });
  if (updated) registerClients([updated]);
  return updated;
}

export const KYC_MAX_FILE_BYTES = 20 * 1024 * 1024; // 20 MB

export const KYC_FILE_ACCEPT =
  ".pdf,.doc,.docx,.png,.jpg,.jpeg,.webp,.gif,.txt,application/pdf,application/msword,application/vnd.openxmlformats-officedocument.wordprocessingml.document,image/*";

const BLOCKED_KYC_EXCEL_EXTENSIONS = new Set([
  "xls",
  "xlsx",
  "xlsm",
  "xlsb",
  "xlt",
  "xltx",
  "xltm",
  "xlam",
  "xla",
]);

const BLOCKED_KYC_EXCEL_MIME_PREFIXES = [
  "application/vnd.ms-excel",
  "application/vnd.openxmlformats-officedocument.spreadsheetml",
];

/** Returns an error message when a selected KYC file is empty, exceeds 20 MB, or is an Excel format. */
export function validateKycDocumentFile(file: File): string | null {
  if (file.size === 0) {
    return "The selected KYC document is empty. Please upload a valid file.";
  }
  if (file.size > KYC_MAX_FILE_BYTES) {
    return "KYC document size cannot exceed 20 MB.";
  }
  const parts = file.name.trim().split(".");
  const ext = parts.length > 1 ? parts[parts.length - 1].toLowerCase() : "";
  const mime = (file.type || "").toLowerCase();
  const isExcelMime = BLOCKED_KYC_EXCEL_MIME_PREFIXES.some((prefix) => mime.startsWith(prefix));
  if (BLOCKED_KYC_EXCEL_EXTENSIONS.has(ext) || isExcelMime) {
    return "Excel files (.xls, .xlsx, .xlsm, .xlsb, etc.) are not allowed for KYC documents. Please upload a PDF, image, or Word document.";
  }
  return null;
}

/** POST /api/v1/clients/{id}/kyc — uploads the KYC document into Documents/KYC. */
export async function uploadClientKyc(id: string, file: File): Promise<ApiClient> {
  const formData = new FormData();
  formData.append("file", file);
  return apiFetch<ApiClient>(`/api/v1/clients/${id}/kyc`, {
    method: "POST",
    body: formData,
  });
}

/** Inline-preview URL for a client's stored KYC document. */
export function getClientKycUrl(id: string): string {
  return `${API_BASE}/api/v1/clients/${id}/kyc`;
}

/** Download URL (attachment) for a client's stored KYC document. */
export function getClientKycDownloadUrl(id: string): string {
  return `${API_BASE}/api/v1/clients/${id}/kyc?download=true`;
}

/** POST /api/v1/clients/{clientId}/subventures/{subVentureId}/kyc — uploads a sub-venture's KYC. */
export async function uploadSubVentureKyc(
  clientId: string,
  subVentureId: string,
  file: File,
): Promise<ApiClient> {
  const formData = new FormData();
  formData.append("file", file);
  return apiFetch<ApiClient>(
    `/api/v1/clients/${clientId}/subventures/${subVentureId}/kyc`,
    { method: "POST", body: formData },
  );
}

/** Inline-preview URL for a sub-venture's stored KYC document. */
export function getSubVentureKycUrl(clientId: string, subVentureId: string): string {
  return `${API_BASE}/api/v1/clients/${clientId}/subventures/${subVentureId}/kyc`;
}

/** Download URL (attachment) for a sub-venture's stored KYC document. */
export function getSubVentureKycDownloadUrl(clientId: string, subVentureId: string): string {
  return `${API_BASE}/api/v1/clients/${clientId}/subventures/${subVentureId}/kyc?download=true`;
}

export interface ApiManagerChangeRequest {
  id: string;
  requestCode: string;
  clientId: string;
  clientName: string;
  clientCode?: string | null;
  managerRole: "Engagement Manager" | "Sales Manager" | string;
  previousManagerName?: string | null;
  previousManagerId?: string | null;
  requestedManagerName: string;
  requestedManagerId?: string | null;
  status: string;
  requestedByEmployeeId?: string | null;
  requestedByName: string;
  reviewedByEmployeeId?: string | null;
  reviewedByName?: string | null;
  reviewedAtUtc?: string | null;
  reviewComment?: string | null;
  lastEodReminderSentAtUtc?: string | null;
  commentsJson?: string;
  historyJson?: string;
  createdAtUtc: string;
}

export async function fetchClientManagerChangeRequests(
  clientId: string,
): Promise<ApiManagerChangeRequest[]> {
  return (await apiFetch<ApiManagerChangeRequest[]>(`/api/v1/clients/${clientId}/manager-change-requests`)) ?? [];
}

export async function requestClientManagerChange(
  clientId: string,
  input: {
    managerRole: "Engagement Manager" | "Sales Manager";
    requestedManagerName: string;
    requestedManagerId?: string | null;
    comment?: string;
  },
): Promise<ApiManagerChangeRequest> {
  return apiFetch<ApiManagerChangeRequest>(`/api/v1/clients/${clientId}/manager-change-requests`, {
    method: "POST",
    body: JSON.stringify(input),
  });
}

export async function fetchPendingManagerChangeApprovals(): Promise<ApiManagerChangeRequest[]> {
  return (await apiFetch<ApiManagerChangeRequest[]>("/api/v1/action-centre/manager-change-approvals")) ?? [];
}

export async function takeManagerChangeApprovalAction(
  identifier: string,
  input: { status: string; comment: string },
): Promise<ApiManagerChangeRequest> {
  return apiFetch<ApiManagerChangeRequest>(
    `/api/v1/action-centre/manager-change-approvals/${encodeURIComponent(identifier)}/action`,
    {
      method: "POST",
      body: JSON.stringify(input),
    },
  );
}

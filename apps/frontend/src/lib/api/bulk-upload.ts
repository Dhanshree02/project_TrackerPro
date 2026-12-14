import { apiDownload, apiFetch } from "@/lib/api-client";

export interface BulkRowError {
  row: number;
  recordLabel?: string | null;
  field?: string | null;
  message: string;
}

export interface BulkUploadResult {
  created: number;
  failed: number;
  errors: BulkRowError[];
  errorReportBase64?: string | null;
  errorReportFileName?: string | null;
}

export interface ValidatedWbsServiceRow {
  serviceCatalogId?: string | null;
  taskId: string;
  department: string;
  subDepartment: string;
  serviceName: string;
  serviceAbbreviation?: string | null;
  qty: number;
  description?: string | null;
  resourceLevel: string;
  frequency: string;
  serviceModel: string;
  deliveryModel: string;
  deliverySite?: string | null;
  finalDeliveryFormat: string;
  tools: string;
  startDate: string;
  endDate: string;
  durationDays: number;
  durationHours: number;
  totalDays: number;
  totalHours: number;
  unitPrice: number;
  total: number;
}

export interface WbsBulkValidationResult {
  summary: BulkUploadResult;
  services: ValidatedWbsServiceRow[];
}

export const BULK_MAX_BYTES = 5 * 1024 * 1024;

export async function downloadBulkSample(path: string, fileName: string): Promise<void> {
  await apiDownload(path, fileName);
}

export async function uploadBulkFile<T = BulkUploadResult>(path: string, file: File): Promise<T> {
  const ext = file.name.split(".").pop()?.toLowerCase();
  if (ext !== "xlsx") {
    throw new Error("Only Excel (.xlsx) files are allowed.");
  }
  if (file.size > BULK_MAX_BYTES) {
    throw new Error("The Excel file must be 5 MB or smaller.");
  }

  const formData = new FormData();
  formData.append("file", file);
  return apiFetch<T>(path, {
    method: "POST",
    body: formData,
  });
}

export function downloadBase64Excel(base64: string, fileName: string): void {
  const binary = atob(base64);
  const len = binary.length;
  const bytes = new Uint8Array(len);
  for (let i = 0; i < len; i++) {
    bytes[i] = binary.charCodeAt(i);
  }
  const blob = new Blob([bytes], {
    type: "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
  });
  const url = URL.createObjectURL(blob);
  const anchor = document.createElement("a");
  anchor.href = url;
  anchor.download = fileName;
  document.body.appendChild(anchor);
  anchor.click();
  anchor.remove();
  URL.revokeObjectURL(url);
}


import { useRef, useState } from "react";
import {
  AlertCircle,
  Download,
  FileCheck2,
  FileSpreadsheet,
  RefreshCw,
  Upload,
  UploadCloud,
  X,
} from "lucide-react";
import { toast } from "sonner";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogHeader,
  DialogTitle,
} from "@/components/ui/dialog";
import {
  BULK_MAX_BYTES,
  downloadBase64Excel,
  downloadBulkSample,
  uploadBulkFile,
  type BulkUploadResult,
} from "@/lib/api/bulk-upload";
import { cn } from "@/lib/utils";

export interface BulkUploadModalProps<TResult = BulkUploadResult> {
  triggerLabel?: string;
  title: string;
  description: string;
  templateDescription?: string;
  samplePath: string;
  sampleFileName: string;
  uploadPath: string;
  itemNoun: string;
  disabled?: boolean;
  disabledTitle?: string;
  buttonClassName?: string;
  extractSummary?: (response: TResult) => BulkUploadResult;
  onImported: (response: TResult, summary: BulkUploadResult) => void | Promise<void>;
}

/**
 * Reusable Strict All-or-Nothing Excel Bulk Upload trigger + dialog with
 * standard template download, validation, inline error table, and .xlsx error report.
 */
export function BulkUploadModal<TResult = BulkUploadResult>({
  triggerLabel = "Bulk Upload",
  title,
  description,
  templateDescription = "Start from the Excel template. Mandatory fields are marked with * and dropdown lists reflect live workspace masters.",
  samplePath,
  sampleFileName,
  uploadPath,
  itemNoun,
  disabled = false,
  disabledTitle,
  buttonClassName,
  extractSummary,
  onImported,
}: BulkUploadModalProps<TResult>) {
  const [isOpen, setIsOpen] = useState(false);
  const [selectedFile, setSelectedFile] = useState<File | null>(null);
  const [isDragging, setIsDragging] = useState(false);
  const [uploading, setUploading] = useState(false);
  const [downloadingSample, setDownloadingSample] = useState(false);
  const [errorResult, setErrorResult] = useState<BulkUploadResult | null>(null);
  const fileInputRef = useRef<HTMLInputElement>(null);

  const resetModal = () => {
    setSelectedFile(null);
    setIsDragging(false);
    setErrorResult(null);
    if (fileInputRef.current) fileInputRef.current.value = "";
  };

  const handleDownloadSample = async () => {
    setDownloadingSample(true);
    try {
      await downloadBulkSample(samplePath, sampleFileName);
      toast.success("Sample Excel template downloaded successfully");
    } catch (err) {
      toast.error(err instanceof Error ? err.message : "Failed to download template");
    } finally {
      setDownloadingSample(false);
    }
  };

  const handleFileSelect = (file: File | undefined) => {
    if (!file) return;
    const ext = file.name.split(".").pop()?.toLowerCase();
    if (ext !== "xlsx") {
      toast.error("Invalid file format. Please attach an Excel (.xlsx) file.");
      return;
    }
    if (file.size > BULK_MAX_BYTES) {
      toast.error("File is too large. Maximum size allowed is 5 MB.");
      return;
    }
    setSelectedFile(file);
    setErrorResult(null);
  };

  const handleUpload = async () => {
    if (!selectedFile) {
      toast.error("Please attach an Excel (.xlsx) file first.");
      return;
    }

    setUploading(true);
    setErrorResult(null);
    try {
      const response = await uploadBulkFile<TResult>(uploadPath, selectedFile);
      const summary = extractSummary
        ? extractSummary(response)
        : (response as unknown as BulkUploadResult);

      if (summary.errors && summary.errors.length > 0) {
        setErrorResult(summary);
        toast.error(
          `Validation failed (${summary.failed} row${summary.failed === 1 ? "" : "s"} failed). Nothing was saved.`,
        );
        return;
      }

      await onImported(response, summary);
      toast.success(
        `${summary.created} ${itemNoun}${summary.created === 1 ? "" : "s"} successfully imported!`,
      );
      setIsOpen(false);
      resetModal();
    } catch (err) {
      toast.error(err instanceof Error ? err.message : "Failed to upload and validate file");
    } finally {
      setUploading(false);
    }
  };

  const handleDownloadErrorReport = () => {
    if (!errorResult?.errorReportBase64) return;
    downloadBase64Excel(
      errorResult.errorReportBase64,
      errorResult.errorReportFileName || "bulk-upload-error-report.xlsx",
    );
    toast.success("Error report downloaded");
  };

  return (
    <>
      <button
        type="button"
        disabled={disabled}
        title={disabled ? disabledTitle : undefined}
        onClick={() => {
          if (disabled) return;
          resetModal();
          setIsOpen(true);
        }}
        className={cn(
          "inline-flex items-center gap-1.5 rounded-md border border-input bg-card px-3 py-1.5 text-xs font-medium text-foreground hover:bg-accent shadow-2xs transition-colors cursor-pointer disabled:opacity-50 disabled:cursor-not-allowed",
          buttonClassName,
        )}
      >
        <Upload className="h-3.5 w-3.5 text-primary" />
        <span>{triggerLabel}</span>
      </button>

      <Dialog
        open={isOpen}
        onOpenChange={(open) => {
          setIsOpen(open);
          if (!open) resetModal();
        }}
      >
        <DialogContent
          disableAnimation
          overlayClassName="!duration-0 !animate-none"
          className={cn(
            "gap-0 overflow-hidden rounded-[20px] border-border/70 bg-card p-0 shadow-2xl !duration-0 !animate-none",
            errorResult ? "max-w-3xl" : "max-w-xl",
          )}
        >
          <div className="px-6 pb-2 pt-6">
            <DialogHeader className="space-y-1.5 text-left">
              <DialogTitle className="flex items-center gap-2 text-[17px] font-semibold tracking-[-0.022em] text-foreground">
                <FileSpreadsheet className="h-4.5 w-4.5 text-primary" />
                {title}
              </DialogTitle>
              <DialogDescription className="text-[13px] leading-snug text-muted-foreground">
                {description}
              </DialogDescription>
            </DialogHeader>
          </div>

          <div className="max-h-[70vh] space-y-5 overflow-y-auto px-6 py-5">
            {/* Step 1: Template Download */}
            <div className="flex items-start justify-between gap-4 rounded-xl border border-border/70 bg-muted/20 p-4">
              <div className="min-w-0 space-y-1">
                <h4 className="text-[14px] font-semibold tracking-[-0.015em] text-foreground">
                  1. Download Standard Template
                </h4>
                <p className="text-[12px] leading-snug text-muted-foreground">
                  {templateDescription}
                </p>
              </div>
              <Button
                type="button"
                variant="outline"
                size="sm"
                onClick={() => void handleDownloadSample()}
                disabled={downloadingSample || uploading}
                className="shrink-0"
              >
                <Download className="h-3.5 w-3.5" />
                {downloadingSample ? "Downloading…" : "Download"}
              </Button>
            </div>

            {/* Step 2: File Picker */}
            <div className="space-y-2">
              <div className="flex items-baseline justify-between gap-3">
                <h4 className="text-[14px] font-semibold tracking-[-0.015em] text-foreground">
                  2. Upload Filled Excel File
                </h4>
                <span className="text-[12px] text-muted-foreground">
                  .xlsx only, up to 5 MB · All-or-nothing validation
                </span>
              </div>

              <input
                ref={fileInputRef}
                type="file"
                accept=".xlsx,application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"
                className="hidden"
                onChange={(e) => handleFileSelect(e.target.files?.[0])}
              />

              <div
                onDragOver={(e) => {
                  e.preventDefault();
                  setIsDragging(true);
                }}
                onDragLeave={() => setIsDragging(false)}
                onDrop={(e) => {
                  e.preventDefault();
                  setIsDragging(false);
                  handleFileSelect(e.dataTransfer.files?.[0]);
                }}
                onClick={() => !selectedFile && fileInputRef.current?.click()}
                className={cn(
                  "flex min-h-32 flex-col items-center justify-center rounded-2xl border px-6 py-6 text-center transition-colors",
                  isDragging
                    ? "border-primary bg-primary/10"
                    : selectedFile
                      ? "cursor-default border-border bg-muted/40"
                      : "cursor-pointer border-dashed border-border bg-muted/25 hover:bg-muted/45",
                )}
              >
                {selectedFile ? (
                  <div className="flex w-full items-center justify-between gap-3 text-left">
                    <div className="flex min-w-0 items-center gap-3">
                      <span className="flex h-10 w-10 shrink-0 items-center justify-center rounded-full bg-success/15 text-success">
                        <FileCheck2 className="h-5 w-5" />
                      </span>
                      <div className="min-w-0">
                        <p className="truncate text-[14px] font-semibold text-foreground">
                          {selectedFile.name}
                        </p>
                        <p className="text-[12px] text-muted-foreground">
                          {(selectedFile.size / 1024).toFixed(1)} KB · Ready to validate &amp; import
                        </p>
                      </div>
                    </div>
                    <div className="flex shrink-0 items-center gap-1">
                      <Button
                        type="button"
                        variant="ghost"
                        size="sm"
                        onClick={(e) => {
                          e.stopPropagation();
                          fileInputRef.current?.click();
                        }}
                      >
                        <RefreshCw className="h-3.5 w-3.5" />
                        Change
                      </Button>
                      <Button
                        type="button"
                        variant="ghost"
                        size="icon"
                        onClick={(e) => {
                          e.stopPropagation();
                          resetModal();
                        }}
                        aria-label="Remove file"
                      >
                        <X className="h-4 w-4" />
                      </Button>
                    </div>
                  </div>
                ) : (
                  <div className="space-y-1.5">
                    <UploadCloud className="mx-auto h-7 w-7 text-muted-foreground" strokeWidth={1.75} />
                    <p className="text-[14px] font-semibold text-foreground">
                      Drop an Excel file here, or <span className="text-primary">browse</span>
                    </p>
                    <p className="text-[12px] text-muted-foreground">.xlsx files up to 5 MB</p>
                  </div>
                )}
              </div>
            </div>

            {/* Step 3: Strict Validation Error Report */}
            {errorResult && errorResult.errors.length > 0 && (
              <div className="space-y-3 rounded-xl border border-destructive/40 bg-destructive/5 p-4">
                <div className="flex flex-wrap items-center justify-between gap-2">
                  <div className="flex items-start gap-2">
                    <AlertCircle className="mt-0.5 h-4 w-4 shrink-0 text-destructive" />
                    <div>
                      <p className="text-xs font-semibold text-destructive">
                        Upload Rejected (Strict All-or-Nothing) — 0 {itemNoun}s imported
                      </p>
                      <p className="text-[11px] text-muted-foreground">
                        Fix the failed rows listed below and re-upload your Excel file.
                      </p>
                    </div>
                  </div>

                  <div className="flex items-center gap-2">
                    <Badge
                      variant="outline"
                      className="border-destructive/40 bg-destructive/10 text-[11px] text-destructive"
                    >
                      {errorResult.failed} failed row{errorResult.failed === 1 ? "" : "s"} ·{" "}
                      {errorResult.errors.length} error{errorResult.errors.length === 1 ? "" : "s"}
                    </Badge>
                    {errorResult.errorReportBase64 && (
                      <Button
                        type="button"
                        variant="outline"
                        size="sm"
                        onClick={handleDownloadErrorReport}
                        className="h-7 gap-1.5 border-destructive/40 text-xs text-destructive hover:bg-destructive/10"
                      >
                        <Download className="h-3.5 w-3.5" />
                        Download Error Report (.xlsx)
                      </Button>
                    )}
                  </div>
                </div>

                <div className="max-h-56 overflow-auto rounded-lg border border-border bg-card">
                  <table className="w-full text-left text-xs">
                    <thead className="sticky top-0 border-b border-border bg-muted/70 text-[11px] uppercase tracking-wide text-muted-foreground">
                      <tr>
                        <th className="px-3 py-2 font-semibold">Row #</th>
                        <th className="px-3 py-2 font-semibold">Record</th>
                        <th className="px-3 py-2 font-semibold">Field</th>
                        <th className="px-3 py-2 font-semibold">Error Message</th>
                      </tr>
                    </thead>
                    <tbody className="divide-y divide-border">
                      {errorResult.errors.map((err, idx) => (
                        <tr key={`${err.row}-${err.field}-${idx}`} className="hover:bg-destructive/5">
                          <td className="whitespace-nowrap px-3 py-2 font-mono font-semibold text-destructive">
                            Row {err.row}
                          </td>
                          <td className="max-w-[160px] truncate px-3 py-2 font-medium text-foreground" title={err.recordLabel || ""}>
                            {err.recordLabel || "—"}
                          </td>
                          <td className="whitespace-nowrap px-3 py-2 text-muted-foreground">
                            {err.field || "—"}
                          </td>
                          <td className="px-3 py-2 text-destructive">{err.message}</td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              </div>
            )}
          </div>

          <div className="flex items-center justify-end gap-2 border-t border-border/70 px-6 py-4">
            <Button type="button" variant="outline" onClick={() => setIsOpen(false)} disabled={uploading}>
              Cancel
            </Button>
            <Button type="button" disabled={!selectedFile || uploading} onClick={() => void handleUpload()}>
              {uploading ? (
                <>
                  <RefreshCw className="h-3.5 w-3.5 animate-spin" />
                  Validating &amp; Importing…
                </>
              ) : (
                <>
                  <Upload className="h-3.5 w-3.5" />
                  Upload &amp; Import
                </>
              )}
            </Button>
          </div>
        </DialogContent>
      </Dialog>
    </>
  );
}


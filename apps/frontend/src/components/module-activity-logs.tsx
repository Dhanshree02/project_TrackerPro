import { useCallback, useEffect, useState } from "react";
import { Clock, History, RefreshCw, Search, User } from "lucide-react";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogHeader,
  DialogTitle,
} from "@/components/ui/dialog";
import { Input } from "@/components/ui/input";
import {
  fetchModuleActivityLogs,
  type AuditModuleSlug,
  type ModuleActivityLog,
} from "@/lib/api/activity-logs";
import { cn, formatDateTimeDMY } from "@/lib/utils";

const ACTION_FILTERS = [
  { value: "all", label: "All Actions" },
  { value: "Created", label: "Created" },
  { value: "Updated", label: "Updated" },
  { value: "Deleted", label: "Deleted" },
] as const;

function actionBadgeClass(action: string): string {
  switch (action.toLowerCase()) {
    case "created":
      return "border-emerald-500/30 bg-emerald-500/10 text-emerald-700 dark:text-emerald-300";
    case "deleted":
      return "border-rose-500/30 bg-rose-500/10 text-rose-700 dark:text-rose-300";
    default:
      return "border-blue-500/30 bg-blue-500/10 text-blue-700 dark:text-blue-300";
  }
}

export interface ModuleActivityLogsPanelProps {
  module: AuditModuleSlug;
  entityId?: string;
  className?: string;
}

/**
 * Searchable, filterable Activity Logs feed for Admin users.
 */
export function ModuleActivityLogsPanel({
  module,
  entityId,
  className,
}: ModuleActivityLogsPanelProps) {
  const [logs, setLogs] = useState<ModuleActivityLog[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [search, setSearch] = useState("");
  const [actionFilter, setActionFilter] = useState<string>("all");

  const load = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      const data = await fetchModuleActivityLogs(module, {
        entityId,
        action: actionFilter,
        search,
        limit: 250,
      });
      setLogs(data);
    } catch (err) {
      setError(
        err instanceof Error ? err.message : "Failed to load activity logs.",
      );
    } finally {
      setLoading(false);
    }
  }, [module, entityId, actionFilter, search]);

  useEffect(() => {
    const timer = window.setTimeout(() => {
      void load();
    }, 150);
    return () => window.clearTimeout(timer);
  }, [load]);

  return (
    <div className={cn("space-y-4", className)}>
      <div className="flex flex-col gap-3 sm:flex-row sm:items-center sm:justify-between">
        <div className="relative flex-1 sm:max-w-sm">
          <Search className="pointer-events-none absolute left-3 top-1/2 h-3.5 w-3.5 -translate-y-1/2 text-muted-foreground" />
          <Input
            value={search}
            onChange={(e) => setSearch(e.target.value)}
            placeholder="Search by user, record, type, or details…"
            className="h-8 pl-8 text-xs"
          />
        </div>

        <div className="flex flex-wrap items-center gap-1.5">
          {ACTION_FILTERS.map((opt) => (
            <button
              key={opt.value}
              type="button"
              onClick={() => setActionFilter(opt.value)}
              className={cn(
                "rounded-md border px-2.5 py-1 text-xs font-medium transition-colors cursor-pointer",
                actionFilter === opt.value
                  ? "border-primary bg-primary text-primary-foreground"
                  : "border-border bg-card text-muted-foreground hover:bg-accent hover:text-foreground",
              )}
            >
              {opt.label}
            </button>
          ))}

          <Button
            type="button"
            variant="outline"
            size="sm"
            onClick={() => void load()}
            disabled={loading}
            className="h-7 gap-1.5 text-xs"
          >
            <RefreshCw className={cn("h-3 w-3", loading && "animate-spin")} />
            Refresh
          </Button>
        </div>
      </div>

      {error && (
        <div className="rounded-lg border border-destructive/40 bg-destructive/10 px-3 py-2 text-xs text-destructive">
          {error}
        </div>
      )}

      {loading && logs.length === 0 ? (
        <div className="flex items-center justify-center rounded-xl border border-border bg-card py-12 text-xs text-muted-foreground">
          Loading activity logs…
        </div>
      ) : logs.length === 0 ? (
        <div className="flex flex-col items-center justify-center gap-2 rounded-xl border border-dashed border-border bg-card/60 py-12 text-center">
          <History className="h-6 w-6 text-muted-foreground/60" />
          <p className="text-xs font-medium text-foreground">
            No activity logs recorded yet
          </p>
          <p className="text-[11px] text-muted-foreground">
            Create, update, and delete actions will appear here with user name, date, and time.
          </p>
        </div>
      ) : (
        <div className="overflow-x-auto rounded-xl border border-border bg-card">
          <table className="w-full text-left text-xs">
            <thead className="border-b border-border bg-muted/40 text-[11px] uppercase tracking-wide text-muted-foreground">
              <tr>
                <th className="px-3.5 py-2.5 font-semibold">Date &amp; Time</th>
                <th className="px-3.5 py-2.5 font-semibold">Action</th>
                <th className="px-3.5 py-2.5 font-semibold">Type &amp; Record</th>
                <th className="px-3.5 py-2.5 font-semibold">Details</th>
                <th className="px-3.5 py-2.5 font-semibold">Performed By</th>
              </tr>
            </thead>
            <tbody className="divide-y divide-border">
              {logs.map((log) => (
                <tr key={log.id} className="hover:bg-accent/30 transition-colors">
                  <td className="whitespace-nowrap px-3.5 py-2.5 font-mono text-[11px] text-muted-foreground">
                    <span className="inline-flex items-center gap-1.5">
                      <Clock className="h-3 w-3 shrink-0" />
                      {formatDateTimeDMY(log.createdAtUtc)}
                    </span>
                  </td>
                  <td className="whitespace-nowrap px-3.5 py-2.5">
                    <Badge
                      variant="outline"
                      className={cn(
                        "px-2 py-0.5 text-[10px] font-semibold",
                        actionBadgeClass(log.action),
                      )}
                    >
                      {log.action}
                    </Badge>
                  </td>
                  <td className="px-3.5 py-2.5">
                    <div className="font-medium text-foreground">{log.entityName}</div>
                    <div className="text-[10px] text-muted-foreground">
                      {log.entityType}
                    </div>
                  </td>
                  <td className="max-w-md px-3.5 py-2.5 text-muted-foreground">
                    {log.details || "—"}
                  </td>
                  <td className="px-3.5 py-2.5">
                    <div className="flex items-center gap-1.5 font-medium text-foreground">
                      <User className="h-3 w-3 shrink-0 text-muted-foreground" />
                      <span>{log.performedByName}</span>
                    </div>
                    {log.performedByEmail && (
                      <div className="text-[10px] text-muted-foreground">
                        {log.performedByEmail}
                      </div>
                    )}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </div>
  );
}

export interface ModuleActivityLogsModalProps {
  open: boolean;
  onOpenChange: (open: boolean) => void;
  module: AuditModuleSlug;
  entityId?: string;
  title: string;
  subtitle?: string;
}

/**
 * Modal dialog wrapper rendering ModuleActivityLogsPanel for list/header entry points.
 */
export function ModuleActivityLogsModal({
  open,
  onOpenChange,
  module,
  entityId,
  title,
  subtitle,
}: ModuleActivityLogsModalProps) {
  return (
    <Dialog open={open} onOpenChange={onOpenChange}>
      <DialogContent className="max-w-4xl">
        <DialogHeader>
          <DialogTitle className="flex items-center gap-2 text-base">
            <History className="h-4 w-4 text-primary" />
            {title}
          </DialogTitle>
          {subtitle && (
            <DialogDescription className="text-xs">{subtitle}</DialogDescription>
          )}
        </DialogHeader>
        <div className="max-h-[68vh] overflow-y-auto pr-1">
          {open && <ModuleActivityLogsPanel module={module} entityId={entityId} />}
        </div>
      </DialogContent>
    </Dialog>
  );
}


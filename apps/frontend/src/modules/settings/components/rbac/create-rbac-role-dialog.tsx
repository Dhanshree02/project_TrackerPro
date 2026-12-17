import { useEffect, useMemo, useState } from "react";
import { AlertCircle, Loader2, ShieldCheck } from "lucide-react";
import { toast } from "sonner";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from "@/components/ui/dialog";
import { Input } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { fetchSidebarModules, type SidebarModule } from "@/lib/api/catalogs";
import { createRole, saveRolePermissions, type ApiRole } from "@/lib/api/users";
import {
  AccessRows,
  applyAccessChange,
  buildRolePermissionsPayload,
  filterConfigurableSidebarModules,
  moduleRows,
  type ModuleAccess,
} from "@/modules/settings/components/rbac/rbac-access-matrix";

interface CreateRbacRoleDialogProps {
  open: boolean;
  initialName?: string;
  existingRoles?: Array<{ name: string; displayName?: string | null }>;
  onOpenChange: (open: boolean) => void;
  onCreated: (role: ApiRole) => void | Promise<void>;
}

/**
 * Modal for creating a new RBAC role and configuring its default module/submodule
 * permissions, starting with "None" selected for every item.
 */
export function CreateRbacRoleDialog({
  open,
  initialName = "",
  existingRoles = [],
  onOpenChange,
  onCreated,
}: CreateRbacRoleDialogProps) {
  const [roleName, setRoleName] = useState(initialName);
  const [description, setDescription] = useState("");
  const [modules, setModules] = useState<SidebarModule[]>([]);
  const [loadingModules, setLoadingModules] = useState(false);
  const [modulesError, setModulesError] = useState<string | null>(null);
  const [selectedAccess, setSelectedAccess] = useState<Record<string, ModuleAccess>>({});
  const [openIds, setOpenIds] = useState<Record<string, boolean>>({});
  const [saving, setSaving] = useState(false);
  const [errorMsg, setErrorMsg] = useState<string | null>(null);

  useEffect(() => {
    if (!open) return;
    setRoleName(initialName);
    setDescription("");
    setSelectedAccess({});
    setOpenIds({});
    setErrorMsg(null);
    setModulesError(null);

    if (modules.length > 0) return;
    let cancelled = false;
    setLoadingModules(true);
    fetchSidebarModules()
      .then((list) => {
        if (!cancelled) {
          setModules(filterConfigurableSidebarModules(list));
        }
      })
      .catch((error) => {
        if (!cancelled) {
          setModulesError(error instanceof Error ? error.message : "Could not load modules for RBAC access.");
        }
      })
      .finally(() => {
        if (!cancelled) setLoadingModules(false);
      });
    return () => {
      cancelled = true;
    };
  }, [open, initialName, modules.length]);

  const rows = useMemo(() => moduleRows(modules), [modules]);
  const selectedCount = Object.keys(selectedAccess).length;

  const toggleOpen = (id: string) => {
    setOpenIds((prev) => ({ ...prev, [id]: !prev[id] }));
  };

  const handleSetAccess = (moduleId: string, access: ModuleAccess | null) => {
    setSelectedAccess((prev) => applyAccessChange(prev, rows, moduleId, access) ?? prev);
  };

  const handleSave = async (event: React.FormEvent) => {
    event.preventDefault();
    const trimmed = roleName.trim();
    if (!trimmed) {
      setErrorMsg("RBAC Role name is required.");
      return;
    }
    if (trimmed.length > 50) {
      setErrorMsg("RBAC Role name must be 50 characters or fewer.");
      return;
    }
    const needle = trimmed.toLowerCase();
    const duplicate = existingRoles.find(
      (r) =>
        r.name.trim().toLowerCase() === needle ||
        (r.displayName ?? "").trim().toLowerCase() === needle,
    );
    if (duplicate) {
      setErrorMsg(`An RBAC role named "${duplicate.displayName || duplicate.name}" already exists.`);
      return;
    }

    setSaving(true);
    setErrorMsg(null);
    try {
      const created = await createRole({
        name: trimmed,
        displayName: trimmed,
        description: description.trim() || undefined,
      });

      const payload = buildRolePermissionsPayload(rows, selectedAccess, true);
      if (payload.length > 0) {
        await saveRolePermissions(created.id, payload);
      }

      if (typeof window !== "undefined") {
        window.dispatchEvent(new CustomEvent("permissions-updated", { detail: { roleId: created.id } }));
      }
      toast.success(`Created RBAC role "${created.displayName || created.name}"`);
      await onCreated(created);
      onOpenChange(false);
    } catch (error) {
      setErrorMsg(error instanceof Error && error.message ? error.message : "Could not create RBAC role.");
    } finally {
      setSaving(false);
    }
  };

  return (
    <Dialog open={open} onOpenChange={(next) => !saving && onOpenChange(next)}>
      <DialogContent className="flex max-h-[90vh] flex-col gap-0 overflow-hidden p-0 sm:max-w-3xl">
        <DialogHeader className="border-b border-border px-5 py-4">
          <div className="flex items-center gap-2.5 pr-6">
            <div className="flex h-8 w-8 shrink-0 items-center justify-center rounded-lg bg-primary/10 text-primary">
              <ShieldCheck className="h-4 w-4" />
            </div>
            <div>
              <DialogTitle className="text-sm font-semibold">Create RBAC Role &amp; Default Access</DialogTitle>
              <DialogDescription className="text-xs">
                All modules start with None access selected. Pick the default permissions for this new RBAC role.
              </DialogDescription>
            </div>
          </div>
        </DialogHeader>

        <form onSubmit={(event) => void handleSave(event)} className="flex min-h-0 flex-1 flex-col">
          <div className="space-y-4 overflow-y-auto px-5 py-4">
            {errorMsg && (
              <div className="flex items-center gap-1.5 rounded-md border border-destructive/30 bg-destructive/10 px-2.5 py-1.5 text-xs text-destructive">
                <AlertCircle className="h-3.5 w-3.5 shrink-0" />
                <span>{errorMsg}</span>
              </div>
            )}

            <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
              <div className="space-y-1.5">
                <Label htmlFor="new-rbac-role-name" className="text-xs font-medium">
                  RBAC Role Name <span className="text-destructive">*</span>
                </Label>
                <Input
                  id="new-rbac-role-name"
                  value={roleName}
                  onChange={(e) => setRoleName(e.target.value)}
                  placeholder="e.g. Security - Lead"
                  maxLength={50}
                  disabled={saving}
                  className="h-8 text-xs"
                  autoFocus
                />
              </div>
              <div className="space-y-1.5">
                <Label htmlFor="new-rbac-role-desc" className="text-xs font-medium">
                  Description <span className="text-muted-foreground font-normal">(optional)</span>
                </Label>
                <Input
                  id="new-rbac-role-desc"
                  value={description}
                  onChange={(e) => setDescription(e.target.value)}
                  placeholder="Brief summary of responsibilities"
                  maxLength={500}
                  disabled={saving}
                  className="h-8 text-xs"
                />
              </div>
            </div>

            <div className="space-y-2">
              <div className="flex items-center justify-between gap-2">
                <span className="text-xs font-semibold text-foreground">Default RBAC Access</span>
                <div className="flex items-center gap-2">
                  <Badge variant="secondary" className="px-2 py-0.5 text-[11px] font-normal">
                    {selectedCount === 0 ? "None selected (0)" : `${selectedCount} permission${selectedCount === 1 ? "" : "s"} selected`}
                  </Badge>
                  {selectedCount > 0 && (
                    <button
                      type="button"
                      onClick={() => setSelectedAccess({})}
                      disabled={saving}
                      className="text-[11px] font-medium text-muted-foreground hover:text-foreground underline-offset-2 hover:underline"
                    >
                      Clear to None
                    </button>
                  )}
                </div>
              </div>

              {modulesError && (
                <div className="flex items-center gap-1.5 rounded-md border border-destructive/30 bg-destructive/10 px-2.5 py-1.5 text-xs text-destructive">
                  <AlertCircle className="h-3.5 w-3.5 shrink-0" />
                  <span>{modulesError}</span>
                </div>
              )}

              <div className="overflow-hidden rounded-lg border border-border bg-card">
                <table className="w-full table-fixed text-sm">
                  <colgroup>
                    <col style={{ width: "40%" }} />
                    <col style={{ width: "15%" }} />
                    <col style={{ width: "13%" }} />
                    <col style={{ width: "16%" }} />
                    <col style={{ width: "16%" }} />
                  </colgroup>
                  <thead className="app-columns-head">
                    <tr className="border-b border-border bg-muted/40 text-left text-xs text-muted-foreground">
                      <th className="px-4 py-2.5 font-medium text-foreground">Module</th>
                      <th className="px-4 py-2.5 font-medium text-foreground">Type</th>
                      <th className="px-4 py-2.5 text-center font-medium text-foreground">None</th>
                      <th className="px-4 py-2.5 text-center font-medium text-foreground">Only view</th>
                      <th className="px-4 py-2.5 text-center font-medium text-foreground">View + Manage</th>
                    </tr>
                  </thead>
                  <tbody>
                    {loadingModules ? (
                      <tr>
                        <td colSpan={5} className="px-4 py-8 text-center text-xs text-muted-foreground">
                          <span className="inline-flex items-center gap-2">
                            <Loader2 className="size-4 animate-spin text-primary" />
                            Loading modules…
                          </span>
                        </td>
                      </tr>
                    ) : rows.length === 0 ? (
                      <tr>
                        <td colSpan={5} className="px-4 py-8 text-center text-xs text-muted-foreground">
                          No modules are in the catalog.
                        </td>
                      </tr>
                    ) : (
                      <AccessRows
                        rows={rows}
                        depth={0}
                        roleId="new-role"
                        parentAccess={null}
                        parentName=""
                        openIds={openIds}
                        selectedAccess={selectedAccess}
                        saving={saving}
                        showNoneColumn
                        showDefaultInfo={false}
                        onToggle={toggleOpen}
                        onSetAccess={handleSetAccess}
                      />
                    )}
                  </tbody>
                </table>
              </div>
            </div>
          </div>

          <DialogFooter className="border-t border-border bg-muted/20 px-5 py-3">
            <Button
              type="button"
              variant="outline"
              size="sm"
              className="h-8 text-xs"
              disabled={saving}
              onClick={() => onOpenChange(false)}
            >
              Cancel
            </Button>
            <Button type="submit" size="sm" className="h-8 gap-1.5 text-xs" disabled={saving || loadingModules}>
              {saving && <Loader2 className="h-3.5 w-3.5 animate-spin" />}
              Create Role &amp; Save Default Access
            </Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  );
}


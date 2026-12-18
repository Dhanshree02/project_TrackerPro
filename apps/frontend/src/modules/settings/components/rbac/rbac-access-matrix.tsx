import { Fragment } from "react";
import { Info } from "lucide-react";
import { DisclosureTriangleIcon } from "@/components/disclosure-controls";
import type {
  SidebarModule,
  SidebarSubModule,
  SidebarTab,
  SidebarWidget,
} from "@/lib/api/catalogs";
import type { ApiRolePermission } from "@/lib/api/users";
import { cn } from "@/lib/utils";

export type ModuleAccess = "view" | "view-manage";
export type AccessKind = "module" | "submodule" | "widget" | "tab";

export const kindLabel: Record<AccessKind, string> = {
  module: "Module",
  submodule: "Sub module",
  widget: "Widget",
  tab: "Tab",
};

export const kindBubble: Record<AccessKind, string> = {
  module: "border-primary/30 bg-primary/10 text-primary",
  submodule: "border-chart-3/30 bg-chart-3/15 text-chart-3",
  widget: "border-warning/40 bg-warning/15 text-warning",
  tab: "border-success/30 bg-success/15 text-success",
};

export type AccessRow = {
  id: string;
  name: string;
  sortOrder: number;
  kind: AccessKind;
  children: AccessRow[];
};

const SETTINGS_MODULE_ID = "fcb69b3e-e5aa-49bb-921f-7793f0a8c90d";

/** Exclude Settings module from RBAC permission matrices to prevent access looping. */
export function filterConfigurableSidebarModules(modules: SidebarModule[]): SidebarModule[] {
  return modules.filter(
    (m) =>
      m.code?.toLowerCase() !== "settings" &&
      m.name?.toLowerCase() !== "settings" &&
      m.id !== SETTINGS_MODULE_ID,
  );
}

function byCatalogOrder<T extends { sortOrder: number; name: string }>(rows: T[]) {
  return [...rows].sort((a, b) => a.sortOrder - b.sortOrder || a.name.localeCompare(b.name));
}

function tabRows(rows: SidebarTab[]): AccessRow[] {
  return byCatalogOrder(rows).map((row) => ({
    id: row.id,
    name: row.name,
    sortOrder: row.sortOrder,
    kind: "tab",
    children: tabRows(row.children ?? []),
  }));
}

function submoduleRows(rows: SidebarSubModule[]): AccessRow[] {
  return byCatalogOrder(rows).map((row) => ({
    id: row.id,
    name: row.name,
    sortOrder: row.sortOrder,
    kind: "submodule",
    children: [...submoduleRows(row.children ?? []), ...tabRows(row.tabs ?? [])],
  }));
}

function widgetRows(rows: SidebarWidget[]): AccessRow[] {
  return byCatalogOrder(rows).map((row) => ({
    id: row.id,
    name: row.name,
    sortOrder: row.sortOrder,
    kind: "widget",
    children: [],
  }));
}

export function moduleRows(modules: SidebarModule[]): AccessRow[] {
  return byCatalogOrder(modules).map((module) => ({
    id: module.id,
    name: module.name,
    sortOrder: module.sortOrder,
    kind: "module",
    children: [
      ...submoduleRows(module.subModules ?? []),
      ...widgetRows(module.widgets ?? []),
      ...tabRows(module.tabs ?? []),
    ],
  }));
}

export function locateRow(
  rows: AccessRow[],
  id: string,
  parent: AccessRow | null = null,
): { row: AccessRow; parent: AccessRow | null } | null {
  for (const row of rows) {
    if (row.id === id) return { row, parent };
    const nested = locateRow(row.children, id, row);
    if (nested) return nested;
  }
  return null;
}

export function descendantIds(row: AccessRow): string[] {
  return row.children.flatMap((child) => [child.id, ...descendantIds(child)]);
}

export function isViewOnlyRow(row?: AccessRow | null, parent?: AccessRow | null | string): boolean {
  if (!row) return false;
  const pName = typeof parent === "string" ? parent : parent?.name ?? "";
  const isEmployeeDetailTab = row.kind === "tab" && pName.toLowerCase() === "employee detail";
  const isExitSummary = row.kind === "submodule" && row.name.toLowerCase() === "exit summary";
  const isHealthAlerts = pName.toLowerCase() === "health" && row.name.toLowerCase() === "alerts";
  const isHealthEscalations =
    pName.toLowerCase() === "health" &&
    (row.name.toLowerCase() === "escalations" || row.name.toLowerCase() === "escalation");
  const isMyTeamTab =
    row.kind === "tab" &&
    pName.toLowerCase() === "team dashboard" &&
    (row.name.toLowerCase() === "my team" || row.name.toLowerCase() === "my peers");
  return isEmployeeDetailTab || isExitSummary || isHealthAlerts || isHealthEscalations || isMyTeamTab;
}

export function isViewManageOnlyRow(row?: AccessRow | null, parent?: AccessRow | null | string): boolean {
  if (!row) return false;
  const pName = typeof parent === "string" ? parent : parent?.name ?? "";
  const isTimesheetTab = row.kind === "tab" && pName.toLowerCase() === "timesheets";
  const isTimesheetsSubmodule = row.kind === "submodule" && row.name.toLowerCase() === "timesheets";
  return isTimesheetTab || isTimesheetsSubmodule;
}

const WBS_BILLING_STATUS_ID = "c1a11111-0004-4000-8000-000000000001";

/**
 * Billing Status under Project -> WBS is managed independently by the Admin so toggling it
 * never alters existing WBS permissions (and toggling WBS never overrides Billing Status).
 */
export function isIndependentPermissionRow(row?: AccessRow | null, parent?: AccessRow | null | string): boolean {
  if (!row) return false;
  if (row.id.toLowerCase() === WBS_BILLING_STATUS_ID) return true;
  const pName = typeof parent === "string" ? parent : parent?.name ?? "";
  return row.kind === "tab" && row.name.toLowerCase() === "billing status" && pName.toLowerCase() === "wbs";
}

/**
 * Applies a single permission toggle/selection while enforcing parent-child inheritance
 * and view-only / view-manage-only module constraints.
 */
export function applyAccessChange(
  previous: Record<string, ModuleAccess>,
  rows: AccessRow[],
  moduleId: string,
  access: ModuleAccess | null,
): Record<string, ModuleAccess> | null {
  const current = { ...previous };
  const located = locateRow(rows, moduleId);
  const viewOnly = isViewOnlyRow(located?.row, located?.parent);
  const manageOnly = isViewManageOnlyRow(located?.row, located?.parent);
  const independent = isIndependentPermissionRow(located?.row, located?.parent);

  if (viewOnly && access === "view-manage") {
    access = "view";
  }
  if (manageOnly && access === "view") {
    access = "view-manage";
  }

  const parentAccess = located?.parent ? current[located.parent.id] : undefined;
  const isTimesheetsUnderMyTeam =
    located?.row.kind === "submodule" &&
    located.row.name.toLowerCase() === "timesheets" &&
    located.parent?.name.toLowerCase() === "my team";

  if (access !== null && located?.parent && !independent) {
    if (!parentAccess) return null;
    if (access === "view-manage" && parentAccess !== "view-manage" && !isTimesheetsUnderMyTeam) {
      return null;
    }
  }

  if (access === null) {
    delete current[moduleId];
    if (located) {
      for (const id of descendantIds(located.row)) {
        const childLoc = locateRow(rows, id);
        if (!isIndependentPermissionRow(childLoc?.row, childLoc?.parent)) {
          delete current[id];
        }
      }
    }
  } else {
    current[moduleId] = access;
    if (access === "view" && located) {
      for (const id of descendantIds(located.row)) {
        if (current[id] === "view-manage") {
          const childLoc = locateRow(rows, id);
          if (isIndependentPermissionRow(childLoc?.row, childLoc?.parent)) {
            continue;
          }
          if (isViewManageOnlyRow(childLoc?.row, childLoc?.parent)) {
            delete current[id];
          } else {
            current[id] = "view";
          }
        }
      }
    }
  }

  return current;
}

/** Converts an access map into the API payload, optionally persisting default baseline columns. */
export function buildRolePermissionsPayload(
  rows: AccessRow[],
  accessMap: Record<string, ModuleAccess>,
  includeDefaults = false,
): ApiRolePermission[] {
  return Object.entries(accessMap).map(([itemId, access]) => {
    const located = locateRow(rows, itemId);
    const viewOnly = isViewOnlyRow(located?.row, located?.parent);
    const manageOnly = isViewManageOnlyRow(located?.row, located?.parent);
    const effectiveAccess =
      viewOnly && access === "view-manage" ? "view" : manageOnly ? "view-manage" : access;
    const canView = effectiveAccess === "view" || effectiveAccess === "view-manage" ? 1 : 0;
    const canManage = effectiveAccess === "view-manage" ? 1 : 0;
    return includeDefaults
      ? {
          itemId,
          itemType: located?.row.kind ?? "module",
          canView,
          canManage,
          defaultCanView: canView,
          defaultCanManage: canManage,
        }
      : {
          itemId,
          itemType: located?.row.kind ?? "module",
          canView,
          canManage,
        };
  });
}

export function AccessRows({
  rows,
  depth,
  roleId,
  parentAccess,
  parentName,
  openIds,
  selectedAccess,
  defaultAccess,
  saving,
  showNoneColumn = false,
  showDefaultInfo = true,
  onToggle,
  onSetAccess,
}: {
  rows: AccessRow[];
  depth: number;
  roleId: string;
  parentAccess: ModuleAccess | null;
  parentName: string;
  openIds: Record<string, boolean>;
  selectedAccess: Record<string, ModuleAccess>;
  defaultAccess?: Record<string, ModuleAccess>;
  saving?: boolean;
  showNoneColumn?: boolean;
  showDefaultInfo?: boolean;
  onToggle: (id: string) => void;
  onSetAccess: (id: string, access: ModuleAccess | null) => void;
}) {
  return rows.map((row) => {
    const isChild = depth > 0;
    const isDashboardModule = row.kind === "module" && row.name.toLowerCase() === "dashboard";
    const isWidget = row.kind === "widget";
    const viewOnly = isViewOnlyRow(row, parentName);
    const manageOnly = isViewManageOnlyRow(row, parentName);
    const access = viewOnly && selectedAccess[row.id] === "view-manage" ? "view" : selectedAccess[row.id];
    const hasChildren = row.children.length > 0;
    const open = hasChildren && !!openIds[row.id];

    const baseline = defaultAccess?.[row.id] ?? null;
    const baselineLabel =
      baseline === "view-manage"
        ? "Default: View + Manage"
        : baseline === "view"
          ? "Default: Only View"
          : "Default: No Access";

    const viewManageSupported = !isDashboardModule && !isWidget && !viewOnly;
    const viewSupported = !manageOnly;
    const independent = isIndependentPermissionRow(row, parentName);

    const noneDisabled = !roleId || !!saving;
    const viewDisabled = !roleId || !!saving || (isChild && !independent && !parentAccess) || !viewSupported;

    const isTimesheetsUnderMyTeam =
      row.kind === "submodule" &&
      row.name.toLowerCase() === "timesheets" &&
      parentName.toLowerCase() === "my team";

    const manageDisabled =
      !roleId ||
      !!saving ||
      !viewManageSupported ||
      (isChild && !independent && parentAccess !== "view-manage" && !isTimesheetsUnderMyTeam);

    return (
      <Fragment key={row.id}>
        <tr className="border-b border-border last:border-b-0">
          <td
            className={cn(
              "min-w-0 overflow-hidden py-2.5 pr-4 text-foreground",
              depth === 0 ? "font-medium" : "font-normal",
            )}
            style={{ paddingLeft: 12 + depth * 28 }}
          >
            <span className="flex min-w-0 items-center gap-1.5">
              {hasChildren ? (
                <button
                  type="button"
                  aria-expanded={open}
                  aria-label={open ? `Hide rows under ${row.name}` : `Show rows under ${row.name}`}
                  onClick={() => onToggle(row.id)}
                  className="inline-flex size-6 shrink-0 items-center justify-center rounded text-muted-foreground hover:bg-muted hover:text-foreground"
                >
                  <DisclosureTriangleIcon expanded={open} className="size-4" />
                </button>
              ) : (
                <span className="size-6 shrink-0" aria-hidden />
              )}
              <span className="min-w-0 truncate">{row.name}</span>
              {showDefaultInfo && roleId && (
                <span
                  title={baselineLabel}
                  aria-label={baselineLabel}
                  className="inline-flex items-center justify-center text-muted-foreground/50 hover:text-muted-foreground transition-colors cursor-default"
                >
                  <Info className="size-3" />
                </span>
              )}
            </span>
          </td>
          <td className="px-4 py-3">
            <span
              className={cn(
                "inline-flex items-center rounded-full border px-2.5 py-0.5 text-xs font-medium leading-none",
                kindBubble[row.kind],
              )}
            >
              {kindLabel[row.kind]}
            </span>
          </td>
          {showNoneColumn && (
            <td
              className={cn(
                "px-4 py-3 text-center",
                noneDisabled ? "cursor-not-allowed" : "cursor-pointer",
              )}
              onClick={() => {
                if (noneDisabled) return;
                onSetAccess(row.id, null);
              }}
            >
              <AccessRadio
                checked={!access}
                disabled={noneDisabled}
                label={`No access for ${row.name}`}
                title="No access"
                onChange={() => onSetAccess(row.id, null)}
                onClear={() => onSetAccess(row.id, null)}
                clearOnSecondClick={false}
              />
            </td>
          )}
          <td
            className={cn(
              "px-4 py-3 text-center",
              !viewSupported || viewDisabled ? "cursor-not-allowed" : "cursor-pointer",
            )}
            onClick={() => {
              if (!viewSupported || viewDisabled) return;
              if (access === "view" && !showNoneColumn) onSetAccess(row.id, null);
              else onSetAccess(row.id, "view");
            }}
          >
            {viewSupported ? (
              <AccessRadio
                checked={access === "view"}
                disabled={viewDisabled}
                label={`Only view for ${row.name}`}
                title={viewDisabled && parentName ? `Give ${parentName} access first` : undefined}
                onChange={() => onSetAccess(row.id, "view")}
                onClear={() => onSetAccess(row.id, null)}
                clearOnSecondClick={!showNoneColumn}
              />
            ) : (
              <span className="text-xs text-muted-foreground/60 select-none">—</span>
            )}
          </td>
          <td
            className={cn(
              "px-4 py-3 text-center",
              !viewManageSupported || manageDisabled ? "cursor-not-allowed" : "cursor-pointer",
            )}
            onClick={() => {
              if (!viewManageSupported || manageDisabled) return;
              if (access === "view-manage" && !showNoneColumn) onSetAccess(row.id, null);
              else onSetAccess(row.id, "view-manage");
            }}
          >
            {viewManageSupported ? (
              <AccessRadio
                checked={access === "view-manage"}
                disabled={manageDisabled}
                label={`View and manage for ${row.name}`}
                title={
                  manageDisabled && parentName
                    ? parentAccess
                      ? `View + Manage on ${parentName} is required`
                      : `Give ${parentName} access first`
                    : undefined
                }
                onChange={() => onSetAccess(row.id, "view-manage")}
                onClear={() => onSetAccess(row.id, null)}
                clearOnSecondClick={!showNoneColumn}
              />
            ) : (
              <span className="text-xs text-muted-foreground/60 select-none">—</span>
            )}
          </td>
        </tr>
        {open && (
          <AccessRows
            rows={row.children}
            depth={depth + 1}
            roleId={roleId}
            parentAccess={access ?? null}
            parentName={row.name}
            openIds={openIds}
            selectedAccess={selectedAccess}
            defaultAccess={defaultAccess}
            saving={saving}
            showNoneColumn={showNoneColumn}
            showDefaultInfo={showDefaultInfo}
            onToggle={onToggle}
            onSetAccess={onSetAccess}
          />
        )}
      </Fragment>
    );
  });
}

export function AccessRadio({
  checked,
  disabled,
  label,
  title,
  onChange,
  onClear,
  clearOnSecondClick = true,
}: {
  checked: boolean;
  disabled: boolean;
  label: string;
  title?: string;
  onChange: () => void;
  onClear: () => void;
  clearOnSecondClick?: boolean;
}) {
  const handleClick = (e: React.MouseEvent<HTMLButtonElement>) => {
    e.stopPropagation();
    if (disabled) return;
    if (checked && clearOnSecondClick) {
      onClear();
    } else {
      onChange();
    }
  };

  const resolvedTitle = disabled
    ? title
    : checked && clearOnSecondClick
      ? "Click to unselect"
      : title || label;

  return (
    <button
      type="button"
      role="radio"
      aria-checked={checked}
      aria-label={label}
      disabled={disabled}
      title={resolvedTitle}
      onClick={handleClick}
      className={cn(
        "inline-flex size-7 items-center justify-center rounded-full transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring focus-visible:ring-offset-2",
        disabled ? "cursor-not-allowed opacity-40" : "cursor-pointer hover:bg-muted/70",
      )}
    >
      <span
        className={cn(
          "size-4 rounded-full border transition-all flex items-center justify-center",
          checked
            ? "border-primary text-primary"
            : "border-muted-foreground/40 hover:border-primary/70",
          disabled && "border-muted-foreground/30 opacity-40",
        )}
      >
        {checked && <span className="size-2 rounded-full bg-primary" />}
      </span>
    </button>
  );
}


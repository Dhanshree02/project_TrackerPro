import { getRouteApi, Link, Navigate, useNavigate, useRouterState } from "@tanstack/react-router";
import { useEffect, useMemo, useState } from "react";
import {
  ChevronRight,
  ChevronDown,
  Mail,
  Building2,
  Phone,
  Layers,
  User,
  UserRound,
  Pencil,
  Plus,
  Check,
  X,
  Search,
  StickyNote,
  Eye,
  Info,
  FileText,
  Briefcase,
  MapPin,
  Tag,
  UserCheck,
  Loader2,
  History,
} from "lucide-react";
import { AppShell } from "@/components/app-shell";
import { ModuleActivityLogsModal } from "@/components/module-activity-logs";
import { useRoleContext } from "@/lib/role-context";
import { usePermissions } from "@/lib/permissions";
import { HealthPill, ProgressBar } from "@/components/pills";
import { KycDocPreviewModal } from "@/modules/customers/components/kyc-preview-modal";
import {
  fetchClient,
  mapApiClient,
  updateClient,
  formatCustomerId,
  getSubVentureKycUrl,
  fetchClientManagerChangeRequests,
  requestClientManagerChange,
  type ApiManagerChangeRequest,
} from "@/modules/customers/api/clients";
import { EditCustomerInfoModal } from "@/modules/customers/components/edit-customer-info-modal";
import { EditSubVentureModal } from "@/modules/customers/components/edit-sub-venture-modal";
import { NewClientModal } from "@/modules/customers/pages/customers-list-page";
import {
  DropdownMenu,
  DropdownMenuTrigger,
  DropdownMenuContent,
  DropdownMenuItem,
} from "@/components/ui/dropdown-menu";
import {
  Tooltip,
  TooltipContent,
  TooltipProvider,
  TooltipTrigger,
} from "@/components/ui/tooltip";
import { fetchSalesManagers, filterSalesManagers } from "@/lib/sales-managers";
import { fetchEngagementManagers, filterEngagementManagers } from "@/lib/engagement-managers";
import { fetchClientForRoute } from "@/lib/client-route-id";
import { SearchableSelect } from "@/components/creatable-catalog-select";
import {
  fetchAllEmployees,
  fetchDesignationOptions,
  fetchEmployees,
  type ApiEmployeeListItem,
} from "@/modules/employees/api/employees";
import { categorizeClientProjects } from "@/lib/client-project-counts";
import { fetchProjects, mapApiProjectToProject } from "@/modules/projects/api/projects";
import { fyFromWbs, inFinancialYears, useFinancialYear } from "@/lib/financial-year";
import { type Client, type Project } from "@/lib/domain-models";
import { cn, formatDateDMY } from "@/lib/utils";
import { toast } from "sonner";

async function fetchEmployeesByDesignation(designationId: string): Promise<ApiEmployeeListItem[]> {
  const page = await fetchEmployees({
    designationId,
    perPage: 100,
    status: "Active",
  });
  return page.items;
}

// Small inline avatar bubble (initials)
function AvatarBubble({ name, size = 22 }: { name: string; size?: number }) {
  const initials = name
    .split(" ")
    .map((w) => w[0])
    .join("")
    .slice(0, 2)
    .toUpperCase();
  return (
    <span
      style={{ width: size, height: size, fontSize: size * 0.38 }}
      className="inline-flex shrink-0 items-center justify-center rounded-full bg-gradient-to-br from-primary to-info font-semibold text-primary-foreground"
    >
      {initials}
    </span>
  );
}

type FilterTab = "all" | "new" | "ongoing" | "completed" | "archived" | "on_hold";
type HealthFilter = "all" | "healthy" | "at_risk" | "critical";

const customerDetailRoute = getRouteApi("/customers/$clientId");

// Format IDs as CL-XXXXXX or PR-XXXXXX
const fmtClientId = (id: string) => `CL-${id.replace(/\D/g, "").padStart(6, "0")}`;
const fmtProjectId = (id: string) => `PR-${id.replace(/\D/g, "").padStart(6, "0")}`;

export function CustomerDetailPage() {
  const { years } = useFinancialYear();
  const { client: routeClient } = customerDetailRoute.useLoaderData();
  const { clientId } = customerDetailRoute.useParams();
  const searchParams = customerDetailRoute.useSearch();
  const { isDhanshree, isSales, isAdmin, isAdminLogin } = useRoleContext();
  const { canView, canManage, loading: permissionsLoading } = usePermissions();
  const navigate = useNavigate();

  const canViewCustomerDetail = canView("customer-detail");
  const canManageCustomerDetail = canManage("customer-detail");
  const canOnboardSubVenture = canManageCustomerDetail || canManage("customers");

  const [filter, setFilter] = useState<FilterTab>(searchParams.status || "all");
  const [healthFilter, setHealthFilter] = useState<HealthFilter>("all");
  const [selectedSpoc, setSelectedSpoc] = useState<number | null>(null);
  const [svFilter, setSvFilter] = useState<string>("all");
  const [kycPreviewOpen, setKycPreviewOpen] = useState(false);
  const [editCustomerOpen, setEditCustomerOpen] = useState(false);
  const [editSubVentureOpen, setEditSubVentureOpen] = useState(false);
  const [onboardSubVentureOpen, setOnboardSubVentureOpen] = useState(false);
  const [activityLogsOpen, setActivityLogsOpen] = useState(false);

  useEffect(() => {
    if (searchParams.status) {
      setFilter(searchParams.status);
    }
  }, [searchParams.status]);

  const locationHash = useRouterState({ select: (state) => state.location.hash });

  useEffect(() => {
    setSelectedSpoc(null);
    setHealthFilter("all");
    setOnboardSubVentureOpen(false);
  }, [clientId]);

  useEffect(() => {
    const raw = locationHash.startsWith("#") ? locationHash.slice(1) : locationHash;
    setSvFilter(raw.startsWith("sv=") ? decodeURIComponent(raw.slice(3)) : "all");
  }, [locationHash]);

  // Resolve API-backed clients (GUID ids) lazily on the
  // client so hard loads / refreshes work even when the loader couldn't fetch.
  const [client, setClient] = useState<Client | undefined>(routeClient);
  // Start loading when the loader couldn't resolve the client (API-backed ids)
  // so hard loads show a spinner instead of a flash of "not found".
  const [clientLoading, setClientLoading] = useState(!routeClient);


  useEffect(() => {
    if (routeClient) {
      setClient(routeClient);
      return;
    }
    let cancelled = false;
    setClientLoading(true);
    fetchClientForRoute(clientId)
      .then((api) => {
        if (!cancelled) setClient(api ? mapApiClient(api) : undefined);
      })
      .catch(() => {
        if (!cancelled) setClient(undefined);
      })
      .finally(() => {
        if (!cancelled) setClientLoading(false);
      });
    return () => {
      cancelled = true;
    };
  }, [routeClient, clientId]);

  // Projects for this customer come from the projects API (client id + sub-venture name).
  const [clientProjects, setClientProjects] = useState<Project[]>([]);
  const [managerChangeRequests, setManagerChangeRequests] = useState<ApiManagerChangeRequest[]>([]);
  useEffect(() => {
    if (!client?.id) {
      setClientProjects([]);
      setManagerChangeRequests([]);
      return;
    }
    let cancelled = false;
    Promise.all([
      fetchProjects({ clientId: client.id, perPage: 500 }),
      fetchClientManagerChangeRequests(client.id).catch(() => [] as ApiManagerChangeRequest[]),
    ])
      .then(([page, changeReqs]) => {
        if (cancelled) return;
        setClientProjects((page.items ?? []).map((item) => mapApiProjectToProject(item) as Project));
        setManagerChangeRequests(changeReqs);
      })
      .catch(() => {
        if (!cancelled) {
          setClientProjects([]);
          setManagerChangeRequests([]);
        }
      });
    return () => {
      cancelled = true;
    };
  }, [client?.id]);

  const pendingEmRequest = useMemo(
    () =>
      managerChangeRequests.find(
        (r) =>
          r.managerRole === "Engagement Manager" &&
          (r.status === "Pending" || r.status === "Hold" || r.status === "Request Changes"),
      ) ?? null,
    [managerChangeRequests],
  );

  const pendingSmRequest = useMemo(
    () =>
      managerChangeRequests.find(
        (r) =>
          r.managerRole === "Sales Manager" &&
          (r.status === "Pending" || r.status === "Hold" || r.status === "Request Changes"),
      ) ?? null,
    [managerChangeRequests],
  );

  // EM — current value from clients.EngagementManager (DB); candidates from
  // employees whose designation is "Engagement Manager" (mst_designations).
  const [emName, setEmName] = useState<string>(client?.engagementManager?.trim() || "—");
  useEffect(() => {
    setEmName(client?.engagementManager?.trim() || "—");
  }, [client?.id, client?.engagementManager]);
  const [showEMPicker, setShowEMPicker] = useState(false);
  const [emSearch, setEmSearch] = useState("");
  const [emPool, setEmPool] = useState<ApiEmployeeListItem[]>([]);
  const [emLoading, setEmLoading] = useState(false);
  const [emSaving, setEmSaving] = useState(false);

  const loadEngagementManagers = async () => {
    setEmLoading(true);
    try {
      const items = await fetchEngagementManagers();
      setEmPool(items);
    } catch {
      setEmPool([]);
      toast.error("Could not load Engagement Managers");
    } finally {
      setEmLoading(false);
    }
  };

  useEffect(() => {
    void loadEngagementManagers();
  }, []);

  const filteredEmPool = useMemo(() => {
    return filterEngagementManagers(emPool, emSearch);
  }, [emPool, emSearch]);

  const openEmPicker = () => {
    if (!canManageCustomerDetail) return;
    setEmSearch("");
    setShowEMPicker(true);
    void loadEngagementManagers();
  };

  interface ManagerChangeConfirmation {
    role: "Engagement Manager" | "Sales Manager";
    employee: ApiEmployeeListItem;
  }
  const [confirmManagerChange, setConfirmManagerChange] = useState<ManagerChangeConfirmation | null>(null);

  const handleSelectEm = (employee: ApiEmployeeListItem) => {
    if (emName === employee.fullName) {
      setShowEMPicker(false);
      return;
    }
    setConfirmManagerChange({
      role: "Engagement Manager",
      employee,
    });
  };

  const handleSelectSm = (employee: ApiEmployeeListItem) => {
    if (smName === employee.fullName) {
      setShowSMPicker(false);
      return;
    }
    setConfirmManagerChange({
      role: "Sales Manager",
      employee,
    });
  };

  const executeManagerChange = async () => {
    if (!client || !confirmManagerChange || !canManageCustomerDetail) return;
    const { role, employee } = confirmManagerChange;

    if (role === "Engagement Manager") {
      setEmSaving(true);
      try {
        await requestClientManagerChange(client.id, {
          managerRole: "Engagement Manager",
          requestedManagerName: employee.fullName,
          requestedManagerId: employee.id,
        });
        const freshReqs = await fetchClientManagerChangeRequests(client.id).catch(() => managerChangeRequests);
        setManagerChangeRequests(freshReqs);
        setConfirmManagerChange(null);
        setShowEMPicker(false);
        setEmSearch("");
        toast.success(`Approval request sent to HOD to change Engagement Manager to ${employee.fullName}`);
      } catch (error) {
        toast.error(error instanceof Error ? error.message : "Could not submit Engagement Manager change request");
      } finally {
        setEmSaving(false);
      }
    } else {
      setSmSaving(true);
      try {
        await requestClientManagerChange(client.id, {
          managerRole: "Sales Manager",
          requestedManagerName: employee.fullName,
          requestedManagerId: employee.id,
        });
        const freshReqs = await fetchClientManagerChangeRequests(client.id).catch(() => managerChangeRequests);
        setManagerChangeRequests(freshReqs);
        setConfirmManagerChange(null);
        setShowSMPicker(false);
        setSmSearch("");
        toast.success(`Approval request sent to HOD to change Sales Manager to ${employee.fullName}`);
      } catch (error) {
        toast.error(error instanceof Error ? error.message : "Could not submit Sales Manager change request");
      } finally {
        setSmSaving(false);
      }
    }
  };

  // Sales Manager — current value from clients.SalesManager (DB); candidates from
  // employees whose department is Functional - Sales.
  const [smName, setSmName] = useState<string>(client?.salesManager?.trim() || "—");
  useEffect(() => {
    setSmName(client?.salesManager?.trim() || "—");
  }, [client?.id, client?.salesManager]);
  const [showSMPicker, setShowSMPicker] = useState(false);
  const [smSearch, setSmSearch] = useState("");
  const [smPool, setSmPool] = useState<ApiEmployeeListItem[]>([]);
  const [smLoading, setSmLoading] = useState(false);
  const [smSaving, setSmSaving] = useState(false);

  useEffect(() => {
    if (!showEMPicker && !showSMPicker) return;
    const html = document.documentElement;
    const body = document.body;
    const prevHtmlOverflow = html.style.overflow;
    const prevBodyOverflow = body.style.overflow;
    const scrollX = window.scrollX;
    const scrollY = window.scrollY;
    html.style.overflow = "hidden";
    body.style.overflow = "hidden";

    const pinPage = () => {
      if (window.scrollX !== scrollX || window.scrollY !== scrollY) {
        window.scrollTo(scrollX, scrollY);
      }
    };
    const blockBackgroundScroll = (event: Event) => {
      const target = event.target;
      if (target instanceof Element && target.closest("[data-manager-scroll]")) return;
      event.preventDefault();
    };
    window.addEventListener("scroll", pinPage);
    window.addEventListener("wheel", blockBackgroundScroll, { passive: false });
    window.addEventListener("touchmove", blockBackgroundScroll, { passive: false });

    return () => {
      html.style.overflow = prevHtmlOverflow;
      body.style.overflow = prevBodyOverflow;
      window.removeEventListener("scroll", pinPage);
      window.removeEventListener("wheel", blockBackgroundScroll);
      window.removeEventListener("touchmove", blockBackgroundScroll);
    };
  }, [showEMPicker, showSMPicker]);

  const loadSalesManagers = async () => {
    setSmLoading(true);
    try {
      const items = await fetchSalesManagers();
      setSmPool(items);
    } catch {
      setSmPool([]);
      toast.error("Could not load Sales Managers");
    } finally {
      setSmLoading(false);
    }
  };

  useEffect(() => {
    void loadSalesManagers();
  }, []);

  const filteredSmPool = useMemo(() => {
    return filterSalesManagers(smPool, smSearch);
  }, [smPool, smSearch]);

  const openSmPicker = () => {
    if (!canManageCustomerDetail) return;
    setSmSearch("");
    setShowSMPicker(true);
    void loadSalesManagers();
  };



  const allProj = useMemo(
    () => clientProjects.filter((project) => inFinancialYears(project.startDate, project.endDate, years, fyFromWbs(project.wbsId))),
    [clientProjects, years],
  );

  const isClientActive = useMemo(() => {
    if (!client) return false;
    const sixMonthsAgo = new Date();
    sixMonthsAgo.setMonth(sixMonthsAgo.getMonth() - 6);

    const hasRecentProject = allProj.some((p) => {
      const dateStr = (p as { createdAtUtc?: string; startDate?: string }).createdAtUtc || p.startDate;
      if (!dateStr) return false;
      const d = new Date(dateStr.includes("T") ? dateStr : `${dateStr}T00:00:00`);
      return !isNaN(d.getTime()) && d >= sixMonthsAgo;
    });

    if (hasRecentProject) return true;
    if (allProj.length > 0) return false;

    const dateStr = client.customerSince || client.createdAtUtc;
    if (!dateStr) return false;
    const cd = new Date(dateStr.includes("T") ? dateStr : `${dateStr}T00:00:00`);
    return !isNaN(cd.getTime()) && cd >= sixMonthsAgo;
  }, [allProj, client]);

  if (!permissionsLoading && !canViewCustomerDetail) {
    return <Navigate to="/access-denied" replace />;
  }

  // Loading / not-found states (after all hooks).
  // Loading / not-found states (after all hooks).
  if (clientLoading) {
    return (
      <AppShell title="Customer" subtitle="Loading customer…">
        <div className="flex flex-col items-center gap-3 rounded-xl border border-border bg-card p-12 text-center">
          <div className="h-8 w-8 animate-spin rounded-full border-2 border-primary border-t-transparent" />
          <p className="text-sm text-muted-foreground">Loading customer details…</p>
        </div>
      </AppShell>
    );
  }
  if (!client) {
    return (
      <AppShell title="Customer not found" subtitle="We couldn't find this customer">
        <div className="flex flex-col items-center gap-3 rounded-xl border border-border bg-card p-12 text-center">
          <Building2 className="h-8 w-8 text-muted-foreground" />
          <p className="text-sm text-muted-foreground">
            This customer doesn't exist or is no longer available.
          </p>
          <Link
            to="/customers"
            className="inline-flex items-center gap-1 rounded-md bg-primary px-3 py-1.5 text-xs font-medium text-primary-foreground hover:bg-primary/90 transition-colors"
          >
            Back to Customers
          </Link>
        </div>
      </AppShell>
    );
  }

  // Categorise — mutually exclusive buckets; Total = sum of the five.
  const buckets = categorizeClientProjects(allProj);
  const newProjs = buckets.new;
  const ongoingProjs = buckets.ongoing;
  const completedProjs = buckets.completed;
  const onHoldProjs = buckets.onHold;
  const archivedProjs = buckets.archived;

  // Customer Since comes from clients.CustomerSince (set to today on create).
  const clientSinceDate = client.customerSince ? formatDateDMY(client.customerSince) : "—";

  const allDates = allProj
    .map((p) => p.startDate)
    .filter(Boolean)
    .sort();
  const firstProject = allProj.find((p) => p.startDate === allDates[0]);
  const firstProjectName = firstProject?.name ?? "—";
  const firstProjectId = firstProject ? fmtProjectId(firstProject.id) : "—";

  // Sub-venture list from client. SPOC contacts are per sub-venture — only
  // show them after a specific sub-venture is selected.
  const subVentures = client.subVentures ?? [];
  const activeSubVenture =
    svFilter !== "all" ? subVentures.find((sv) => sv.name === svFilter) : undefined;

  // KYC is stored per sub-venture. It's only meaningful once a sub-venture is
  // selected; the row then reflects that sub-venture's own document.
  const activeKycHasFile = Boolean(activeSubVenture?.id && activeSubVenture?.kycDocumentPath);
  const activeKycName =
    activeSubVenture?.kycDocumentName ||
    (activeSubVenture ? `${activeSubVenture.name.replace(/\s+/g, "_")}_KYC.pdf` : "");
  const activeKycPreviewUrl =
    activeKycHasFile && client.id && activeSubVenture?.id
      ? getSubVentureKycUrl(client.id, activeSubVenture.id)
      : undefined;
  const displaySpocs = activeSubVenture
    ? (activeSubVenture.contacts ?? []).map((c) => ({
        name: c.name,
        email: c.email?.trim() || "",
        phone: c.phone ?? "—",
        phoneCode: c.phoneCode,
        designation: c.designation ?? "—",
        type: c.contactType ?? "Primary",
      }))
    : (client.groupSpocName || client.contactName)
      ? [
          {
            name: client.groupSpocName || client.contactName || "",
            // Group SPOC has no email — Company step only stores name + phone.
            email: "",
            phone: client.groupSpocContact || client.contactPhone || "—",
            phoneCode: client.groupSpocPhoneCode,
            designation: "Group SPOC",
            type: "Group SPOC",
          },
        ]
      : [];

  // Notes are per sub-venture (captured at onboarding). Legacy client.notes is a fallback.
  const displayNotes = activeSubVenture
    ? (activeSubVenture.notes?.trim() || client.notes?.trim() || "")
    : "";
  const notesTitle = activeSubVenture
    ? `Notes — ${activeSubVenture.name}`
    : "Notes";
  const notesEmptyMessage = activeSubVenture
    ? "No notes captured for this sub-venture yet."
    : subVentures.length > 0
      ? "Select a sub-venture to view its onboarding notes."
      : "No sub-ventures on file. Notes are captured per sub-venture during onboarding.";

  // Filter pool: status tab + sub-venture
  const poolByTab: Record<FilterTab, typeof allProj> = {
    all: allProj,
    new: newProjs,
    ongoing: ongoingProjs,
    completed: completedProjs,
    archived: archivedProjs,
    on_hold: onHoldProjs,
  };
  const projectsBeforeHealth = poolByTab[filter].filter((p) => svFilter === "all" || p.subVenture === svFilter);
  const healthOptions = (
    [
      { value: "healthy", label: "Healthy", match: "green" },
      { value: "at_risk", label: "At Risk", match: "amber" },
      { value: "critical", label: "Critical", match: "red" },
    ] as const
  ).filter((option) => projectsBeforeHealth.some((project) => project.health === option.match));
  const activeHealthFilter = healthOptions.some((option) => option.value === healthFilter) ? healthFilter : "all";
  const pool = projectsBeforeHealth.filter((p) => {
    if (activeHealthFilter === "all") return true;
    if (activeHealthFilter === "healthy") return p.health === "green";
    if (activeHealthFilter === "at_risk") return p.health === "amber";
    return p.health === "red";
  });

  const refreshClientAndProjects = (editedSubVentureName?: string) => {
    Promise.all([
      fetchClient(client.id),
      fetchProjects({ clientId: client.id, perPage: 500 }),
      fetchClientManagerChangeRequests(client.id).catch(() => [] as ApiManagerChangeRequest[]),
    ])
      .then(([fresh, projectsPage, changeReqs]) => {
        if (fresh) setClient(mapApiClient(fresh));
        setClientProjects((projectsPage.items ?? []).map((item) => mapApiProjectToProject(item) as Project));
        setManagerChangeRequests(changeReqs);
        if (editedSubVentureName) {
          setSvFilter(editedSubVentureName);
          if (locationHash.startsWith("#sv=")) {
            navigate({
              to: "/customers/$clientId",
              params: { clientId },
              hash: `sv=${encodeURIComponent(editedSubVentureName)}`,
              replace: true,
            });
          }
        }
      })
      .catch(() => {
        toast.error("Saved, but the profile could not be refreshed.");
      });
  };

  return (
    <AppShell
      title={client.name}
      subtitle={`${formatCustomerId(client.id)} · ${client.industry} · 360° Client View`}
    >
      {/* Breadcrumb */}
      <nav className="mb-3 flex items-center justify-between gap-2 text-xs text-muted-foreground">
        <div className="flex items-center gap-1">
          <Link to="/customers" className="hover:text-foreground">
            Customers
          </Link>
          <ChevronRight className="h-3 w-3" />
          <span className="text-foreground font-medium">{client.name}</span>
        </div>
        {isAdminLogin && (
          <button
            type="button"
            onClick={() => setActivityLogsOpen(true)}
            className="inline-flex items-center gap-1.5 rounded-md border border-border bg-card px-3 py-1.5 text-xs font-medium text-foreground hover:bg-accent cursor-pointer"
          >
            <History className="h-3.5 w-3.5" />
            Activity Logs
          </button>
        )}
      </nav>

      {/* ── REDESIGNED CLIENT HEADER BANNER ── */}
      <div className="mb-4 overflow-hidden rounded-2xl border border-slate-300/90 dark:border-slate-700/80 bg-gradient-to-b from-slate-100/95 via-slate-100 to-blue-50/40 dark:from-slate-900 dark:via-slate-900/95 dark:to-slate-950 p-5 shadow-[0_4px_16px_-4px_rgba(15,23,42,0.12),0_2px_6px_rgba(15,23,42,0.06)] space-y-4">
        {/* Top Tier: Identity & Stakeholders */}
        <div className="flex flex-col lg:flex-row lg:items-center lg:justify-between gap-4 pb-4 border-b border-border/60">
          {/* Left: Customer Identity & Badges */}
          <div className="flex items-start gap-3.5 min-w-0">
            <div className="flex h-12 w-12 shrink-0 items-center justify-center overflow-hidden rounded-2xl bg-gradient-to-br from-primary to-info text-sm font-bold text-primary-foreground shadow-sm">
              {client.logo}
            </div>

            <div className="min-w-0 flex-1 space-y-1.5">
              <div className="flex flex-wrap items-center gap-2">
                <h1 className="text-lg font-bold tracking-tight text-foreground truncate">
                  {client.name}
                </h1>
                
                {/* Clearly Labeled Customer ID */}
                <span className="inline-flex items-center gap-1 font-mono text-[11px] font-semibold px-2 py-0.5 rounded-md bg-white dark:bg-slate-800 border border-border text-foreground shadow-2xs">
                  <Tag className="h-3 w-3 text-muted-foreground" />
                  {formatCustomerId(client.id)}
                </span>

                {/* Active / Inactive Status */}
                <span
                  className={cn(
                    "inline-flex items-center gap-1.5 rounded-full px-2.5 py-0.5 text-[10px] font-semibold",
                    isClientActive
                      ? "border border-emerald-500/30 bg-emerald-500/10 text-emerald-600 dark:text-emerald-400"
                      : "border border-amber-500/30 bg-amber-500/10 text-amber-600 dark:text-amber-400",
                  )}
                >
                  <span
                    className={cn(
                      "h-1.5 w-1.5 rounded-full",
                      isClientActive ? "bg-emerald-500 animate-pulse" : "bg-amber-500",
                    )}
                  />
                  {isClientActive ? "Active" : "Inactive"}
                </span>
              </div>

              {/* Secondary Identity Details */}
              <div className="flex flex-wrap items-center gap-3 text-xs text-muted-foreground">
                {client.industry && (
                  <div className="flex items-center gap-1 font-medium">
                    <Building2 className="h-3.5 w-3.5 text-muted-foreground/70" />
                    <span>{client.industry}</span>
                  </div>
                )}
                {client.contact && (
                  <div className="flex items-center gap-1">
                    <Mail className="h-3.5 w-3.5 text-muted-foreground/70" />
                    <span>{client.contact}</span>
                  </div>
                )}
                {client.city && (
                  <div className="flex items-center gap-1">
                    <MapPin className="h-3.5 w-3.5 text-muted-foreground/70" />
                    <span>
                      {client.city}
                      {client.country ? `, ${client.country}` : ""}
                    </span>
                  </div>
                )}
              </div>
            </div>
          </div>

          {/* Right: Key Stakeholders (Engagement Manager & Sales Manager) - Side-by-Side Card */}
          <div className="flex items-center gap-4 rounded-2xl border border-slate-200/90 bg-white dark:bg-card dark:border-border/80 px-4 py-2.5 shadow-2xs">
            {/* Engagement Manager */}
            <div className="flex items-center gap-3">
              <div className="flex h-10 w-10 shrink-0 items-center justify-center rounded-full bg-blue-50 text-blue-600 dark:bg-blue-950/60 dark:text-blue-400">
                <UserRound className="h-5 w-5" />
              </div>
              <div className="space-y-0.5 min-w-0">
                <div className="flex items-center gap-1.5 text-[11px] font-bold uppercase tracking-wider text-muted-foreground">
                  <span>ENGAGEMENT MANAGER</span>
                  {canManageCustomerDetail && (
                    <button
                      type="button"
                      onClick={openEmPicker}
                      className="text-[11px] font-bold text-primary hover:underline cursor-pointer transition-colors"
                      title="Change Engagement Manager"
                    >
                      Change
                    </button>
                  )}
                </div>
                <div
                  className={cn(
                    "text-sm font-bold truncate max-w-[150px]",
                    emName !== "—" ? "text-foreground" : "text-muted-foreground/60 italic font-normal text-xs",
                  )}
                  title={emName}
                >
                  {emName !== "—" ? emName : "Unassigned"}
                </div>
                {pendingEmRequest && (
                  <div
                    className="inline-flex max-w-[180px] items-center gap-1 rounded-full border border-amber-500/30 bg-amber-500/10 px-2 py-0.5 text-[10px] font-medium text-amber-700 dark:text-amber-300"
                    title={`${pendingEmRequest.requestCode} (${pendingEmRequest.status}): Pending HOD approval to change to ${pendingEmRequest.requestedManagerName}`}
                  >
                    <span className="truncate">Pending HOD → {pendingEmRequest.requestedManagerName}</span>
                  </div>
                )}
              </div>
            </div>

            {/* Vertical Divider */}
            <div className="h-8 w-px bg-slate-200 dark:bg-border/60 shrink-0" />

            {/* Sales Manager */}
            <div className="flex items-center gap-3">
              <div className="flex h-10 w-10 shrink-0 items-center justify-center rounded-full bg-emerald-50 text-emerald-600 dark:bg-emerald-950/60 dark:text-emerald-400">
                <Briefcase className="h-5 w-5" />
              </div>
              <div className="space-y-0.5 min-w-0">
                <div className="flex items-center gap-1.5 text-[11px] font-bold uppercase tracking-wider text-muted-foreground">
                  <span>SALES MANAGER</span>
                  {canManageCustomerDetail && (
                    <button
                      type="button"
                      onClick={openSmPicker}
                      className="text-[11px] font-bold text-emerald-600 dark:text-emerald-400 hover:underline cursor-pointer transition-colors"
                      title="Change Sales Manager"
                    >
                      Change
                    </button>
                  )}
                </div>
                <div
                  className={cn(
                    "text-sm font-bold truncate max-w-[150px]",
                    smName !== "—" ? "text-foreground" : "text-muted-foreground/60 italic font-normal text-xs",
                  )}
                  title={smName !== "—" ? smName : "Unassigned"}
                >
                  {smName !== "—" ? smName : "Unassigned"}
                </div>
                {pendingSmRequest && (
                  <div
                    className="inline-flex max-w-[180px] items-center gap-1 rounded-full border border-amber-500/30 bg-amber-500/10 px-2 py-0.5 text-[10px] font-medium text-amber-700 dark:text-amber-300"
                    title={`${pendingSmRequest.requestCode} (${pendingSmRequest.status}): Pending HOD approval to change to ${pendingSmRequest.requestedManagerName}`}
                  >
                    <span className="truncate">Pending HOD → {pendingSmRequest.requestedManagerName}</span>
                  </div>
                )}
              </div>
            </div>
          </div>
        </div>

        {/* Bottom Tier: Project Portfolio Metric Filter Strip */}
        <div className="flex flex-wrap items-center justify-between gap-2.5 pt-1">
          <span className="text-[11px] font-bold uppercase tracking-wider text-muted-foreground">
            Project Portfolio
          </span>

          <div className="flex flex-wrap items-center gap-1.5">
            {(
              [
                {
                  id: "all" as FilterTab,
                  label: "TOTAL",
                  value: buckets.total,
                },
                {
                  id: "new" as FilterTab,
                  label: "NEW",
                  value: newProjs.length,
                },
                {
                  id: "ongoing" as FilterTab,
                  label: "ONGOING",
                  value: ongoingProjs.length,
                },
                {
                  id: "completed" as FilterTab,
                  label: "COMPLETED",
                  value: completedProjs.length,
                },
                {
                  id: "on_hold" as FilterTab,
                  label: "ON HOLD",
                  value: onHoldProjs.length,
                },
                {
                  id: "archived" as FilterTab,
                  label: "ARCHIVED",
                  value: archivedProjs.length,
                },
              ] as { id: FilterTab; label: string; value: number }[]
            ).map(({ id, label, value }) => {
              const active = filter === id;
              return (
                <button
                  key={id}
                  onClick={() => {
                    setFilter(id);
                    navigate({
                      to: "/customers/$clientId",
                      params: { clientId },
                      search: { status: id === "all" ? undefined : id },
                      replace: true,
                    });
                  }}
                  className={cn(
                    "inline-flex items-center gap-1.5 rounded-lg border px-3 py-1.5 text-center transition-all cursor-pointer select-none",
                    active
                      ? "border-blue-500 bg-blue-50/90 text-blue-600 font-semibold ring-2 ring-blue-500/25 dark:border-blue-500 dark:bg-blue-950/50 dark:text-blue-400"
                      : "border-slate-200 bg-white text-slate-600 font-medium hover:border-slate-300 hover:bg-slate-50 dark:border-border dark:bg-card dark:text-muted-foreground dark:hover:text-foreground",
                  )}
                >
                  <span className="text-xs font-bold tabular-nums">{value}</span>
                  <span className="text-[10px] uppercase tracking-wider font-semibold">{label}</span>
                </button>
              );
            })}
          </div>
        </div>
      </div>

      <div className="grid gap-4 xl:grid-cols-4 xl:items-stretch xl:min-h-[calc(100vh-15rem)]">
        {/* ── MAIN PROJECTS SECTION ── */}
        <section className="xl:col-span-3 flex min-h-0 flex-col gap-3">
          {/* ── SPOC Contacts + Sub-venture filter — 60-40 side by side ── */}
          <div className="grid shrink-0 grid-cols-1 gap-3 md:grid-cols-5">
            {/* SPOC Contacts — follows the sub-venture filter */}
            <div className="min-w-0 md:col-span-3 rounded-xl border border-border bg-card shadow-sm">
              <div className="border-b border-border px-4 py-3">
                <h3 className="flex items-center gap-1.5 text-xs font-semibold uppercase tracking-wide text-muted-foreground">
                  <User className="h-3.5 w-3.5" />
                  {activeSubVenture
                    ? `SPOC Contacts — ${activeSubVenture.name}`
                    : "Group SPOC"}
                </h3>
              </div>
              <div className="p-3">
                {displaySpocs.length > 0 ? (
                  <div className="flex flex-wrap gap-1.5">
                    {displaySpocs.map((spoc, i) => (
                      <button
                        key={i}
                        onClick={() => setSelectedSpoc(selectedSpoc === i ? null : i)}
                        className={cn(
                          "inline-flex items-center gap-1.5 rounded-md border px-2.5 py-1 text-xs font-medium transition-all",
                          selectedSpoc === i
                            ? "border-primary bg-primary/10 text-primary"
                            : "border-border bg-muted/30 text-muted-foreground hover:bg-muted/60 hover:text-foreground",
                        )}
                      >
                        <User className="h-3 w-3" />
                        {activeSubVenture
                          ? `SPOC ${i + 1} — ${spoc.name}`
                          : `Group SPOC — ${spoc.name}`}
                      </button>
                    ))}
                  </div>
                ) : (
                  <p className="text-xs text-muted-foreground">
                    {activeSubVenture
                      ? "No SPOC contacts for this sub-venture yet."
                      : subVentures.length > 0
                        ? "Select a sub-venture to view that division’s SPOC contacts."
                        : "No Group SPOC or sub-venture contacts on file."}
                  </p>
                )}

                {/* SPOC detail card */}
                {selectedSpoc !== null && displaySpocs[selectedSpoc] && (
                  <div className="relative mt-3 rounded-lg border border-primary/20 bg-primary/5 p-3 text-xs">
                    <button
                      onClick={() => setSelectedSpoc(null)}
                      className="absolute right-2 top-2 text-muted-foreground hover:text-foreground"
                    >
                      <X className="h-3 w-3" />
                    </button>
                    <div className="mb-2 flex items-center gap-2">
                      <AvatarBubble name={displaySpocs[selectedSpoc].name} size={28} />
                      <div>
                        <div className="font-semibold text-foreground">
                          {displaySpocs[selectedSpoc].name}
                        </div>
                        {activeSubVenture ? (
                          <div className="text-[10px] text-muted-foreground">
                            {displaySpocs[selectedSpoc].designation} ·{" "}
                            {displaySpocs[selectedSpoc].type}
                          </div>
                        ) : (
                          <div className="text-[10px] text-muted-foreground">
                            Group SPOC
                          </div>
                        )}
                      </div>
                    </div>
                    <div className="grid grid-cols-2 gap-x-4 gap-y-1">
                      {displaySpocs[selectedSpoc].email ? (
                        <div className="flex items-center gap-1 text-muted-foreground">
                          <Mail className="h-3 w-3" />
                          <span className="truncate">{displaySpocs[selectedSpoc].email}</span>
                        </div>
                      ) : null}
                      <div className="flex items-center gap-1 text-muted-foreground">
                        <Phone className="h-3 w-3" />
                        <span>
                          {displaySpocs[selectedSpoc].phone && displaySpocs[selectedSpoc].phone !== "—"
                            ? displaySpocs[selectedSpoc].phone.startsWith("+")
                              ? displaySpocs[selectedSpoc].phone
                              : `${displaySpocs[selectedSpoc].phoneCode || "+91"} ${displaySpocs[selectedSpoc].phone}`
                            : "—"}
                        </span>
                      </div>
                    </div>
                  </div>
                )}
              </div>
            </div>

            {/* Sub-venture filter — SPOC list + notes depend on this selection */}
            <div className="min-w-0 md:col-span-2 rounded-xl border border-border bg-card shadow-sm">
              <div className="flex items-center justify-between gap-2 border-b border-border px-4 py-2.5">
                <h3 className="flex items-center gap-1.5 text-xs font-semibold uppercase tracking-wide text-muted-foreground whitespace-nowrap">
                  <Layers className="h-3.5 w-3.5 shrink-0" /> Filter by Sub-venture
                </h3>
                {canOnboardSubVenture && (
                  <button
                    type="button"
                    onClick={() => setOnboardSubVentureOpen(true)}
                    className="inline-flex shrink-0 items-center gap-1 rounded-md bg-primary px-2.5 py-1 text-[11px] font-medium text-primary-foreground hover:bg-primary/90 cursor-pointer shadow-2xs transition-colors"
                    title="Onboard a new sub-venture under this customer"
                  >
                    <Plus className="h-3 w-3" /> New Sub-Venture
                  </button>
                )}
              </div>
              <div className="space-y-2 p-3">
                {subVentures.length > 0 ? (
                  <SearchableSelect
                    placeholder="Select sub-venture…"
                    options={subVentures.map((sv) => ({ value: sv.name, label: sv.name }))}
                    value={svFilter === "all" ? "" : svFilter}
                    onChange={(val) => {
                      setSvFilter(val || "all");
                      setSelectedSpoc(null);
                    }}
                    className="w-full"
                  />
                ) : (
                  <p className="text-xs text-muted-foreground">No sub-ventures for this client.</p>
                )}
                {svFilter !== "all" && (
                  <div className="flex items-center justify-between">
                    <span className="max-w-[160px] truncate text-[11px] text-muted-foreground">
                      <span className="font-medium text-foreground">{pool.length}</span> project
                      {pool.length !== 1 ? "s" : ""}
                    </span>
                    <button
                      onClick={() => {
                        setSvFilter("all");
                        setSelectedSpoc(null);
                      }}
                      className="inline-flex items-center gap-1 rounded-md border border-input bg-card px-2 py-0.5 text-[10px] text-muted-foreground transition-colors hover:bg-accent hover:text-foreground"
                    >
                      <X className="h-2.5 w-2.5" /> Clear
                    </button>
                  </div>
                )}
              </div>
            </div>
          </div>

          <div className="flex min-h-0 flex-1 flex-col overflow-hidden rounded-xl border border-border bg-card shadow-sm">
            <header className="flex shrink-0 items-center justify-between gap-3 border-b border-border px-5 py-3">
              <div className="min-w-0">
                <h3 className="text-sm font-semibold">
                  {filter === "all"
                    ? "All Projects"
                    : filter === "on_hold"
                      ? "On Hold Projects"
                      : `${filter.charAt(0).toUpperCase() + filter.slice(1)} Projects`}
                </h3>
                <p className="mt-0.5 text-[11px] text-muted-foreground">
                  {pool.length} project{pool.length !== 1 ? "s" : ""}
                  {activeHealthFilter !== "all" &&
                    ` · ${
                      activeHealthFilter === "healthy"
                        ? "Healthy"
                        : activeHealthFilter === "at_risk"
                          ? "At Risk"
                          : "Critical"
                    }`}
                </p>
              </div>
              <div className="flex shrink-0 items-center gap-2 text-[11px] text-muted-foreground">
                <span className="hidden sm:inline">Health</span>
                <SearchableSelect
                  placeholder="All"
                  options={healthOptions}
                  value={activeHealthFilter === "all" ? "" : activeHealthFilter}
                  onChange={(val) => setHealthFilter(((val || "all") as HealthFilter))}
                  clearable={false}
                  className="min-w-[115px]"
                />
              </div>
            </header>

            {pool.length === 0 ? (
              <div className="flex flex-1 flex-col items-center justify-center gap-2 py-12 text-center">
                <Layers className="h-8 w-8 text-muted-foreground/40" />
                <p className="text-sm text-muted-foreground">No projects in this category</p>
              </div>
            ) : (
              <div className="min-h-0 flex-1 overflow-auto">
                <TooltipProvider delayDuration={120}>
                  <table className="w-full table-fixed text-sm">
                    <colgroup>
                      <col className="w-[40%]" />
                      <col className="w-[12%]" />
                      <col className="w-[12%]" />
                      <col className="w-[14%]" />
                      <col className="w-[14%]" />
                      <col className="w-[8%]" />
                    </colgroup>
                    <thead className="sticky top-0 z-[1]">
                      <tr className="border-b border-border text-left text-xs font-semibold text-muted-foreground">
                        <th className="px-4 py-3 font-semibold">Project</th>
                        <th className="px-2.5 py-3 font-semibold">Health</th>
                        <th className="px-2.5 py-3 font-semibold">Stage</th>
                        <th className="px-3 py-3 font-semibold">Sub-venture</th>
                        <th className="px-3 py-3 font-semibold">Progress</th>
                        <th className="px-2 py-3 text-center font-semibold">PM</th>
                      </tr>
                    </thead>
                    <tbody className="divide-y divide-border/70">
                      {pool.map((p) => {
                        const assignedPmNames = (p.projectManagers ?? [])
                          .map((manager) => manager.name?.trim())
                          .filter((name): name is string => Boolean(name));
                        const pmName =
                          assignedPmNames.join(", ") || p.projectManagerName?.trim() || "";
                        const primaryPmName = assignedPmNames[0] || pmName;
                        const category =
                          p.status === "archived"
                            ? "Archived"
                            : p.status === "completed"
                              ? "Completed"
                              : p.status === "on_hold"
                                ? "On Hold"
                                : p.status === "ongoing" && p.progress === 0
                                  ? "New"
                                  : "Ongoing";
                        const startLabel = p.startDate ? formatDateDMY(p.startDate) : null;
                        const endLabel = p.endDate ? formatDateDMY(p.endDate) : null;

                        return (
                          <tr
                            key={p.id}
                            className="group cursor-pointer transition-colors hover:bg-muted/30"
                            onClick={() =>
                              navigate({ to: "/projects/$projectId", params: { projectId: p.id } })
                            }
                          >
                            <td className="px-4 py-3.5 align-middle">
                              <div className="min-w-0">
                                <div className="break-words text-[13px] font-semibold leading-snug tracking-tight text-foreground">
                                  {p.name}
                                </div>
                                <div className="mt-0.5 flex flex-wrap items-center gap-x-2 gap-y-0.5 text-[11px] text-muted-foreground">
                                  <span className="font-mono tabular-nums">{fmtProjectId(p.id)}</span>
                                  {(startLabel || endLabel) && (
                                    <>
                                      <span className="text-border">·</span>
                                      <span className="tabular-nums">
                                        {startLabel ?? "—"} → {endLabel ?? "—"}
                                      </span>
                                    </>
                                  )}
                                </div>
                              </div>
                            </td>
                            <td className="overflow-hidden px-2.5 py-3.5 align-middle">
                              <HealthPill status={p.health} />
                            </td>
                            <td className="overflow-hidden px-2.5 py-3.5 align-middle">
                              <span
                                className={cn(
                                  "inline-flex items-center rounded-full border px-2 py-0.5 text-[10px] font-semibold",
                                  category === "New" &&
                                    "border-primary/30 bg-primary/10 text-primary",
                                  category === "Ongoing" && "border-info/30 bg-info/10 text-info",
                                  category === "Completed" &&
                                    "border-success/30 bg-success/10 text-success",
                                  category === "On Hold" &&
                                    "border-warning/30 bg-warning/10 text-warning",
                                  category === "Archived" &&
                                    "border-border bg-muted text-muted-foreground",
                                )}
                              >
                                {category}
                              </span>
                            </td>
                            <td className="overflow-hidden px-3 py-3.5 align-middle">
                              {p.subVenture ? (
                                <span
                                  className="block truncate text-[12px] text-foreground"
                                  title={p.subVenture}
                                >
                                  {p.subVenture}
                                </span>
                              ) : (
                                <span className="text-[12px] text-muted-foreground">—</span>
                              )}
                            </td>
                            <td className="overflow-hidden px-3 py-3.5 align-middle">
                              <div className="flex w-full items-center gap-2">
                                <ProgressBar value={p.progress} className="h-1.5 min-w-0 flex-1" />
                                <span className="w-8 shrink-0 text-right text-[11px] font-medium tabular-nums text-muted-foreground">
                                  {p.progress}%
                                </span>
                              </div>
                            </td>
                            <td className="px-2 py-3.5 text-center align-middle">
                              <Tooltip>
                                <TooltipTrigger asChild>
                                  <span
                                    className="inline-flex items-center justify-center"
                                    aria-label={pmName || "Unassigned"}
                                  >
                                    {pmName ? (
                                      <span className="relative inline-flex items-center">
                                        <AvatarBubble name={primaryPmName} size={26} />
                                        {assignedPmNames.length > 1 && (
                                          <span className="-ml-1.5 inline-flex h-4 min-w-4 items-center justify-center rounded-full border border-card bg-muted px-1 text-[9px] font-semibold text-foreground">
                                            +{assignedPmNames.length - 1}
                                          </span>
                                        )}
                                      </span>
                                    ) : (
                                      <span className="inline-flex h-[26px] w-[26px] items-center justify-center rounded-full border border-dashed border-border bg-muted/40 text-muted-foreground">
                                        <UserRound className="h-3.5 w-3.5" />
                                      </span>
                                    )}
                                  </span>
                                </TooltipTrigger>
                                <TooltipContent side="left" className="text-xs font-medium">
                                  {pmName || "Unassigned"}
                                </TooltipContent>
                              </Tooltip>
                            </td>
                          </tr>
                        );
                      })}
                    </tbody>
                  </table>
                </TooltipProvider>
              </div>
            )}
          </div>
        </section>

        {/* ── RIGHT SIDEBAR: Customer Info & Notes ── */}
        <aside className="xl:col-span-1 flex min-h-0 flex-col gap-3">
          {/* Customer Information */}
          <div className="shrink-0 rounded-xl border border-border bg-card shadow-sm">
            <div className="flex items-center justify-between gap-2 border-b border-border px-4 py-3">
              <h2 className="flex items-center gap-1.5 text-xs font-semibold uppercase tracking-wide text-muted-foreground">
                <Building2 className="h-3.5 w-3.5" /> Customer Information
              </h2>
              {canManageCustomerDetail && (
                <DropdownMenu>
                  <DropdownMenuTrigger asChild>
                    <button
                      type="button"
                      className="inline-flex items-center gap-1.5 rounded-md border border-input bg-card px-2.5 py-1 text-[11px] font-medium text-foreground hover:bg-accent cursor-pointer shadow-2xs transition-colors"
                    >
                      <Pencil className="h-3 w-3" /> Edit
                      <ChevronDown className="h-3 w-3 text-muted-foreground" />
                    </button>
                  </DropdownMenuTrigger>
                  <DropdownMenuContent align="end" className="w-56">
                    <DropdownMenuItem
                      onClick={() => setEditCustomerOpen(true)}
                      className="cursor-pointer gap-2 py-2 text-xs"
                    >
                      <Building2 className="h-3.5 w-3.5 text-primary" />
                      <span>Edit Customer Information</span>
                    </DropdownMenuItem>
                    <DropdownMenuItem
                      onClick={() => setEditSubVentureOpen(true)}
                      className="cursor-pointer gap-2 py-2 text-xs"
                    >
                      <Layers className="h-3.5 w-3.5 text-primary" />
                      <span>Edit Sub-venture Information</span>
                    </DropdownMenuItem>
                  </DropdownMenuContent>
                </DropdownMenu>
              )}
            </div>
            <dl className="divide-y divide-border">
              {[
                { label: "Customer ID", value: client.clientCode || formatCustomerId(client.id), mono: true },
                ...(activeSubVenture
                  ? [{ label: "Sub-Venture ID", value: activeSubVenture.subVentureCode || "—", mono: true }]
                  : []),
                { label: "Customer Name", value: client.name },
                { label: "Industry", value: client.industry },
                { label: "Billing Medium", value: client.billingMedium || "—" },
                { label: "Status", value: isClientActive ? "Active" : "Inactive" },
                { label: "Customer Since", value: clientSinceDate },
                { label: "Engagement Manager", value: emName !== "—" ? emName : "—" },
                { label: "Sales Manager", value: smName !== "—" ? smName : "—" },
                { label: "First Project", value: firstProjectName },
                { label: "First Project ID", value: firstProjectId, mono: true },
                { label: "City", value: client.city || "—" },
                { label: "Country", value: client.country || "—" },
                { label: "Business Type", value: client.businessType || "—" },
                { label: "Created By", value: client.createdByName || "—" },
              ].map(({ label, value, mono }) => (
                <div key={label} className="grid grid-cols-2 gap-2 px-4 py-2.5 text-xs">
                  <dt className="font-medium text-muted-foreground">{label}</dt>
                  <dd
                    className={cn(
                      "truncate text-right font-medium",
                      mono && "font-mono text-foreground",
                    )}
                  >
                    {value}
                  </dd>
                </div>
              ))}

              {/* KYC Document Row — scoped to the selected sub-venture */}
              <div className="grid grid-cols-2 items-center gap-2 px-4 py-2.5 text-xs">
                <dt className="font-medium text-muted-foreground flex items-center gap-1.5 min-w-0">
                  <FileText className="h-3.5 w-3.5 shrink-0 text-primary" /> KYC Document
                </dt>
                <dd className="flex min-w-0 items-center justify-end gap-1.5">
                  {activeKycHasFile ? (
                    <button
                      type="button"
                      onClick={() => setKycPreviewOpen(true)}
                      className="inline-flex shrink-0 items-center gap-1.5 rounded-md border border-primary/30 bg-primary/10 px-2.5 py-1 text-[11px] font-semibold text-primary hover:bg-primary/20 transition-colors cursor-pointer"
                      title="Preview KYC Document"
                    >
                      <Eye className="h-3 w-3" /> View
                    </button>
                  ) : (
                    <span className="text-right text-[11px] text-muted-foreground">
                      {!activeSubVenture
                        ? "Select a sub-venture"
                        : "No document uploaded"}
                    </span>
                  )}
                </dd>
              </div>
            </dl>
          </div>

          {/* Notes — per sub-venture; fills remaining right height to match Projects */}
          <div className="flex min-h-[220px] flex-1 flex-col overflow-hidden rounded-xl border border-border bg-card shadow-sm">
            <div className="shrink-0 border-b border-border px-4 py-3">
              <h2 className="flex items-center gap-1.5 text-xs font-semibold uppercase tracking-wide text-muted-foreground">
                <StickyNote className="h-3.5 w-3.5" /> {notesTitle}
              </h2>
            </div>
            <div className="min-h-0 flex-1 overflow-y-auto p-4">
              {displayNotes ? (
                <p className="whitespace-pre-wrap text-[13px] leading-relaxed text-foreground">
                  {displayNotes}
                </p>
              ) : (
                <p className="text-xs leading-relaxed text-muted-foreground">{notesEmptyMessage}</p>
              )}
            </div>
          </div>
        </aside>
      </div>

      {showEMPicker && canManageCustomerDetail && (
        <div className="fixed inset-0 z-[80] flex items-center justify-center overscroll-none p-4">
          <button
            type="button"
            aria-label="Close"
            className="absolute inset-0 bg-black/40"
            onClick={() => {
              if (!emSaving) {
                setShowEMPicker(false);
                setEmSearch("");
              }
            }}
          />
          <div
            role="dialog"
            aria-modal="true"
            aria-labelledby="change-em-title"
            className="relative z-[81] flex w-full max-w-md flex-col rounded-xl border border-border bg-card shadow-2xl"
            onClick={(e) => e.stopPropagation()}
          >
            <div className="flex items-center justify-between border-b border-border px-4 py-3">
              <div>
                <h2 id="change-em-title" className="text-sm font-semibold text-foreground">
                  Change Engagement Manager
                </h2>
                <p className="text-[11px] text-muted-foreground">
                  {emLoading
                    ? "Loading from directory…"
                    : `${filteredEmPool.length} of ${emPool.length} Engagement Manager${emPool.length === 1 ? "" : "s"}`}
                </p>
              </div>
              <button
                type="button"
                disabled={emSaving}
                onClick={() => {
                  setShowEMPicker(false);
                  setEmSearch("");
                }}
                className="rounded-md p-1.5 text-muted-foreground hover:bg-accent disabled:opacity-50"
              >
                <X className="h-4 w-4" />
              </button>
            </div>

            <div className="border-b border-border px-4 py-3">
              <div className="relative">
                <Search className="pointer-events-none absolute left-2.5 top-1/2 h-3.5 w-3.5 -translate-y-1/2 text-muted-foreground" />
                <input
                  value={emSearch}
                  onChange={(e) => setEmSearch(e.target.value)}
                  placeholder="Search by name, email, or code…"
                  autoFocus
                  autoComplete="off"
                  className="h-9 w-full rounded-md border border-input bg-background pl-8 pr-3 text-sm outline-none focus-visible:ring-2 focus-visible:ring-ring"
                />
              </div>
            </div>

            <ul data-manager-scroll className="max-h-[min(360px,50vh)] overflow-y-auto overscroll-contain px-2 py-2">
              {emLoading ? (
                <li className="px-3 py-8 text-center text-sm text-muted-foreground">Loading…</li>
              ) : filteredEmPool.length === 0 ? (
                <li className="px-3 py-8 text-center text-sm text-muted-foreground">
                  {emPool.length === 0
                    ? "No Engagement Managers found in the database."
                    : "No match for your search."}
                </li>
              ) : (
                filteredEmPool.map((p) => {
                  const selected = emName === p.fullName;
                  return (
                    <li key={p.id}>
                      <button
                        type="button"
                        disabled={emSaving}
                        onClick={() => handleSelectEm(p)}
                        className={cn(
                          "flex w-full items-center gap-3 rounded-md px-3 py-2.5 text-left text-sm transition-colors hover:bg-accent/50 disabled:opacity-50",
                          selected && "bg-primary/5",
                        )}
                      >
                        <AvatarBubble name={p.fullName} size={32} />
                        <div className="min-w-0 flex-1">
                          <div className="font-medium text-foreground truncate">{p.fullName}</div>
                          <div className="text-[11px] text-muted-foreground truncate">
                            {p.role === "EngagementManager" ? "EM (Engagement Manager)" : (p.role ?? p.designation ?? "Engagement Manager")}
                            {p.workEmail ? ` · ${p.workEmail}` : ""}
                          </div>
                        </div>
                        {selected ? <Check className="h-4 w-4 shrink-0 text-primary" /> : null}
                      </button>
                    </li>
                  );
                })
              )}
            </ul>
          </div>
        </div>
      )}

      {/* Change Sales Manager Modal */}
      {showSMPicker && canManageCustomerDetail && (
        <div className="fixed inset-0 z-50 flex items-center justify-center overscroll-none p-4">
          <button
            type="button"
            aria-label="Close"
            className="absolute inset-0 bg-black/40"
            onClick={() => {
              if (!smSaving) {
                setShowSMPicker(false);
                setSmSearch("");
              }
            }}
          />
          <div
            role="dialog"
            aria-modal="true"
            aria-labelledby="change-sm-title"
            className="relative z-[81] flex w-full max-w-md flex-col rounded-xl border border-border bg-card shadow-2xl"
            onClick={(e) => e.stopPropagation()}
          >
            <div className="flex items-center justify-between border-b border-border px-4 py-3">
              <div>
                <h2 id="change-sm-title" className="text-sm font-semibold text-foreground">
                  Change Sales Manager
                </h2>
                <p className="text-[11px] text-muted-foreground">
                  {smLoading
                    ? "Loading from directory…"
                    : `${filteredSmPool.length} of ${smPool.length} Sales Manager${smPool.length === 1 ? "" : "s"}`}
                </p>
              </div>
              <button
                type="button"
                disabled={smSaving}
                onClick={() => {
                  setShowSMPicker(false);
                  setSmSearch("");
                }}
                className="rounded-md p-1.5 text-muted-foreground hover:bg-accent disabled:opacity-50"
              >
                <X className="h-4 w-4" />
              </button>
            </div>

            <div className="border-b border-border px-4 py-3">
              <div className="relative">
                <Search className="pointer-events-none absolute left-2.5 top-1/2 h-3.5 w-3.5 -translate-y-1/2 text-muted-foreground" />
                <input
                  value={smSearch}
                  onChange={(e) => setSmSearch(e.target.value)}
                  placeholder="Search by name, email, or code…"
                  autoFocus
                  autoComplete="off"
                  className="h-9 w-full rounded-md border border-input bg-background pl-8 pr-3 text-sm outline-none focus-visible:ring-2 focus-visible:ring-ring"
                />
              </div>
            </div>

            <ul data-manager-scroll className="max-h-[min(360px,50vh)] overflow-y-auto overscroll-contain px-2 py-2">
              {smLoading ? (
                <li className="px-3 py-8 text-center text-sm text-muted-foreground">Loading…</li>
              ) : filteredSmPool.length === 0 ? (
                <li className="px-3 py-8 text-center text-sm text-muted-foreground">
                  {smPool.length === 0
                    ? "No Sales Managers found in the database."
                    : "No match for your search."}
                </li>
              ) : (
                filteredSmPool.map((p) => {
                  const selected = smName === p.fullName;
                  return (
                    <li key={p.id}>
                      <button
                        type="button"
                        disabled={smSaving}
                        onClick={() => handleSelectSm(p)}
                        className={cn(
                          "flex w-full items-center gap-3 rounded-md px-3 py-2.5 text-left text-sm transition-colors hover:bg-accent/50 disabled:opacity-50",
                          selected && "bg-emerald-500/10",
                        )}
                      >
                        <AvatarBubble name={p.fullName} size={32} />
                        <div className="min-w-0 flex-1">
                          <div className="font-medium text-foreground truncate">{p.fullName}</div>
                          <div className="text-[11px] text-muted-foreground truncate">
                            {p.role ?? p.designation ?? "Sales Manager"}
                            {p.workEmail ? ` · ${p.workEmail}` : ""}
                          </div>
                        </div>
                        {selected ? <Check className="h-4 w-4 shrink-0 text-emerald-600 dark:text-emerald-400" /> : null}
                      </button>
                    </li>
                  );
                })
              )}
            </ul>
          </div>
        </div>
      )}

      {client && editCustomerOpen && canManageCustomerDetail && (
        <EditCustomerInfoModal
          client={client}
          onClose={() => setEditCustomerOpen(false)}
          onSaved={() => {
            setEditCustomerOpen(false);
            refreshClientAndProjects();
          }}
        />
      )}

      {client && editSubVentureOpen && canManageCustomerDetail && (
        <EditSubVentureModal
          client={client}
          onClose={() => setEditSubVentureOpen(false)}
          onSaved={(editedSubVentureName) => {
            setEditSubVentureOpen(false);
            refreshClientAndProjects(editedSubVentureName);
          }}
        />
      )}

      {client && onboardSubVentureOpen && canOnboardSubVenture && (
        <NewClientModal
          apiClients={[client]}
          preselectedCustomer={client}
          onClose={() => setOnboardSubVentureOpen(false)}
          onCreated={(result) => {
            setOnboardSubVentureOpen(false);
            fetchClient(client.id)
              .then((fresh) => {
                if (!fresh) return;
                const mapped = mapApiClient(fresh);
                setClient(mapped);
                if (result?.subVentureName) {
                  setSvFilter(result.subVentureName);
                  setSelectedSpoc(null);
                }
              })
              .catch(() => {
                toast.error("Sub-venture saved, but the profile could not be refreshed.");
              });
          }}
        />
      )}

      {client && (
        <KycDocPreviewModal
          open={kycPreviewOpen}
          onClose={() => setKycPreviewOpen(false)}
          previewUrl={activeKycPreviewUrl}
          fileName={activeKycName || `${client.name.replace(/\s+/g, "_")}_KYC_Document.pdf`}
          clientName={activeSubVenture ? `${client.name} — ${activeSubVenture.name}` : client.name}
          uploadDate={clientSinceDate}
        />
      )}
      {/* Confirmation Window for Changing EM or SM */}
      {confirmManagerChange && (
        <div className="fixed inset-0 z-[90] flex items-center justify-center bg-black/50 backdrop-blur-xs p-4">
          <div
            role="dialog"
            aria-modal="true"
            className="w-full max-w-md rounded-xl border border-border bg-card shadow-2xl overflow-hidden animate-in fade-in zoom-in-95 duration-150"
            onClick={(e) => e.stopPropagation()}
          >
            <div className="flex items-center justify-between border-b border-border px-5 py-3.5 bg-muted/20">
              <h3 className="text-sm font-semibold text-foreground flex items-center gap-2">
                <UserCheck className="h-4 w-4 text-primary" />
                Confirm {confirmManagerChange.role} Change
              </h3>
              <button
                type="button"
                disabled={emSaving || smSaving}
                onClick={() => setConfirmManagerChange(null)}
                className="rounded-md p-1 text-muted-foreground hover:bg-accent disabled:opacity-50 cursor-pointer"
              >
                <X className="h-4 w-4" />
              </button>
            </div>

            <div className="p-5 space-y-4">
              <p className="text-xs text-foreground leading-relaxed">
                Are you sure you want to change the <strong>{confirmManagerChange.role}</strong> for{" "}
                <strong>{client.name}</strong>?
              </p>

              <div className="rounded-lg border border-border/80 bg-muted/30 p-3.5 space-y-2.5 text-xs">
                <div className="flex items-center justify-between">
                  <span className="text-muted-foreground">Current {confirmManagerChange.role}:</span>
                  <span className="font-medium text-foreground">
                    {confirmManagerChange.role === "Engagement Manager" ? emName : smName}
                  </span>
                </div>
                <div className="h-px bg-border/60" />
                <div className="flex items-center justify-between">
                  <span className="text-muted-foreground">New {confirmManagerChange.role}:</span>
                  <span className="font-semibold text-primary flex items-center gap-1.5">
                    <AvatarBubble name={confirmManagerChange.employee.fullName} size={20} />
                    {confirmManagerChange.employee.fullName}
                  </span>
                </div>
              </div>

              <div className="rounded-md bg-info/10 border border-info/20 p-2.5 text-[11px] text-muted-foreground flex items-start gap-2">
                <Info className="h-4 w-4 text-info shrink-0 mt-0.5" />
                <span>
                  After clicking <strong>OK</strong>, an approval request will be sent to all{" "}
                  <strong className="text-foreground">Head Of Department (HOD)</strong> users in Action Center. The{" "}
                  {confirmManagerChange.role} will update and notify{" "}
                  <strong className="text-foreground">{confirmManagerChange.employee.fullName}</strong> once approved by HOD.
                </span>
              </div>
            </div>

            <div className="flex items-center justify-end gap-2 border-t border-border px-5 py-3 bg-muted/10">
              <button
                type="button"
                disabled={emSaving || smSaving}
                onClick={() => setConfirmManagerChange(null)}
                className="rounded-md border border-input bg-card px-3.5 py-1.5 text-xs font-medium text-foreground hover:bg-accent disabled:opacity-50 cursor-pointer"
              >
                Cancel
              </button>
              <button
                type="button"
                disabled={emSaving || smSaving}
                onClick={() => void executeManagerChange()}
                className="inline-flex items-center gap-1.5 rounded-md bg-primary px-4 py-1.5 text-xs font-medium text-primary-foreground hover:bg-primary/90 disabled:opacity-50 cursor-pointer shadow-sm"
              >
                {(emSaving || smSaving) && <Loader2 className="h-3.5 w-3.5 animate-spin" />}
                OK
              </button>
            </div>
          </div>
        </div>
      )}
      {isAdminLogin && (
        <ModuleActivityLogsModal
          open={activityLogsOpen}
          onOpenChange={setActivityLogsOpen}
          module="customers"
          entityId={client.id}
          title={`${client.name} — Activity Logs`}
          subtitle="Audit trail for this customer profile and KYC updates."
        />
      )}
    </AppShell>
  );
}

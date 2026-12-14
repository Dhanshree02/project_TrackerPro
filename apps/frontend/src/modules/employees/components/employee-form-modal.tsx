import { useMemo, useState, useEffect, useRef } from "react";
import { createPortal } from "react-dom";
import { X } from "lucide-react";
import { toast } from "sonner";
import { cn } from "@/lib/utils";
import {
  ALLOWED_WORK_EMAIL_DOMAIN_OPTIONS,
  FIELD_MAX,
  isAllowedWorkEmailDomain,
  isoDateToday,
  toDigits,
  toLettersName,
  toEmailInput,
  toEmailLocalPart,
  isValidEmailLocalPart,
  joinTkId,
  splitTkId,
  toTenDigitPhone,
  type TkIdPrefix,
} from "@/lib/form-validation";
import { SearchableSelect } from "@/components/creatable-catalog-select";
import { TkIdField } from "@/components/tk-id-field";
import { WorkEmailField } from "@/components/work-email-field";
import { FORM_CONTROL_CLS, FORM_ERROR_CLS, FORM_LABEL_CLS } from "@/components/form-row";
import { formatOnFloorRoleDisplay } from "@/lib/on-floor-role";
import { formatSubDepartmentDisplay, normalizeSubDepartmentKey } from "@/lib/sub-department";
import {
  createEmployee,
  fetchAllEmployees,
  updateEmployee,
  fetchBusinessUnitOptions,
  fetchDepartmentOptions,
  fetchDesignationOptions,
  fetchEmailDomainOptions,
  fetchJobRoleOptions,
  fetchEmployeeStatusOptions,
  fetchReportingManagerEligibility,
  fetchWorkLocationOptions,
  fetchCertificationOptions,
  fetchGraduationDegreeOptions,
  fetchPostGraduationDegreeOptions,
  toUiEmployee,
  type ApiMetaOption,
} from "@/modules/employees/api/employees";
import { fetchRoles, type ApiRole } from "@/lib/api/users";
import { fetchAddressCities, fetchScreenOptions, screenOptionNames } from "@/lib/api/catalogs";
import {
  EMPTY_ONBOARD,
  buildEmployeeUniquenessIndex,
  filterDesignationOptionsForDepartment,
  mergeEmployeeUniquenessIndices,
  validateOnboardField,
  validateOnboardForm,
  type EmployeeUniquenessIndex,
  type ValidationOptions,
  blankToNull,
  csvToList,
  directoryStatusFromEmployeeStatusName,
  EMERGENCY_RELATION_OPTIONS,
  BILLABLE_STATUS_OPTIONS,
  PROJECT_TYPE_OPTIONS,
  PMO_DEPARTMENT_OPTIONS,
  formatExpDisplay,
  employeeToOnboardValues,
  type OnboardErrors,
  type OnboardField,
  type OnboardValues,
} from "@/lib/onboard-validation";
import {
  WORKER_TYPES,
  BOND_DELIVERED_OPTIONS,
  computeBondStatus,
  computeBondExpiryDate,
  formatBondExpiryDisplay,
} from "@/lib/employment-bond";
import type { Employee } from "@/lib/employee-data";
import { addressCityToOption, setLiveAddressCities, type RailwayStationOption } from "@/lib/address-cities";
import { useRoleContext } from "@/lib/role-context";

// ── Local Form Components ─────────────────────────

/**
 * RBAC role for a designation. The designation carries its mapped role name, so the
 * roles list (which needs role-management rights) is only used to confirm the id match.
 */
function resolveDesignationRbacRoleName(
  designation: ApiMetaOption | undefined,
  rbacRoles: ApiRole[],
): string | null {
  if (!designation) return null;
  if (designation.defaultRoleId && rbacRoles.length > 0) {
    const matched = rbacRoles.find((r) => r.id === designation.defaultRoleId);
    if (matched) return matched.name;
  }
  return designation.defaultRoleName?.trim() || null;
}

function FormField({
  id,
  label,
  type = "text",
  placeholder = "",
  value,
  onChange,
  onBlur,
  error,
  required,
  readOnly,
  disabled,
  prefix,
  suffix,
  className,
  name,
  inputMode,
  maxLength = FIELD_MAX.text,
  min,
  max,
  hideErrorText,
}: {
  id?: string;
  label: string;
  type?: string;
  placeholder?: string;
  value?: string;
  onChange?: (value: string) => void;
  onBlur?: () => void;
  error?: string | boolean;
  required?: boolean;
  readOnly?: boolean;
  disabled?: boolean;
  prefix?: string;
  suffix?: string;
  className?: string;
  name?: string;
  inputMode?: React.HTMLAttributes<HTMLInputElement>["inputMode"];
  maxLength?: number;
  min?: string;
  max?: string;
  hideErrorText?: boolean;
}) {
  return (
    <label className={cn("block", className)}>
      {label ? (
        <span className={FORM_LABEL_CLS}>
          {label}
          {required ? <span className="text-destructive"> *</span> : null}
        </span>
      ) : null}
      <div className={cn("relative", prefix && "flex rounded-md")}>
        {prefix ? (
          <span
            className={cn(
              "inline-flex items-center rounded-l-md border border-r-0 bg-muted px-2.5 text-xs font-semibold text-muted-foreground select-none",
              error ? "border-destructive" : "border-input",
            )}
          >
            {prefix}
          </span>
        ) : null}
        <input
          autoComplete="new-password"
          data-lpignore="true"
          data-1p-ignore="true"
          data-bwignore="true"
          data-form-type="other"
          id={id || (name ? `form-${name}` : undefined)}
          type={type}
          placeholder={placeholder}
          maxLength={maxLength}
          min={min}
          max={max}
          inputMode={inputMode}
          readOnly={readOnly}
          disabled={disabled}
          value={value ?? ""}
          onChange={(e) => onChange?.(e.target.value)}
          onBlur={onBlur}
          className={cn(
            FORM_CONTROL_CLS,
            prefix && "rounded-l-none",
            suffix && "pr-16",
            error && "border-destructive focus-visible:ring-destructive",
            readOnly && "cursor-not-allowed bg-muted text-muted-foreground",
            disabled && "cursor-not-allowed bg-muted text-muted-foreground opacity-70",
          )}
          aria-label={label}
          aria-invalid={Boolean(error)}
          aria-required={required}
          aria-disabled={disabled}
        />
        {suffix ? (
          <span className="pointer-events-none absolute right-3 top-1/2 -translate-y-1/2 text-xs text-muted-foreground">
            {suffix}
          </span>
        ) : null}
      </div>
      {error && typeof error === "string" && !hideErrorText ? (
        <p className={FORM_ERROR_CLS}>{error}</p>
      ) : null}
    </label>
  );
}

function FormSelect({
  id,
  label,
  options,
  value,
  onChange,
  error,
  required,
  disabled,
  disabledHint,
  placeholder = "Select…",
  showSearch,
  className,
}: {
  id?: string;
  label: string;
  options: Array<string | { value: string; label: string; subLabel?: string }>;
  value?: string;
  onChange?: (value: string) => void;
  error?: string;
  required?: boolean;
  disabled?: boolean;
  disabledHint?: string;
  placeholder?: string;
  showSearch?: boolean;
  className?: string;
}) {
  return (
    <SearchableSelect
      id={id}
      label={label}
      options={options}
      value={value}
      onChange={onChange}
      error={error}
      required={required}
      disabled={disabled}
      disabledHint={disabledHint}
      placeholder={placeholder}
      showSearch={showSearch}
      className={className}
    />
  );
}

function FormSection({ title, children }: { title: string; children: React.ReactNode }) {
  return (
    <section className="rounded-lg border border-border bg-card p-5">
      <h3 className="mb-4 text-sm font-semibold text-foreground">{title}</h3>
      <div className="grid grid-cols-1 gap-4 md:grid-cols-2 lg:grid-cols-3">{children}</div>
    </section>
  );
}

const CURRENT_YEAR = new Date().getFullYear();
const PASSING_YEAR_OPTIONS = Array.from({ length: 55 }, (_, i) => String(CURRENT_YEAR - i));

function CertificationMultiSelect({
  label,
  certOptions,
  value,
  onChange,
}: {
  label: string;
  certOptions: ApiMetaOption[];
  value: string;
  onChange: (newValue: string) => void;
}) {
  const selectedList = useMemo(() => csvToList(value), [value]);

  const options = useMemo(
    () => certOptions.map((opt) => ({ value: opt.name, label: opt.name })),
    [certOptions],
  );

  return (
    <SearchableSelect
      label={label}
      multiple
      options={options}
      values={selectedList}
      placeholder="Search certification (e.g. CEH, OSCP, CISSP, ISO 27001)…"
      onMultiChange={(nextList) => onChange(nextList.join(", "))}
    />
  );
}

// ── Props ──────────────────────────────────────────

export interface EmployeeFormModalProps {
  open: boolean;
  onClose: () => void;
  mode: "create" | "edit";
  initialEmployee?: Employee | null;
  existingCodes?: string[];
  /** Optional already-loaded roster (e.g. Directory table) for instant duplicate email/phone checks. */
  existingEmployees?: Array<{ id: string; email?: string; phone?: string }>;
  managers?: { id: string; name: string }[];
  onSuccess: (saved?: Employee) => void | Promise<void>;
}

// ── Component ──────────────────────────────────────

export function EmployeeFormModal({
  open,
  onClose,
  mode,
  initialEmployee,
  existingCodes = [],
  existingEmployees,
  managers,
  onSuccess,
}: EmployeeFormModalProps) {
  const [form, setForm] = useState<OnboardValues>(EMPTY_ONBOARD);
  const [errors, setErrors] = useState<OnboardErrors>({});
  const [isSubmitting, setIsSubmitting] = useState(false);
  const [createLogin, setCreateLogin] = useState(true);
  const [uniquenessIndex, setUniquenessIndex] = useState<EmployeeUniquenessIndex | null>(null);

  // Metadata catalogs
  const [deptOptions, setDeptOptions] = useState<ApiMetaOption[]>([]);
  const [desigOptions, setDesigOptions] = useState<ApiMetaOption[]>([]);
  const [roleOptions, setRoleOptions] = useState<ApiMetaOption[]>([]);
  const [employeeStatusOptions, setEmployeeStatusOptions] = useState<ApiMetaOption[]>([]);
  const [emailDomainOptions, setEmailDomainOptions] = useState<ApiMetaOption[]>([]);
  const [managerOptions, setManagerOptions] = useState<ApiMetaOption[]>([]);
  const [buOptions, setBuOptions] = useState<ApiMetaOption[]>([]);
  const [managerEligibility, setManagerEligibility] = useState<{
    loading: boolean;
    requiresReportingManager: boolean;
    targetRoleDisplay: string;
    allowedManagerRoles: string[];
    emptyReason: string | null;
  }>({
    loading: false,
    requiresReportingManager: true,
    targetRoleDisplay: "",
    allowedManagerRoles: [],
    emptyReason: null,
  });
  const [workLocOptions, setWorkLocOptions] = useState<ApiMetaOption[]>([]);
  const [gradDegreeOptions, setGradDegreeOptions] = useState<ApiMetaOption[]>([]);
  const [postGradDegreeOptions, setPostGradDegreeOptions] = useState<ApiMetaOption[]>([]);
  const [certOptions, setCertOptions] = useState<ApiMetaOption[]>([]);
  const [rbacRoleOptions, setRbacRoleOptions] = useState<ApiRole[]>([]);
  const [addressCityOptions, setAddressCityOptions] = useState<RailwayStationOption[]>([]);
  const [workerTypeOptions, setWorkerTypeOptions] = useState<string[]>([...WORKER_TYPES]);
  const [bondDeliveredOptions, setBondDeliveredOptions] = useState<string[]>([...BOND_DELIVERED_OPTIONS]);
  const [experienceOptions, setExperienceOptions] = useState<string[]>(["Fresher", "Experienced"]);
  const [billableOptions, setBillableOptions] = useState<string[]>([...BILLABLE_STATUS_OPTIONS]);
  const [employeeProjectTypeOptions, setEmployeeProjectTypeOptions] = useState<string[]>([...PROJECT_TYPE_OPTIONS]);

  // Split parts
  const [workEmailPrefix, setWorkEmailPrefix] = useState("");
  const [workEmailDomain, setWorkEmailDomain] = useState("");
  const [tkPrefix, setTkPrefix] = useState<TkIdPrefix>("TK");

  const formRef = useRef<OnboardValues>(EMPTY_ONBOARD);
  useEffect(() => {
    formRef.current = form;
  }, [form]);

  const propUniquenessIndex = useMemo(() => {
    if (!existingEmployees?.length) return null;
    return buildEmployeeUniquenessIndex(existingEmployees);
  }, [existingEmployees]);

  const effectiveUniqueness = useMemo(
    () => mergeEmployeeUniquenessIndices(propUniquenessIndex, uniquenessIndex),
    [propUniquenessIndex, uniquenessIndex],
  );

  const selectedDepartmentName = useMemo(
    () => deptOptions.find((d) => d.id === form.departmentId)?.name.trim().toLowerCase() ?? "",
    [deptOptions, form.departmentId],
  );
  const isCoreDepartmentSelected = selectedDepartmentName === "core";

  const validationOptions = useMemo((): ValidationOptions => {
    return {
      isEdit: mode === "edit",
      uniqueness: effectiveUniqueness,
      excludeEmployeeCode:
        mode === "edit" && initialEmployee ? initialEmployee.id : undefined,
      requiresReportingManager: !isCoreDepartmentSelected && managerEligibility.requiresReportingManager,
      eligibleManagerIds:
        !isCoreDepartmentSelected &&
        form.departmentId &&
        form.designationId &&
        !managerEligibility.loading
          ? managerOptions.map((m) => m.id)
          : undefined,
    };
  }, [
    mode,
    initialEmployee,
    effectiveUniqueness,
    isCoreDepartmentSelected,
    managerEligibility.requiresReportingManager,
    managerEligibility.loading,
    managerOptions,
    form.departmentId,
    form.designationId,
  ]);

  const validationOptionsRef = useRef(validationOptions);
  validationOptionsRef.current = validationOptions;
  const workEmailPrefixRef = useRef(workEmailPrefix);
  workEmailPrefixRef.current = workEmailPrefix;

  useEffect(() => {
    if (!open) {
      setUniquenessIndex(null);
      return;
    }
    let cancelled = false;
    void fetchAllEmployees()
      .then((rows) => {
        if (!cancelled) setUniquenessIndex(buildEmployeeUniquenessIndex(rows));
      })
      .catch(() => {
        if (!cancelled) setUniquenessIndex(null);
      });
    return () => {
      cancelled = true;
    };
  }, [open]);

  const excludeCodesRef = useRef(existingCodes);
  excludeCodesRef.current =
    mode === "edit" && initialEmployee
      ? existingCodes.filter((c) => c !== initialEmployee.id)
      : existingCodes;

  // If employee list finished loading after the user already typed email/phone, re-check non-empty values only.
  useEffect(() => {
    if (!open || !effectiveUniqueness) return;
    const cur = formRef.current;
    const hasEmail = Boolean((cur.workEmail || "").trim());
    const hasPhone = Boolean((cur.phone || "").trim());
    if (!hasEmail && !hasPhone) return;

    const excludeCodes = excludeCodesRef.current;
    const opts: ValidationOptions = {
      isEdit: mode === "edit",
      uniqueness: effectiveUniqueness,
      excludeEmployeeCode:
        mode === "edit" && initialEmployee ? initialEmployee.id : undefined,
    };
    setErrors((prev) => {
      const next = { ...prev };
      if (hasEmail) {
        const msg = validateOnboardField("workEmail", cur, excludeCodes, opts);
        if (msg) next.workEmail = msg;
        else delete next.workEmail;
      }
      if (hasPhone) {
        const msg = validateOnboardField("phone", cur, excludeCodes, opts);
        if (msg) next.phone = msg;
        else delete next.phone;
      }
      return next;
    });
  }, [effectiveUniqueness, open, mode, initialEmployee]);

  // Lock background scroll when open
  useEffect(() => {
    if (open) document.body.style.overflow = "hidden";
    else document.body.style.overflow = "";
    return () => {
      document.body.style.overflow = "";
    };
  }, [open]);

  // Project allocation options (from DB projects via RoleContext)
  const { assignedProjects: dbProjects, assignedClients: dbClients } = useRoleContext();
  const projectAllocatedOptions = useMemo(() => {
    try {
      const list = dbProjects.map((p) => ({
        value: p.name,
        label: p.projectSeqId ? `${p.name} (${p.projectSeqId})` : p.name,
      }));
      return [{ value: "Internal / Bench", label: "Internal / Bench" }, ...list];
    } catch {
      return [{ value: "Internal / Bench", label: "Internal / Bench" }];
    }
  }, [dbProjects]);

  const getEngagementManagerForProject = (projectName: string): string => {
    if (!projectName || projectName === "Internal / Bench") return "";
    try {
      const proj = dbProjects.find(
        (p) =>
          p.name.toLowerCase() === projectName.toLowerCase() ||
          (p.projectSeqId && `${p.name} (${p.projectSeqId})`.toLowerCase() === projectName.toLowerCase()),
      );
      if (proj) {
        if (proj.engagementManager) return proj.engagementManager;
        if (proj.clientId) {
          const client = dbClients.find((c) => c.id === proj.clientId);
          if (client?.engagementManager) return client.engagementManager;
          if (client?.name) return `${client.name} — Engagement Manager`;
        }
      }
    } catch {}
    return "Assigned Engagement Manager";
  };

  // Load catalogs and initialize form on open
  useEffect(() => {
    if (!open) {
      setForm(EMPTY_ONBOARD);
      setErrors({});
      setIsSubmitting(false);
      setCreateLogin(true);
      return;
    }

    setErrors({});
    setCreateLogin(mode === "edit" ? initialEmployee?.hasLogin !== false : true);

    // Initialize values based on mode
    if (mode === "edit" && initialEmployee) {
      const initVals = employeeToOnboardValues(initialEmployee);
      setForm(initVals);
      formRef.current = initVals;

      // Split email
      const email = initialEmployee.email || "";
      const atIdx = email.indexOf("@");
      if (atIdx > 0) {
        setWorkEmailPrefix(email.slice(0, atIdx));
        setWorkEmailDomain(email.slice(atIdx + 1));
      } else {
        setWorkEmailPrefix(email);
        setWorkEmailDomain("talakunchi.com");
      }

      // Split TK ID
      const { prefix } = splitTkId(initialEmployee.id);
      setTkPrefix(prefix);
    } else {
      setForm(EMPTY_ONBOARD);
      formRef.current = EMPTY_ONBOARD;
      setWorkEmailPrefix("");
      setWorkEmailDomain("talakunchi.com");
      setTkPrefix("TK");
    }

    // Load catalogs
    void fetchDepartmentOptions()
      .then(setDeptOptions)
      .catch(() => toast.error("Could not load departments"));

    // In edit mode, load ALL statuses; in create mode, load only onboarding statuses
    const onlyOnboarding = mode === "create";
    void fetchEmployeeStatusOptions({ onboardingOnly: onlyOnboarding })
      .then((rows) => {
        const list = rows ?? [];
        setEmployeeStatusOptions(list);
        if (mode === "create" && list.length > 0) {
          setForm((prev) => ({
            ...prev,
            employeeStatusId: prev.employeeStatusId || list[0].id,
          }));
        } else if (mode === "edit" && initialEmployee) {
          // Resolve employeeStatusId from initial employee if needed
          const matched = list.find(
            (s) =>
              s.name.toLowerCase() === (initialEmployee.confirmationStatus || initialEmployee.status || "").toLowerCase(),
          );
          if (matched) {
            setForm((prev) => ({ ...prev, employeeStatusId: prev.employeeStatusId || matched.id }));
          }
        }
      })
      .catch(() => toast.error("Could not load employee statuses"));

    void fetchBusinessUnitOptions()
      .then((bus) => {
        const list = bus ?? [];
        setBuOptions(list);
        if (mode === "create" && list.length > 0) {
          setForm((prev) => ({
            ...prev,
            businessUnit: prev.businessUnit || list[0].name,
          }));
        }
      })
      .catch(() => toast.error("Could not load business units"));

    void fetchWorkLocationOptions()
      .then((locs) => setWorkLocOptions(locs ?? []))
      .catch(() => toast.error("Could not load work locations"));

    void fetchGraduationDegreeOptions()
      .then((degs) => setGradDegreeOptions(degs ?? []))
      .catch(() => toast.error("Could not load graduation degrees"));

    void fetchPostGraduationDegreeOptions()
      .then((degs) => setPostGradDegreeOptions(degs ?? []))
      .catch(() => toast.error("Could not load post graduation degrees"));

    void fetchCertificationOptions()
      .then((certs) => setCertOptions(certs ?? []))
      .catch(() => toast.error("Could not load certifications"));

    void fetchRoles()
      .then((roles) => setRbacRoleOptions(roles ?? []))
      .catch(() => {});

    void fetchScreenOptions()
      .then((rows) => {
        const worker = screenOptionNames(rows, "WorkerType");
        const bond = screenOptionNames(rows, "BondDelivered");
        const experience = screenOptionNames(rows, "ExperienceType");
        const billable = screenOptionNames(rows, "BillableStatus");
        const projectTypes = screenOptionNames(rows, "EmployeeProjectType");
        if (worker.length) setWorkerTypeOptions(worker);
        if (bond.length) setBondDeliveredOptions(bond);
        if (experience.length) setExperienceOptions(experience);
        if (billable.length) setBillableOptions(billable);
        if (projectTypes.length) setEmployeeProjectTypeOptions(projectTypes);
      })
      .catch(() => toast.error("Could not load employee choice lists"));

    void fetchAddressCities()
      .then((rows) => {
        const options = rows.map(addressCityToOption);
        setAddressCityOptions(options);
        setLiveAddressCities(options);
        if (mode === "edit" && initialEmployee?.address) {
          const saved = initialEmployee.address.trim();
          if (options.some((option) => option.value === saved)) {
            setForm((prev) => (prev.address === saved ? prev : { ...prev, address: saved }));
          }
        }
      })
      .catch(() => {
        setAddressCityOptions([]);
        setLiveAddressCities([]);
        toast.error("Could not load address cities from database");
      });

    void fetchEmailDomainOptions()
      .then((domains) => {
        const filtered = (domains ?? []).filter((d) =>
          isAllowedWorkEmailDomain(d.code.replace(/^@/, "")),
        );
        setEmailDomainOptions(filtered);
        if (mode === "create" && filtered.length > 0) {
          const firstDomain = filtered[0].code.replace(/^@/, "");
          setWorkEmailDomain(firstDomain);
          const prefix = workEmailPrefixRef.current;
          if (prefix) {
            const fullEmail = `${prefix}@${firstDomain}`;
            const updatedForm = { ...formRef.current, workEmail: fullEmail };
            formRef.current = updatedForm;
            setForm(updatedForm);
            const msg = validateOnboardField(
              "workEmail",
              updatedForm,
              excludeCodesRef.current,
              validationOptionsRef.current,
            );
            setErrors((prev) => {
              const next = { ...prev };
              if (msg) next.workEmail = msg;
              else delete next.workEmail;
              return next;
            });
          }
        }
      })
      .catch(() => {
        setEmailDomainOptions([]);
        if (mode === "create") setWorkEmailDomain("");
        toast.error("Could not load work email domains from database");
      });
  }, [open, mode, initialEmployee, managers]);

  // Dynamic designations when department changes
  useEffect(() => {
    if (!open || !form.departmentId) {
      setDesigOptions([]);
      return;
    }
    void fetchDesignationOptions(form.departmentId)
      .then((options) => {
        setDesigOptions(options);
        setForm((prev) => {
          if (!prev.designationId) return prev;
          const stillValid = options.some((d) => d.id === prev.designationId);
          if (stillValid) return prev;
          return { ...prev, designationId: "", subDepartment: "", jobRoleId: "", role: "" };
        });
      })
      .catch(() => setDesigOptions([]));
  }, [open, form.departmentId]);

  // Dynamic reporting managers filtered by Department → Designation → Sub-Department → Reporting Hierarchy
  useEffect(() => {
    if (!open || !form.departmentId || !form.designationId) {
      setManagerOptions([]);
      setManagerEligibility({
        loading: false,
        requiresReportingManager: true,
        targetRoleDisplay: "",
        allowedManagerRoles: [],
        emptyReason: null,
      });
      return;
    }

    let cancelled = false;
    setManagerEligibility((prev) => ({ ...prev, loading: true }));

    const excludeManagerSelfCode =
      mode === "edit" && initialEmployee ? initialEmployee.id : undefined;

    void fetchReportingManagerEligibility({
      departmentId: form.departmentId,
      designationId: form.designationId,
      subDepartment: form.subDepartment || undefined,
      excludeEmployeeCode: excludeManagerSelfCode,
    })
      .then((res) => {
        if (cancelled) return;
        const list = res.managers ?? [];
        setManagerOptions(list);
        setManagerEligibility({
          loading: false,
          requiresReportingManager: res.requiresReportingManager,
          targetRoleDisplay: res.targetRoleDisplay ?? "",
          allowedManagerRoles: res.allowedManagerRoles ?? [],
          emptyReason: res.emptyReason ?? null,
        });

        setForm((prev) => {
          const curId = prev.reportingManagerId?.trim();
          if (!curId) return prev;
          if (!res.requiresReportingManager) {
            const cleared = { ...prev, reportingManagerId: "" };
            formRef.current = cleared;
            return cleared;
          }
          const rmName =
            mode === "edit" && initialEmployee
              ? initialEmployee.reportingManager?.trim().toLowerCase()
              : undefined;
          const matched = list.find(
            (m) =>
              m.id === curId ||
              (m.parentId && m.parentId === curId) ||
              (rmName &&
                (m.name.toLowerCase() === rmName ||
                  m.name.toLowerCase().startsWith(`${rmName} (`))),
          );
          if (matched) {
            if (matched.id === curId) return prev;
            const next = { ...prev, reportingManagerId: matched.id };
            formRef.current = next;
            return next;
          }
          const cleared = { ...prev, reportingManagerId: "" };
          formRef.current = cleared;
          return cleared;
        });

        if (!res.requiresReportingManager) {
          setErrors((prev) => {
            if (!prev.reportingManagerId) return prev;
            const next = { ...prev };
            delete next.reportingManagerId;
            return next;
          });
        }
      })
      .catch(() => {
        if (cancelled) return;
        setManagerOptions([]);
        setManagerEligibility({
          loading: false,
          requiresReportingManager: true,
          targetRoleDisplay: "",
          allowedManagerRoles: [],
          emptyReason: "Could not load eligible reporting managers.",
        });
      });

    return () => {
      cancelled = true;
    };
  }, [open, form.departmentId, form.designationId, form.subDepartment, mode, initialEmployee]);

  // Dynamic roles and subdepartment when designation changes
  useEffect(() => {
    if (!open || !form.designationId) {
      setRoleOptions([]);
      return;
    }

    // RBAC Role is mapped from the designation (mst_designations.DefaultRoleId).
    const matchedDesig = desigOptions.find((d) => d.id === form.designationId);
    const mappedRoleName = resolveDesignationRbacRoleName(matchedDesig, rbacRoleOptions);
    if (mappedRoleName || matchedDesig?.jobRoleId) {
      setForm((prev) => {
        const nextRole =
          prev.role && mode === "edit" && prev.designationId === initialEmployee?.designationId
            ? prev.role
            : mappedRoleName || prev.role;
        const nextJobRoleId = prev.jobRoleId || matchedDesig?.jobRoleId || "";
        if (prev.role === nextRole && prev.jobRoleId === nextJobRoleId) return prev;
        return { ...prev, role: nextRole, jobRoleId: nextJobRoleId };
      });
    }

    // Auto-map Sub-Department
    if (matchedDesig?.subDepartment) {
      const subs = matchedDesig.subDepartment
        .split(",")
        .map((s) => formatSubDepartmentDisplay(s.trim()) || s.trim())
        .filter(Boolean);
      if (subs.length > 0) {
        setForm((prev) => {
          if (
            prev.subDepartment &&
            subs.some((s) => normalizeSubDepartmentKey(s) === normalizeSubDepartmentKey(prev.subDepartment))
          ) {
            return prev;
          }
          return { ...prev, subDepartment: subs[0] };
        });
      }
    }

    let cancelled = false;
    void fetchJobRoleOptions(form.designationId)
      .then((roles) => {
        if (cancelled) return;
        const list = (roles ?? []).map((r) => ({
          ...r,
          name: formatOnFloorRoleDisplay(r.name) || r.name,
        }));
        setRoleOptions(list);
        setForm((prev) => {
          if (prev.designationId !== form.designationId) return prev;
          const stillValid = list.some((r) => r.id === prev.jobRoleId);
          if (stillValid) return prev;
          return { ...prev, jobRoleId: list[0]?.id ?? "" };
        });
      })
      .catch(() => {
        if (!cancelled) setRoleOptions([]);
      });
    return () => {
      cancelled = true;
    };
  }, [open, form.designationId, desigOptions, rbacRoleOptions, mode, initialEmployee]);

  const selectedWorkLoc = useMemo(() => {
    if (!form.workLocation) return undefined;
    const target = form.workLocation.trim().toLowerCase();
    return workLocOptions.find(
      (l) =>
        l.name.toLowerCase() === target ||
        l.id.toLowerCase() === target ||
        (l.code && l.code.toLowerCase() === target),
    );
  }, [workLocOptions, form.workLocation]);

  const availableSubDepts = useMemo(() => {
    if (!form.designationId) return [];
    const matched = desigOptions.find((d) => d.id === form.designationId);
    if (!matched?.subDepartment) return [];
    return matched.subDepartment
      .split(",")
      .map((s) => formatSubDepartmentDisplay(s.trim()) || s.trim())
      .filter(Boolean);
  }, [desigOptions, form.designationId]);

  const hideReportingManagerField =
    isCoreDepartmentSelected ||
    (Boolean(form.departmentId && form.designationId) &&
      !managerEligibility.loading &&
      !managerEligibility.requiresReportingManager);

  const visibleDesigOptions = useMemo(() => {
    const selectedDept = deptOptions.find((d) => d.id === form.departmentId);
    return filterDesignationOptionsForDepartment(desigOptions, selectedDept?.name);
  }, [desigOptions, deptOptions, form.departmentId]);

  const bondExpiryDisplay = useMemo(
    () => formatBondExpiryDisplay(form.joiningDate, form.bondDelivered, form.bondDurationMonths),
    [form.joiningDate, form.bondDelivered, form.bondDurationMonths],
  );

  const bondStatusDisplay = useMemo(
    () => computeBondStatus(form.bondDelivered, form.joiningDate, form.bondDurationMonths),
    [form.bondDelivered, form.joiningDate, form.bondDurationMonths],
  );

  if (!open) return null;

  // Field change handler
  const setField = (field: OnboardField, value: string) => {
    const nextValue =
      field === "phone" || field === "altPhone" || field === "emergencyContact"
        ? toTenDigitPhone(value)
        : field === "firstName" || field === "lastName" || field === "emergencyContactName"
          ? toLettersName(value)
          : field === "workEmail"
            ? toEmailInput(value)
            : field === "bondDurationMonths"
              ? toDigits(value, 3)
              : field === "priorTotalExpYears" ||
                field === "priorTotalExpMonths" ||
                field === "priorRelevantExpYears" ||
                field === "priorRelevantExpMonths"
                ? toDigits(value, 2)
                : value;

    const updatedForm = { ...formRef.current, [field]: nextValue };
    if (field === "departmentId") {
      updatedForm.designationId = "";
      updatedForm.subDepartment = "";
      updatedForm.jobRoleId = "";
      updatedForm.role = "";
      updatedForm.reportingManagerId = "";
    }
    if (field === "designationId") {
      updatedForm.jobRoleId = "";
      const matchedDesig = desigOptions.find((d) => d.id === nextValue);
      if (matchedDesig?.subDepartment) {
        const subs = matchedDesig.subDepartment
          .split(",")
          .map((s) => formatSubDepartmentDisplay(s.trim()) || s.trim())
          .filter(Boolean);
        updatedForm.subDepartment = subs[0] ?? "";
      } else {
        updatedForm.subDepartment = "";
      }
      if (matchedDesig?.jobRoleId) {
        updatedForm.jobRoleId = matchedDesig.jobRoleId;
      }
      updatedForm.role = resolveDesignationRbacRoleName(matchedDesig, rbacRoleOptions) ?? "";
    }
    if (field === "bondDelivered" && nextValue !== "Yes") {
      updatedForm.bondDurationMonths = "0";
    } else if (field === "bondDelivered" && nextValue === "Yes" && updatedForm.bondDurationMonths === "0") {
      updatedForm.bondDurationMonths = "";
    }
    if (field === "projectAllocated") {
      const autoEm = getEngagementManagerForProject(nextValue);
      updatedForm.clientEngManagerMapping = autoEm;
    }

    if (
      field === "priorTotalExpYears" ||
      field === "priorTotalExpMonths" ||
      field === "priorRelevantExpYears" ||
      field === "priorRelevantExpMonths"
    ) {
      const totY = field === "priorTotalExpYears" ? nextValue : updatedForm.priorTotalExpYears;
      const totM = field === "priorTotalExpMonths" ? nextValue : updatedForm.priorTotalExpMonths;
      const relY = field === "priorRelevantExpYears" ? nextValue : updatedForm.priorRelevantExpYears;
      const relM = field === "priorRelevantExpMonths" ? nextValue : updatedForm.priorRelevantExpMonths;

      updatedForm.priorTotalExp = formatExpDisplay(totY, totM);
      updatedForm.priorRelevantExp = formatExpDisplay(relY, relM);
    }

    formRef.current = updatedForm;
    setForm(updatedForm);

    setErrors((prev) => {
      const nextErrors = { ...prev };
      const excludeCodes = mode === "edit" && initialEmployee ? existingCodes.filter((c) => c !== initialEmployee.id) : existingCodes;
      const message = validateOnboardField(
        field,
        updatedForm,
        excludeCodes,
        validationOptionsRef.current,
      );
      if (message) nextErrors[field] = message;
      else delete nextErrors[field];

      if (field === "departmentId") {
        delete nextErrors.reportingManagerId;
      }

      if (field === "phone" || field === "emergencyContact") {
        if ((updatedForm.emergencyContact || "").trim() || prev.emergencyContact) {
          const ecMsg = validateOnboardField(
            "emergencyContact",
            updatedForm,
            excludeCodes,
            validationOptionsRef.current,
          );
          if (ecMsg) nextErrors.emergencyContact = ecMsg;
          else delete nextErrors.emergencyContact;
        }
      }

      if (field === "gradYear" || field === "gradDegree") {
        const gradDegMsg = validateOnboardField("gradDegree", updatedForm, excludeCodes, validationOptions);
        if (gradDegMsg) nextErrors.gradDegree = gradDegMsg;
        else delete nextErrors.gradDegree;

        const gradYrMsg = validateOnboardField("gradYear", updatedForm, excludeCodes, validationOptions);
        if (gradYrMsg) nextErrors.gradYear = gradYrMsg;
        else delete nextErrors.gradYear;
      }

      if (field === "gradYear" || field === "postGradDegree" || field === "postGradYear") {
        const postGradDegMsg = validateOnboardField("postGradDegree", updatedForm, excludeCodes, validationOptions);
        if (postGradDegMsg) nextErrors.postGradDegree = postGradDegMsg;
        else delete nextErrors.postGradDegree;

        const postGradMsg = validateOnboardField("postGradYear", updatedForm, excludeCodes, validationOptions);
        if (postGradMsg) nextErrors.postGradYear = postGradMsg;
        else delete nextErrors.postGradYear;
      }

      if (
        field === "priorTotalExp" ||
        field === "priorTotalExpYears" ||
        field === "priorTotalExpMonths" ||
        field === "priorRelevantExp" ||
        field === "priorRelevantExpYears" ||
        field === "priorRelevantExpMonths"
      ) {
        const totMonthsMsg = validateOnboardField("priorTotalExpMonths", updatedForm, excludeCodes, validationOptions);
        if (totMonthsMsg) nextErrors.priorTotalExpMonths = totMonthsMsg;
        else delete nextErrors.priorTotalExpMonths;

        const relMonthsMsg = validateOnboardField("priorRelevantExpMonths", updatedForm, excludeCodes, validationOptions);
        if (relMonthsMsg) nextErrors.priorRelevantExpMonths = relMonthsMsg;
        else delete nextErrors.priorRelevantExpMonths;

        const relMsg = validateOnboardField("priorRelevantExpYears", updatedForm, excludeCodes, validationOptions);
        if (relMsg) {
          nextErrors.priorRelevantExp = relMsg;
          nextErrors.priorRelevantExpYears = relMsg;
        } else {
          delete nextErrors.priorRelevantExp;
          delete nextErrors.priorRelevantExpYears;
        }
      }

      if (field === "projectAllocated" && updatedForm.clientEngManagerMapping) {
        delete nextErrors.clientEngManagerMapping;
      }

      if (field === "bondDelivered" && nextValue !== "Yes") {
        delete nextErrors.bondDurationMonths;
      } else if (field === "bondDelivered" && nextValue === "Yes" && prev.bondDurationMonths) {
        const durationMsg = validateOnboardField(
          "bondDurationMonths",
          updatedForm,
          excludeCodes,
          validationOptions,
        );
        if (durationMsg) nextErrors.bondDurationMonths = durationMsg;
        else delete nextErrors.bondDurationMonths;
      }

      return nextErrors;
    });
  };

  const blurField = (field: OnboardField) => {
    const currentForm = formRef.current;
    if (field === "workEmail") {
      const trimmed = currentForm[field].trim();
      if (trimmed !== currentForm[field]) {
        setField(field, trimmed);
        return;
      }
    }
    const excludeCodes = mode === "edit" && initialEmployee ? existingCodes.filter((c) => c !== initialEmployee.id) : existingCodes;
    const message = validateOnboardField(
      field,
      currentForm,
      excludeCodes,
      validationOptionsRef.current,
    );
    setErrors((prev) => {
      const nextErrors = { ...prev };
      if (message) nextErrors[field] = message;
      else delete nextErrors[field];
      if (field === "phone" && ((currentForm.emergencyContact || "").trim() || prev.emergencyContact)) {
        const ecMsg = validateOnboardField(
          "emergencyContact",
          currentForm,
          excludeCodes,
          validationOptionsRef.current,
        );
        if (ecMsg) nextErrors.emergencyContact = ecMsg;
        else delete nextErrors.emergencyContact;
      }
      return nextErrors;
    });
  };

  // Submit handler
  const handleSubmit = async (e?: React.FormEvent) => {
    e?.preventDefault();
    const excludeCodes = mode === "edit" && initialEmployee ? existingCodes.filter((c) => c !== initialEmployee.id) : existingCodes;
    const nextErrors = validateOnboardForm(form, excludeCodes, validationOptionsRef.current);
    setErrors(nextErrors);
    const errorEntries = Object.entries(nextErrors) as [OnboardField, string][];
    if (errorEntries.length > 0) {
      const firstField = errorEntries[0][0];
      const targetElement =
        document.getElementById(`form-${firstField}`) ||
        document.querySelector(`[name="${firstField}"]`);

      if (targetElement) {
        targetElement.scrollIntoView({ behavior: "smooth", block: "center" });
        if ("focus" in targetElement && typeof (targetElement as any).focus === "function") {
          setTimeout(() => (targetElement as HTMLElement).focus(), 150);
        }
      }
      return;
    }
    setIsSubmitting(true);
    try {
      const resolvedDepartmentId = form.departmentId || null;
      const resolvedDesignationId = form.designationId || null;
      const resolvedJobRoleId = form.jobRoleId || null;
      let resolvedReportingManagerId = form.reportingManagerId.trim() || null;
      if (resolvedReportingManagerId) {
        const currentMgr = managerOptions.find(
          (m) =>
            m.id === resolvedReportingManagerId ||
            (m.parentId && m.parentId === resolvedReportingManagerId),
        );
        if (currentMgr) {
          resolvedReportingManagerId = currentMgr.id;
        }
      }
      const resolvedBusinessUnit = form.businessUnit.trim() || null;
      const resolvedWorkLocation = form.workLocation.trim() || null;

      const selectedStatus = employeeStatusOptions.find((s) => s.id === form.employeeStatusId);
      const employeeStatusName = selectedStatus?.name ?? (mode === "create" ? "Active" : initialEmployee?.confirmationStatus || "Active");

      const bondDelivered = form.bondDelivered.trim() || "No";
      const bondDurationMonths =
        bondDelivered === "Yes" ? Number(form.bondDurationMonths || "0") : 0;
      const bondExpiryDate =
        bondDelivered === "Yes"
          ? computeBondExpiryDate(form.joiningDate, bondDelivered, form.bondDurationMonths)
          : null;
      const bondStatus = computeBondStatus(
        bondDelivered,
        form.joiningDate,
        form.bondDurationMonths,
      );
      const empCode = form.employeeCode.trim();

      const calculatedCategory =
        form.workerType === "Intern"
          ? "Intern - Paid"
          : form.workerType === "Contract"
            ? "Contract-based"
            : bondDelivered === "Yes"
              ? "Permanent - Bond"
              : "Permanent - Without Bond";

      const experienceString =
        form.expType === "Fresher"
          ? "Fresher"
          : `${formatExpDisplay(form.priorTotalExpYears, form.priorTotalExpMonths) || form.priorTotalExp || "0"} (Relevant: ${formatExpDisplay(form.priorRelevantExpYears, form.priorRelevantExpMonths) || form.priorRelevantExp || "0"})`;

      const educationString = form.gradDegree
        ? `${form.gradDegree}${form.gradYear ? " (" + form.gradYear + ")" : ""}${
            form.postGradDegree && form.postGradDegree !== "NA"
              ? ", " + form.postGradDegree + (form.postGradYear && form.postGradYear !== "NA" ? " (" + form.postGradYear + ")" : "")
              : ""
          }`
        : blankToNull(form.education);

      // Probation status resolution
      const probationStatus =
        mode === "edit"
          ? form.probationStatus || initialEmployee?.probationStatus || (employeeStatusName === "Active - Probation" ? "Ongoing" : "Completed")
          : employeeStatusName === "Active - Probation"
            ? "Ongoing"
            : "Completed";

      let resolvedExperience = experienceString;
      let resolvedPriorTotalExp =
        formatExpDisplay(form.priorTotalExpYears, form.priorTotalExpMonths) || form.priorTotalExp || "0";
      let resolvedPriorRelevantExp =
        formatExpDisplay(form.priorRelevantExpYears, form.priorRelevantExpMonths) || form.priorRelevantExp || "0";
      let resolvedBondStatus = bondStatus;
      let resolvedBondExpiryDate = bondExpiryDate;
      let resolvedCategory = calculatedCategory;

      if (mode === "edit" && initialEmployee) {
        const initVals = employeeToOnboardValues(initialEmployee);
        const expUnchanged =
          form.expType === initVals.expType &&
          form.priorTotalExpYears === initVals.priorTotalExpYears &&
          form.priorTotalExpMonths === initVals.priorTotalExpMonths &&
          form.priorRelevantExpYears === initVals.priorRelevantExpYears &&
          form.priorRelevantExpMonths === initVals.priorRelevantExpMonths;

        if (expUnchanged) {
          if (initialEmployee.experience) resolvedExperience = initialEmployee.experience;
          if (initialEmployee.priorTotalExp) resolvedPriorTotalExp = initialEmployee.priorTotalExp;
          if (initialEmployee.priorRelevantExp) resolvedPriorRelevantExp = initialEmployee.priorRelevantExp;
        }

        const bondUnchanged =
          form.bondDelivered === initVals.bondDelivered &&
          form.joiningDate === initVals.joiningDate &&
          form.bondDurationMonths === initVals.bondDurationMonths;

        if (bondUnchanged) {
          if (initialEmployee.bondStatus) resolvedBondStatus = initialEmployee.bondStatus;
          if (initialEmployee.bondExpiryDate) resolvedBondExpiryDate = initialEmployee.bondExpiryDate;
        }

        const workerTypeUnchanged = form.workerType === initVals.workerType;
        if (workerTypeUnchanged && bondUnchanged && initialEmployee.category) {
          resolvedCategory = initialEmployee.category;
        }
      }

      const payload: Record<string, unknown> = {
        employeeCode: empCode,
        firstName: form.firstName.trim(),
        lastName: form.lastName.trim(),
        workEmail: form.workEmail.trim(),
        personalEmail: blankToNull(form.personalEmail),
        phone: blankToNull(form.phone),
        altPhone: blankToNull(form.altPhone),
        address: blankToNull(form.address),
        emergencyContact: blankToNull(form.emergencyContact),
        emergencyContactName: blankToNull(form.emergencyContactName),
        emergencyContactRelation: blankToNull(form.emergencyContactRelation),
        departmentId: resolvedDepartmentId,
        designationId: resolvedDesignationId,
        jobRoleId: resolvedJobRoleId,
        // RBAC role is the designation's mapped role. The API derives it from the designation
        // as well, so an On Floor Role name is never sent here in its place.
        role: form.role || null,
        reportingManagerId: resolvedReportingManagerId,
        clearReportingManager: mode === "edit" && !resolvedReportingManagerId ? true : undefined,
        businessUnit: resolvedBusinessUnit,
        workLocation: resolvedWorkLocation,
        category: resolvedCategory,
        joiningDate: blankToNull(form.joiningDate),
        status: directoryStatusFromEmployeeStatusName(employeeStatusName),
        employeeStatusId: form.employeeStatusId || null,
        confirmationStatus: employeeStatusName,
        probationStatus: blankToNull(probationStatus),
        experience: resolvedExperience,
        previousCompany: blankToNull(form.previousCompany),
        employmentType: blankToNull(form.workerType),
        bondDelivered,
        bondDurationMonths,
        bondExpiryDate: resolvedBondExpiryDate,
        bondStatus: resolvedBondStatus,
        projectSite: resolvedWorkLocation === "Onsite" ? blankToNull(form.projectSite) : null,
        assetId: blankToNull(form.assetId),
        education: educationString,
        gradDegree: blankToNull(form.gradDegree),
        gradYear: blankToNull(form.gradYear),
        postGradDegree: form.postGradDegree === "NA" ? "NA" : blankToNull(form.postGradDegree),
        postGradYear: form.postGradYear === "NA" ? "NA" : blankToNull(form.postGradYear),
        expType: form.expType,
        priorTotalExp: resolvedPriorTotalExp,
        priorRelevantExp: resolvedPriorRelevantExp,
        certifications: csvToList(form.certifications),
        pmoDepartment: blankToNull(form.pmoDepartment),
        subDepartment: blankToNull(formatSubDepartmentDisplay(form.subDepartment) || form.subDepartment),
        billableStatus: blankToNull(form.billableStatus),
        clientLocation: blankToNull(form.clientLocation),
        projectType: blankToNull(form.projectType),
        projectAllocated: blankToNull(form.projectAllocated),
        clientEngManagerMapping: blankToNull(form.clientEngManagerMapping),
        createLogin,
      };

      let savedResult: Employee | undefined;
      if (mode === "create") {
        const created = await createEmployee(payload);
        savedResult = toUiEmployee(created);
        toast.success("Employee onboarded successfully");
      } else if (initialEmployee) {
        const updated = await updateEmployee(initialEmployee.id, payload);
        savedResult = toUiEmployee(updated);
        toast.success("Employee profile updated successfully");
      }

      await onSuccess(savedResult);
      onClose();
    } catch (error: any) {
      toast.error(error?.message ?? `Failed to ${mode === "create" ? "onboard" : "update"} employee`);
    } finally {
      setIsSubmitting(false);
    }
  };

  const panelContent = (
    <div className="fixed inset-0 z-[100] flex justify-end">
      <div className="absolute inset-0 bg-black/50 backdrop-blur-[1px] transition-opacity" onClick={onClose} />
      <div className="relative flex h-full w-full max-w-4xl flex-col bg-background shadow-2xl animate-in slide-in-from-right duration-200">
        {/* header */}
        <div className="flex items-center justify-between border-b border-border bg-card px-6 py-4">
          <div>
            <h2 className="text-base font-semibold text-foreground">
              {mode === "create" ? "Onboard New Employee" : `Edit Employee: ${initialEmployee?.firstName} ${initialEmployee?.lastName} (${initialEmployee?.id})`}
            </h2>
            <p className="text-xs text-muted-foreground">
              {mode === "create"
                ? "Fill in employee details to create their profile."
                : "Update employee details across the 5 canonical sections."}
            </p>
          </div>
          <button
            type="button"
            onClick={onClose}
            className="rounded-md p-1.5 text-muted-foreground hover:bg-accent hover:text-foreground transition-colors"
          >
            <X className="h-5 w-5" />
          </button>
        </div>

        <form
          noValidate
          autoComplete="off"
          autoCorrect="off"
          data-lpignore="true"
          data-1p-ignore="true"
          data-form-type="other"
          onSubmit={handleSubmit}
          className="relative flex min-h-0 flex-1 flex-col"
        >
          {/* Decoy fields absorb Chrome autofill */}
          <div aria-hidden="true" className="pointer-events-none absolute h-0 w-0 overflow-hidden opacity-0">
            <input type="text" name="username" autoComplete="username" tabIndex={-1} defaultValue="" />
            <input type="email" name="email" autoComplete="email" tabIndex={-1} defaultValue="" />
            <input type="password" name="password" autoComplete="new-password" tabIndex={-1} defaultValue="" />
          </div>

          {/* scrollable body */}
          <div className="flex-1 space-y-5 overflow-y-auto px-6 py-6" id="employee-form-scroll-container">
            <FormSection title="1. Personal Information">
              <FormField
                label="First Name"
                name="firstName"
                required
                maxLength={FIELD_MAX.firstName}
                placeholder="First name"
                value={form.firstName}
                onChange={(v) => setField("firstName", v)}
                onBlur={() => blurField("firstName")}
                error={errors.firstName}
              />
              <FormField
                label="Last Name"
                name="lastName"
                required
                maxLength={FIELD_MAX.lastName}
                placeholder="Last name"
                value={form.lastName}
                onChange={(v) => setField("lastName", v)}
                onBlur={() => blurField("lastName")}
                error={errors.lastName}
              />
              <FormField
                label="Phone (Personal)"
                name="phone"
                required
                inputMode="numeric"
                maxLength={FIELD_MAX.phone}
                placeholder="10-digit number"
                prefix="+91"
                value={form.phone}
                onChange={(v) => setField("phone", v)}
                onBlur={() => blurField("phone")}
                error={errors.phone}
              />
              <FormField
                label="Alternate Contact Number"
                name="altPhone"
                inputMode="numeric"
                maxLength={FIELD_MAX.phone}
                placeholder="10-digit number"
                prefix="+91"
                value={form.altPhone}
                onChange={(v) => setField("altPhone", v)}
                onBlur={() => blurField("altPhone")}
                error={errors.altPhone}
              />
              <WorkEmailField
                required
                id="form-workEmail"
                prefix={workEmailPrefix}
                domain={workEmailDomain}
                domainOptions={emailDomainOptions}
                error={errors.workEmail}
                prefixInputProps={{
                  readOnly: true,
                  autoComplete: "new-password",
                  "data-lpignore": "true",
                  "data-1p-ignore": "true",
                  "data-bwignore": "true",
                  "data-form-type": "other",
                  onFocus: (e) => e.currentTarget.removeAttribute("readonly"),
                  onMouseDown: (e) => e.currentTarget.removeAttribute("readonly"),
                } as any}
                onPrefixChange={(raw) => {
                  const cleanPrefix = toEmailLocalPart(raw);
                  setWorkEmailPrefix(cleanPrefix);
                  const fullEmail = cleanPrefix ? `${cleanPrefix}@${workEmailDomain}` : "";
                  const updatedForm = { ...formRef.current, workEmail: fullEmail };
                  formRef.current = updatedForm;
                  setForm(updatedForm);
                  const excludeCodes =
                    mode === "edit" && initialEmployee
                      ? existingCodes.filter((c) => c !== initialEmployee.id)
                      : existingCodes;
                  setErrors((prev) => {
                    const next = { ...prev };
                    if (!cleanPrefix) {
                      next.workEmail = "Work email is required";
                    } else if (!isValidEmailLocalPart(cleanPrefix)) {
                      next.workEmail = "Username can only contain letters, numbers, '.', '-' and '_'";
                    } else {
        const msg = validateOnboardField(
          "workEmail",
          updatedForm,
          excludeCodes,
          validationOptionsRef.current,
        );
                      if (msg) next.workEmail = msg;
                      else delete next.workEmail;
                    }
                    return next;
                  });
                }}
                onDomainChange={(newDomain) => {
                  setWorkEmailDomain(newDomain);
                  const fullEmail = workEmailPrefix ? `${workEmailPrefix}@${newDomain}` : "";
                  const updatedForm = { ...formRef.current, workEmail: fullEmail };
                  formRef.current = updatedForm;
                  setForm(updatedForm);
                  if (workEmailPrefix && isValidEmailLocalPart(workEmailPrefix)) {
                    const excludeCodes =
                      mode === "edit" && initialEmployee
                        ? existingCodes.filter((c) => c !== initialEmployee.id)
                        : existingCodes;
                    const msg = validateOnboardField(
                      "workEmail",
                      updatedForm,
                      excludeCodes,
                      validationOptionsRef.current,
                    );
                    setErrors((prev) => {
                      const next = { ...prev };
                      if (msg) next.workEmail = msg;
                      else delete next.workEmail;
                      return next;
                    });
                  }
                }}
                onPrefixBlur={() => blurField("workEmail")}
              />
              <div className="col-span-full">
                <FormSelect
                  id="form-address"
                  label="Current address - Railway Station"
                  required
                  error={errors.address}
                  options={addressCityOptions}
                  value={form.address}
                  onChange={(v) => setField("address", v)}
                  placeholder="Select railway station (Western, Central, Harbour, Trans-Harbour)…"
                  showSearch
                />
              </div>

              {/* Emergency Contact Group Header */}
              <div className="col-span-full pt-3 pb-1 border-t border-border/70">
                <div className="flex items-center gap-2">
                  <span className="h-1.5 w-1.5 rounded-full bg-rose-500" />
                  <h4 className="text-xs font-semibold uppercase tracking-wider text-muted-foreground">
                    Emergency Contact Details
                  </h4>
                </div>
              </div>

              <FormField
                label="Emergency Contact Name"
                name="emergencyContactName"
                required
                maxLength={FIELD_MAX.emergencyContactName}
                placeholder="Full name of emergency contact"
                value={form.emergencyContactName}
                onChange={(v) => setField("emergencyContactName", v)}
                onBlur={() => blurField("emergencyContactName")}
                error={errors.emergencyContactName}
              />
              <FormField
                label="Emergency Contact Number"
                name="emergencyContact"
                required
                inputMode="numeric"
                maxLength={FIELD_MAX.phone}
                placeholder="10-digit number"
                prefix="+91"
                value={form.emergencyContact}
                onChange={(v) => setField("emergencyContact", v)}
                onBlur={() => blurField("emergencyContact")}
                error={errors.emergencyContact}
              />
              <FormSelect
                id="form-emergencyContactRelation"
                label="Relation with Emergency Contact"
                required
                error={errors.emergencyContactRelation}
                options={[...EMERGENCY_RELATION_OPTIONS]}
                value={form.emergencyContactRelation}
                onChange={(v) => setField("emergencyContactRelation", v)}
                placeholder="Select relation…"
              />
            </FormSection>

            <FormSection title="2. Organization Assignment">
              <TkIdField
                id="form-employeeCode"
                required
                prefix={tkPrefix}
                digits={splitTkId(form.employeeCode).digits}
                onChange={(prefix, digits) => {
                  setTkPrefix(prefix);
                  setField("employeeCode", joinTkId(prefix, digits));
                }}
                onBlur={() => blurField("employeeCode")}
                error={errors.employeeCode}
              />
              <FormSelect
                id="form-departmentId"
                label="Department"
                required
                error={errors.departmentId}
                options={deptOptions.map((o) => ({ value: o.id, label: o.name }))}
                value={form.departmentId}
                onChange={(id) => setField("departmentId", id)}
              />
              <FormSelect
                id="form-designationId"
                label="Designation"
                required
                error={errors.designationId}
                options={visibleDesigOptions.map((o) => ({ value: o.id, label: o.name }))}
                value={form.designationId}
                disabled={!form.departmentId}
                disabledHint="Select a department first"
                onChange={(id) => {
                  setField("designationId", id);
                  const matchedDesig = desigOptions.find((d) => d.id === id);
                  const mappedRoleName = resolveDesignationRbacRoleName(matchedDesig, rbacRoleOptions);
                  setField("role", mappedRoleName ?? "");
                }}
              />
              <div className="block">
                <span className={cn(FORM_LABEL_CLS, "flex items-center justify-between")}>
                  <span>Sub-Department</span>
                  <span className="text-[10px] font-normal text-muted-foreground">Auto-mapped</span>
                </span>
                <SearchableSelect
                  id="emp-field-sub-department"
                  placeholder="Select Sub-Department..."
                  searchPlaceholder="Search sub-departments..."
                  options={
                    availableSubDepts.length > 0
                      ? availableSubDepts.map((s) => ({ value: s, label: s }))
                      : form.subDepartment
                        ? [{ value: form.subDepartment, label: form.subDepartment }]
                        : []
                  }
                  value={form.subDepartment}
                  onChange={(val) => setField("subDepartment", val)}
                  disabled={!form.designationId}
                  disabledHint="Select a designation first"
                  className="w-full text-xs"
                  buttonClassName={cn(
                    "h-9 text-xs transition-all",
                    !form.subDepartment && "text-muted-foreground",
                  )}
                />
              </div>
              <FormField
                id="form-role"
                label="Assigned RBAC Role"
                required
                readOnly
                value={
                  rbacRoleOptions.find((r) => r.name === form.role)?.displayName
                  || desigOptions.find((d) => d.id === form.designationId && d.defaultRoleName === form.role)?.defaultRoleDisplayName
                  || form.role
                  || (form.designationId ? "No RBAC role is mapped to this designation" : "Select a designation first")
                }
                error={errors.role}
              />
              <FormField
                id="form-jobRoleId"
                label="On Floor Role"
                readOnly
                value={
                  desigOptions.find((d) => d.id === form.designationId)?.jobRoleName
                  || roleOptions.find((r) => r.id === form.jobRoleId)?.name
                  || (form.designationId ? "No on-floor role is mapped to this designation" : "Select a designation first")
                }
              />
              <FormSelect
                id="form-businessUnit"
                label="Business Unit"
                options={buOptions.map((o) => ({ value: o.id, label: o.name }))}
                value={buOptions.find((b) => b.name === form.businessUnit || b.id === form.businessUnit)?.id ?? form.businessUnit}
                placeholder="Select business unit"
                onChange={(id) => {
                  const match = buOptions.find((b) => b.id === id);
                  setField("businessUnit", match?.name ?? id);
                }}
              />
              {!hideReportingManagerField ? (
                <div>
                  <FormSelect
                    id="form-reportingManagerId"
                    label="Reporting Manager"
                    required
                    error={errors.reportingManagerId}
                    options={managerOptions.map((o) => ({ value: o.id, label: o.name }))}
                    value={
                      managerOptions.find(
                        (m) => m.id === form.reportingManagerId || (m.parentId && m.parentId === form.reportingManagerId),
                      )?.id ?? form.reportingManagerId
                    }
                    disabled={!form.departmentId || !form.designationId}
                    disabledHint="Select department and designation first"
                    placeholder={
                      managerEligibility.loading
                        ? "Loading eligible managers…"
                        : managerOptions.length === 0 && form.departmentId && form.designationId
                          ? "No eligible reporting manager available"
                          : "Select reporting manager"
                    }
                    onChange={(id) => setField("reportingManagerId", id)}
                  />
                  {form.departmentId &&
                  form.designationId &&
                  !managerEligibility.loading &&
                  managerOptions.length === 0 ? (
                    <p className="mt-1 text-[11px] text-amber-600 dark:text-amber-400">
                      {managerEligibility.emptyReason ||
                        "No eligible reporting manager exists for the selected Department, Designation, and Sub-Department."}
                    </p>
                  ) : null}
                </div>
              ) : null}
              <FormSelect
                id="form-workLocation"
                label="Work Location"
                required
                error={errors.workLocation}
                options={workLocOptions.map((o) => ({ value: o.id, label: o.name }))}
                value={selectedWorkLoc?.id ?? form.workLocation}
                placeholder="Select work location"
                onChange={(id) => {
                  const loc = workLocOptions.find(
                    (l) =>
                      l.id === id ||
                      l.name.toLowerCase() === id.toLowerCase() ||
                      (l.code && l.code.toLowerCase() === id.toLowerCase()),
                  );
                  const selectedName = loc ? loc.name : id;
                  const updatedForm = {
                    ...formRef.current,
                    workLocation: selectedName,
                    projectSite: selectedName === "Onsite" ? formRef.current.projectSite : "",
                  };
                  formRef.current = updatedForm;
                  setForm(updatedForm);
                  const excludeCodes =
                    mode === "edit" && initialEmployee
                      ? existingCodes.filter((c) => c !== initialEmployee.id)
                      : existingCodes;
                  const locationMsg = validateOnboardField(
                    "projectSite",
                    updatedForm,
                    excludeCodes,
                    validationOptionsRef.current,
                  );
                  const workLocMsg = validateOnboardField(
                    "workLocation",
                    updatedForm,
                    excludeCodes,
                    validationOptionsRef.current,
                  );
                  setErrors((prev) => {
                    const next = { ...prev };
                    if (workLocMsg) next.workLocation = workLocMsg;
                    else delete next.workLocation;
                    if (locationMsg) next.projectSite = locationMsg;
                    else delete next.projectSite;
                    return next;
                  });
                }}
              />
              <FormField
                id="form-projectSite"
                name="projectSite"
                label="Location"
                required={form.workLocation === "Onsite"}
                disabled={form.workLocation !== "Onsite"}
                placeholder="Enter onsite location"
                maxLength={200}
                value={form.workLocation === "Onsite" ? form.projectSite : ""}
                onChange={(v) => setField("projectSite", v)}
                onBlur={() => blurField("projectSite")}
                error={form.workLocation === "Onsite" ? errors.projectSite : undefined}
              />
            </FormSection>

            <FormSection title="3. Employment Information">
              <FormField
                id="form-joiningDate"
                name="joiningDate"
                label="Date of Joining"
                type="date"
                required={mode === "create"}
                min={mode === "create" ? isoDateToday() : undefined}
                value={form.joiningDate}
                onChange={(v) => setField("joiningDate", v)}
                onBlur={() => blurField("joiningDate")}
                error={mode === "create" ? errors.joiningDate : undefined}
              />
              <FormField
                id="form-assetId"
                name="assetId"
                label="Asset ID"
                placeholder="e.g. AST-1001"
                maxLength={FIELD_MAX.assetId}
                value={form.assetId}
                onChange={(v) => setField("assetId", v)}
              />
              <FormSelect
                id="form-employeeStatusId"
                label="Employee Status"
                required
                error={errors.employeeStatusId}
                options={employeeStatusOptions.map((s) => ({ value: s.id, label: s.name }))}
                value={form.employeeStatusId}
                onChange={(v) => setField("employeeStatusId", v)}
              />
              {mode === "edit" ? (
                <FormSelect
                  id="form-probationStatus"
                  label="Probation Status"
                  options={["Ongoing", "Completed", "Not Completed"]}
                  value={form.probationStatus || "Ongoing"}
                  onChange={(v) => setField("probationStatus", v)}
                />
              ) : null}
              <FormSelect
                id="form-workerType"
                label="Worker Type"
                required
                placeholder="Select worker type"
                error={errors.workerType}
                options={workerTypeOptions}
                value={form.workerType}
                onChange={(v) => setField("workerType", v)}
              />
              <FormSelect
                id="form-bondDelivered"
                label="Bond Delivered"
                required
                placeholder="Select bond delivered"
                error={errors.bondDelivered}
                options={bondDeliveredOptions}
                value={form.bondDelivered}
                onChange={(v) => setField("bondDelivered", v)}
              />
              <FormField
                id="form-bondDurationMonths"
                name="bondDurationMonths"
                label="Bond Duration"
                inputMode="numeric"
                maxLength={3}
                placeholder="Months"
                suffix="months"
                disabled={form.bondDelivered !== "Yes"}
                value={form.bondDelivered === "Yes" ? form.bondDurationMonths : ""}
                onChange={(v) => setField("bondDurationMonths", v)}
                onBlur={() => blurField("bondDurationMonths")}
                error={errors.bondDurationMonths}
              />
              <FormField
                label="Bond Expiry Date"
                readOnly
                value={form.bondDelivered ? bondExpiryDisplay : ""}
              />
              <FormField
                label="Bond Status"
                readOnly
                value={form.bondDelivered ? bondStatusDisplay : ""}
              />
            </FormSection>

            <FormSection title="4. Education & Experience">
              <FormSelect
                id="form-gradDegree"
                label="Graduation Degree Name"
                options={gradDegreeOptions.map((o) => ({ value: o.id, label: o.name }))}
                value={
                  gradDegreeOptions.find(
                    (g) => g.name.toLowerCase() === form.gradDegree.toLowerCase() || g.id === form.gradDegree,
                  )?.id ?? form.gradDegree
                }
                placeholder="Select graduation degree (BE, B.Tech, B.Sc)…"
                required={Boolean(form.gradYear && form.gradYear !== "NA")}
                error={errors.gradDegree}
                onChange={(id) => {
                  const match = gradDegreeOptions.find((g) => g.id === id);
                  setField("gradDegree", match?.name ?? id);
                }}
              />

              <FormSelect
                id="form-gradYear"
                label="Graduation - Passing Year"
                options={PASSING_YEAR_OPTIONS.map((y) => ({ value: y, label: y }))}
                value={form.gradYear}
                required={Boolean(form.gradDegree && form.gradDegree !== "NA")}
                onChange={(v) => {
                  setField("gradYear", v);
                }}
                placeholder="Select graduation passing year…"
                error={errors.gradYear}
              />

              <FormSelect
                id="form-postGradDegree"
                label="Post Graduation Degree Name"
                options={postGradDegreeOptions.map((o) => ({ value: o.id, label: o.name }))}
                value={
                  postGradDegreeOptions.find(
                    (p) => p.name.toLowerCase() === form.postGradDegree.toLowerCase() || p.id === form.postGradDegree,
                  )?.id ?? form.postGradDegree
                }
                placeholder="Select post graduation degree (MBA, M.Tech, NA)…"
                error={errors.postGradDegree}
                onChange={(id) => {
                  const match = postGradDegreeOptions.find((p) => p.id === id);
                  const degName = match?.name ?? id;
                  setField("postGradDegree", degName);
                  if (degName === "NA") {
                    setField("postGradYear", "NA");
                  } else if (!formRef.current.postGradYear || formRef.current.postGradYear === "NA") {
                    setField("postGradYear", "");
                  }
                }}
              />

              <FormSelect
                id="form-postGradYear"
                label="Post Graduation - Passing Year"
                options={[
                  { value: "NA", label: "NA" },
                  ...PASSING_YEAR_OPTIONS.filter((y) => {
                    if (!form.gradYear || form.gradYear === "NA") return true;
                    const gYear = parseInt(form.gradYear, 10);
                    return isNaN(gYear) || parseInt(y, 10) > gYear;
                  }).map((y) => ({ value: y, label: y })),
                ]}
                value={form.postGradDegree === "NA" ? "NA" : form.postGradYear}
                disabled={form.postGradDegree === "NA"}
                required={Boolean(form.postGradDegree && form.postGradDegree !== "NA")}
                onChange={(v) => {
                  setField("postGradYear", v);
                }}
                placeholder="Select post graduation passing year…"
                error={errors.postGradYear}
              />

              <FormSelect
                id="form-expType"
                label="Experience / Fresher"
                placeholder="Select experience"
                options={experienceOptions.map((option) => ({ value: option, label: option }))}
                value={form.expType}
                onChange={(v) => {
                  setForm((prev) => ({
                    ...prev,
                    expType: v,
                    priorTotalExp: v === "Fresher" ? "0" : prev.priorTotalExp === "0" ? "" : prev.priorTotalExp,
                    priorRelevantExp: v === "Fresher" ? "0" : prev.priorRelevantExp === "0" ? "" : prev.priorRelevantExp,
                    priorTotalExpYears: v === "Fresher" ? "0" : prev.priorTotalExpYears === "0" ? "" : prev.priorTotalExpYears,
                    priorTotalExpMonths: v === "Fresher" ? "0" : prev.priorTotalExpMonths === "0" ? "" : prev.priorTotalExpMonths,
                    priorRelevantExpYears: v === "Fresher" ? "0" : prev.priorRelevantExpYears === "0" ? "" : prev.priorRelevantExpYears,
                    priorRelevantExpMonths: v === "Fresher" ? "0" : prev.priorRelevantExpMonths === "0" ? "" : prev.priorRelevantExpMonths,
                  }));
                }}
              />

              <div id="form-priorTotalExpMonths" className="space-y-1">
                <span className={FORM_LABEL_CLS}>Total experience prior to Talakunchi</span>
                <div className="grid grid-cols-2 gap-2">
                  <FormField
                    label=""
                    placeholder="0"
                    suffix="years"
                    inputMode="numeric"
                    maxLength={2}
                    disabled={form.expType === "Fresher"}
                    value={form.expType === "Fresher" ? "0" : form.priorTotalExpYears}
                    onChange={(v) => setField("priorTotalExpYears", v)}
                    onBlur={() => blurField("priorTotalExpYears")}
                    error={Boolean(errors.priorTotalExpYears)}
                    hideErrorText
                  />
                  <FormField
                    label=""
                    placeholder="0"
                    suffix="months"
                    inputMode="numeric"
                    maxLength={2}
                    disabled={form.expType === "Fresher"}
                    value={form.expType === "Fresher" ? "0" : form.priorTotalExpMonths}
                    onChange={(v) => setField("priorTotalExpMonths", v)}
                    onBlur={() => blurField("priorTotalExpMonths")}
                    error={Boolean(errors.priorTotalExpMonths)}
                    hideErrorText
                  />
                </div>
                {errors.priorTotalExpMonths ? (
                  <p className={FORM_ERROR_CLS}>{errors.priorTotalExpMonths}</p>
                ) : (errors.priorTotalExp || errors.priorTotalExpYears) ? (
                  <p className={FORM_ERROR_CLS}>{errors.priorTotalExp || errors.priorTotalExpYears}</p>
                ) : null}
              </div>

              <div id="form-priorRelevantExpMonths" className="space-y-1">
                <span className={FORM_LABEL_CLS}>Relevant experience prior to Talakunchi</span>
                <div className="grid grid-cols-2 gap-2">
                  <FormField
                    label=""
                    placeholder="0"
                    suffix="years"
                    inputMode="numeric"
                    maxLength={2}
                    disabled={form.expType === "Fresher"}
                    value={form.expType === "Fresher" ? "0" : form.priorRelevantExpYears}
                    onChange={(v) => setField("priorRelevantExpYears", v)}
                    onBlur={() => blurField("priorRelevantExpYears")}
                    error={Boolean(errors.priorRelevantExpYears || errors.priorRelevantExp)}
                    hideErrorText
                  />
                  <FormField
                    label=""
                    placeholder="0"
                    suffix="months"
                    inputMode="numeric"
                    maxLength={2}
                    disabled={form.expType === "Fresher"}
                    value={form.expType === "Fresher" ? "0" : form.priorRelevantExpMonths}
                    onChange={(v) => setField("priorRelevantExpMonths", v)}
                    onBlur={() => blurField("priorRelevantExpMonths")}
                    error={Boolean(errors.priorRelevantExpMonths || errors.priorRelevantExp || errors.priorRelevantExpYears)}
                    hideErrorText
                  />
                </div>
                {errors.priorRelevantExpMonths ? (
                  <p className={FORM_ERROR_CLS}>{errors.priorRelevantExpMonths}</p>
                ) : (errors.priorRelevantExp || errors.priorRelevantExpYears) ? (
                  <p className={FORM_ERROR_CLS}>{errors.priorRelevantExp || errors.priorRelevantExpYears}</p>
                ) : null}
              </div>

              <div className="md:col-span-2 lg:col-span-2">
                <CertificationMultiSelect
                  label="Certification Details"
                  certOptions={certOptions}
                  value={form.certifications}
                  onChange={(val) => setField("certifications", val)}
                />
              </div>
            </FormSection>

            {mode === "edit" && (
              <FormSection title="5. PMO Section">
                <FormSelect
                  id="form-pmoDepartment"
                  label="Department"
                  options={PMO_DEPARTMENT_OPTIONS}
                  value={form.pmoDepartment}
                  onChange={(v) => setField("pmoDepartment", v)}
                  placeholder="Select department…"
                  showSearch
                />
                <FormSelect
                  id="form-billableStatus"
                  label="Billable / Non Billable Status"
                  options={billableOptions}
                  value={form.billableStatus}
                  onChange={(v) => setField("billableStatus", v)}
                  placeholder="Select status…"
                />
                <FormSelect
                  id="form-clientLocation"
                  label="Client Location"
                  options={addressCityOptions}
                  value={form.clientLocation}
                  onChange={(v) => setField("clientLocation", v)}
                  placeholder="Select railway station (Western, Central, Harbour, Trans-Harbour)…"
                  showSearch
                />
                <FormSelect
                  id="form-projectType"
                  label="Project Type"
                  options={employeeProjectTypeOptions}
                  value={form.projectType}
                  onChange={(v) => setField("projectType", v)}
                  placeholder="Select project type…"
                />
                <FormSelect
                  id="form-projectAllocated"
                  label="Project Allocated"
                  options={projectAllocatedOptions}
                  value={form.projectAllocated}
                  onChange={(v) => {
                    setField("projectAllocated", v);
                    const autoEM = getEngagementManagerForProject(v);
                    setField("clientEngManagerMapping", autoEM);
                  }}
                  placeholder="Select allocated project…"
                  showSearch
                />
                <div className="space-y-1">
                  <FormField
                    id="form-clientEngManagerMapping"
                    label="Client Engagement Manager"
                    name="clientEngManagerMapping"
                    disabled
                    readOnly
                    placeholder={
                      form.projectAllocated && form.projectAllocated !== "Internal / Bench"
                        ? "Auto-derived from project's customer"
                        : "—"
                    }
                    value={form.clientEngManagerMapping}
                    onChange={(v) => setField("clientEngManagerMapping", v)}
                    onBlur={() => blurField("clientEngManagerMapping")}
                    error={errors.clientEngManagerMapping}
                  />
                  {form.projectAllocated && form.clientEngManagerMapping && form.projectAllocated !== "Internal / Bench" ? (
                    <p className="text-[11px] text-muted-foreground">
                      Auto-mapped from {form.projectAllocated} (Customer Engagement Manager)
                    </p>
                  ) : null}
                </div>
              </FormSection>
            )}
          </div>

          <div className="mt-2 rounded-lg border border-border bg-muted/30 px-4 py-4">
            <p className="text-sm font-medium text-foreground">Login access</p>
            {/* <p className="mt-1 text-xs text-muted-foreground">
              Employee only keeps the person in the directory and takes their name off the login list. Employee and login puts the name back. Sign-in rules stay as they are until Microsoft 365.
            </p> */}
            <div className="mt-3   flex flex-col gap-2 sm:flex-row sm:gap-6">
              <label className="flex items-center gap-2 text-sm text-foreground">
                <input
                  type="radio"
                  name="createLogin"
                  checked={createLogin}
                  onChange={() => setCreateLogin(true)}
                />
                Employee and login
              </label>
              <label className="flex items-center gap-2 text-sm text-foreground">
                <input
                  type="radio"
                  name="createLogin"
                  checked={!createLogin}
                  onChange={() => setCreateLogin(false)}
                />
                Employee only
              </label>
            </div>
          </div>

          {/* footer */}
          <div className="flex items-center justify-end gap-2 border-t border-border bg-card px-6 py-4">
            <button
              type="button"
              onClick={onClose}
              className="rounded-md border border-input bg-card px-4 py-2 text-sm font-medium text-foreground hover:bg-accent transition-colors"
            >
              Cancel
            </button>
            <button
              type="submit"
              disabled={isSubmitting}
              className="rounded-md bg-primary px-4 py-2 text-sm font-medium text-primary-foreground hover:bg-primary/90 transition-all disabled:opacity-60 shadow-sm"
            >
              {isSubmitting
                ? mode === "create"
                  ? "Onboarding…"
                  : "Saving…"
                : mode === "create"
                  ? "Complete Onboarding"
                  : "Save Changes"}
            </button>
          </div>
        </form>
      </div>
    </div>
  );

  return typeof document !== "undefined" ? createPortal(panelContent, document.body) : panelContent;
}

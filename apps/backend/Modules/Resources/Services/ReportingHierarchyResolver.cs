using System.Text.RegularExpressions;
using FluentValidation;
using FluentValidation.Results;
using Microsoft.EntityFrameworkCore;
using PMS.API.Infrastructure.Persistence;
using PMS.API.Infrastructure.Persistence.Seeding;
using PMS.API.Modules.Resources.DTOs;
using PMS.API.Modules.Resources.Models;
using PMS.API.Shared.Constants;

namespace PMS.API.Modules.Resources.Services;

/// <summary>
/// Resolves eligible Reporting Managers from <c>master.mst_reporting_hierarchy</c>
/// following: Department → Designation → Sub-Department → Reporting Hierarchy.
/// </summary>
public static partial class ReportingHierarchyResolver
{
    private static readonly HashSet<string> InactiveDirectoryStatuses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Resigned",
        "Terminated",
        "Absconded",
    };

    [GeneratedRegex(@"\s+\([^)]+\)\s*$")]
    private static partial Regex TrailingParenRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex MultiSpaceRegex();

    public static async Task<IReadOnlyList<MstReportingHierarchy>> LoadActiveRulesAsync(
        AppDbContext db,
        CancellationToken ct = default)
    {
        try
        {
            var rows = await db.ReportingHierarchies
                .AsNoTracking()
                .Where(r => r.IsActive)
                .OrderBy(r => r.SortOrder)
                .ThenBy(r => r.TierRank)
                .ToListAsync(ct);
            if (rows.Count > 0) return rows;
        }
        catch
        {
            // Fall back to default rules if the table is not yet created (e.g., unit test fixtures).
        }

        return ReportingHierarchySeed.DefaultRules;
    }

    public static async Task<IReadOnlyList<ReportingHierarchyRuleDto>> GetRuleDtosAsync(
        AppDbContext db,
        CancellationToken ct = default)
    {
        var rules = await LoadActiveRulesAsync(db, ct);
        return rules
            .Select(r => new ReportingHierarchyRuleDto(
                r.Id,
                r.RoleKey,
                r.MatchType,
                r.DisplayName,
                r.TierRank,
                SplitRoles(r.AllowedManagerRoles),
                r.Scope,
                r.RequiresReportingManager,
                r.SortOrder))
            .ToList();
    }

    internal sealed class BulkContext
    {
        public required IReadOnlyList<MstReportingHierarchy> Rules { get; init; }
        public required Dictionary<string, MstReportingHierarchy> RulesByKey { get; init; }
        public required Dictionary<string, MstReportingHierarchy> DesignationRulesByKey { get; init; }
        public required Dictionary<Guid, string> OnFloorByDesig { get; init; }
        public required Dictionary<Guid, string?> OrgMapByDesig { get; init; }
        public required Dictionary<Guid, MstDepartment> DepartmentsById { get; init; }
        public required Dictionary<Guid, MstDesignation> DesignationsById { get; init; }
        public required Dictionary<Guid, List<MstDesignation>> ActiveDesignationsByDeptId { get; init; }
        public required List<Employee> Candidates { get; init; }
    }

    internal static async Task<BulkContext> BuildBulkContextAsync(
        AppDbContext db,
        CancellationToken ct = default)
    {
        var rules = await LoadActiveRulesAsync(db, ct);
        var rulesByKey = rules
            .Where(r => !string.Equals(r.MatchType, ReportingHierarchyMatchType.Designation, StringComparison.OrdinalIgnoreCase))
            .ToDictionary(
                r => NormalizeRoleKey(r.RoleKey),
                r => r,
                StringComparer.OrdinalIgnoreCase);
        var designationRulesByKey = rules
            .Where(r => string.Equals(r.MatchType, ReportingHierarchyMatchType.Designation, StringComparison.OrdinalIgnoreCase))
            .ToDictionary(
                r => NormalizeSubDeptKey(r.RoleKey),
                r => r,
                StringComparer.OrdinalIgnoreCase);

        var departmentsById = await db.Departments
            .AsNoTracking()
            .ToDictionaryAsync(d => d.Id, ct);
        var designations = await db.Designations
            .AsNoTracking()
            .Include(d => d.DefaultRole)
            .ToListAsync(ct);
        var designationsById = designations.ToDictionary(d => d.Id);
        var activeDesignationsByDeptId = designations
            .Where(d => d.IsActive && d.DepartmentId.HasValue)
            .GroupBy(d => d.DepartmentId!.Value)
            .ToDictionary(g => g.Key, g => g.ToList());

        var onFloorByDesig = await db.OnFloorRoles
            .AsNoTracking()
            .GroupBy(r => r.DesignationId)
            .ToDictionaryAsync(g => g.Key, g => g.First().Name, ct);

        var orgMapByDesig = await db.OrgRoleMaps
            .AsNoTracking()
            .Include(m => m.RbacRole)
            .GroupBy(m => m.DesignationId)
            .ToDictionaryAsync(g => g.Key, g => g.First().RbacRole?.Name, ct);

        var candidates = await db.Employees
            .AsNoTracking()
            .Include(e => e.Department)
            .Include(e => e.Designation)
                .ThenInclude(d => d!.DefaultRole)
            .Where(e => e.DeletedAtUtc == null)
            .OrderBy(e => e.FirstName)
            .ThenBy(e => e.LastName)
            .ThenBy(e => e.EmployeeCode)
            .ToListAsync(ct);

        return new BulkContext
        {
            Rules = rules,
            RulesByKey = rulesByKey,
            DesignationRulesByKey = designationRulesByKey,
            OnFloorByDesig = onFloorByDesig,
            OrgMapByDesig = orgMapByDesig,
            DepartmentsById = departmentsById,
            DesignationsById = designationsById,
            ActiveDesignationsByDeptId = activeDesignationsByDeptId,
            Candidates = candidates,
        };
    }

    public static async Task<ReportingManagerEligibilityDto> GetEligibilityAsync(
        AppDbContext db,
        Guid? departmentId,
        Guid? designationId,
        string? subDepartment,
        string? excludeEmployeeCode,
        Guid? excludeEmployeeId,
        CancellationToken ct = default)
    {
        if (!departmentId.HasValue || !designationId.HasValue)
        {
            return new ReportingManagerEligibilityDto(
                RequiresReportingManager: true,
                TargetRoleKey: string.Empty,
                TargetRoleDisplay: string.Empty,
                AllowedManagerRoles: [],
                Managers: [],
                EmptyReason: "Select Department and Designation to view eligible reporting managers.");
        }

        var ctx = await BuildBulkContextAsync(db, ct);
        return EvaluateEligibility(ctx, departmentId, designationId, subDepartment, excludeEmployeeCode, excludeEmployeeId);
    }

    internal static ReportingManagerEligibilityDto EvaluateEligibility(
        BulkContext ctx,
        Guid? departmentId,
        Guid? designationId,
        string? subDepartment,
        string? excludeEmployeeCode,
        Guid? excludeEmployeeId)
    {
        if (!departmentId.HasValue || !designationId.HasValue)
        {
            return new ReportingManagerEligibilityDto(
                RequiresReportingManager: true,
                TargetRoleKey: string.Empty,
                TargetRoleDisplay: string.Empty,
                AllowedManagerRoles: [],
                Managers: [],
                EmptyReason: "Select Department and Designation to view eligible reporting managers.");
        }

        if (!ctx.DepartmentsById.TryGetValue(departmentId.Value, out var dept)
            || !ctx.DesignationsById.TryGetValue(designationId.Value, out var desig))
        {
            return new ReportingManagerEligibilityDto(
                RequiresReportingManager: true,
                TargetRoleKey: string.Empty,
                TargetRoleDisplay: string.Empty,
                AllowedManagerRoles: [],
                Managers: [],
                EmptyReason: "Selected Department or Designation was not found.");
        }

        var targetRoleKey = ResolveRoleKey(
            desig.Id,
            desig.Name,
            dept.Name,
            ctx.OnFloorByDesig.GetValueOrDefault(desig.Id),
            ctx.OrgMapByDesig.GetValueOrDefault(desig.Id) ?? desig.DefaultRole?.Name);

        var rule = ctx.DesignationRulesByKey.TryGetValue(NormalizeSubDeptKey(desig.Name), out var desigRule)
            ? desigRule
            : FindRule(ctx.RulesByKey, targetRoleKey);
        if (!rule.RequiresReportingManager)
        {
            return new ReportingManagerEligibilityDto(
                RequiresReportingManager: false,
                TargetRoleKey: rule.RoleKey,
                TargetRoleDisplay: rule.DisplayName,
                AllowedManagerRoles: [],
                Managers: [],
                EmptyReason: null);
        }

        var allowedRoles = SplitRoles(rule.AllowedManagerRoles);
        var allowedSet = new HashSet<string>(
            allowedRoles.Select(NormalizeRoleKey),
            StringComparer.OrdinalIgnoreCase);

        var isTargetIntern = string.Equals(desig.Name.Trim(), "Intern", StringComparison.OrdinalIgnoreCase);

        // If a Team Member / Intern belongs to a functional/support department that has no
        // Team Leader / Manager / Sr. Manager / HOD designations in its catalog (e.g. HR, Accounts,
        // IT Administration, R&D), allow senior-level employees in that department (and Core Team for non-Interns).
        var allowFunctionalSeniors = false;
        if (!string.Equals(rule.MatchType, ReportingHierarchyMatchType.Designation, StringComparison.OrdinalIgnoreCase)
            && string.Equals(NormalizeRoleKey(rule.RoleKey), "team member", StringComparison.OrdinalIgnoreCase))
        {
            var deptDesignations = ctx.ActiveDesignationsByDeptId.GetValueOrDefault(departmentId.Value) ?? [];

            var deptHasManagementTier = deptDesignations.Any(d =>
            {
                var rk = ResolveRoleKey(
                    d.Id,
                    d.Name,
                    dept.Name,
                    ctx.OnFloorByDesig.GetValueOrDefault(d.Id),
                    ctx.OrgMapByDesig.GetValueOrDefault(d.Id) ?? d.DefaultRole?.Name);
                return allowedSet.Contains(NormalizeRoleKey(rk));
            });

            allowFunctionalSeniors = !deptHasManagementTier;
        }

        var effectiveTargetSubDept = !string.IsNullOrWhiteSpace(subDepartment)
            ? subDepartment
            : desig.SubDepartment;

        var excludedCode = excludeEmployeeCode?.Trim();
        var eligible = new List<MetaOptionDto>();

        foreach (var candidate in ctx.Candidates)
        {
            if (excludeEmployeeId.HasValue && candidate.Id == excludeEmployeeId.Value)
                continue;
            if (!string.IsNullOrWhiteSpace(excludedCode)
                && string.Equals(candidate.EmployeeCode.Trim(), excludedCode, StringComparison.OrdinalIgnoreCase))
                continue;
            if (!string.IsNullOrWhiteSpace(candidate.Status)
                && InactiveDirectoryStatuses.Contains(candidate.Status.Trim()))
                continue;
            if (string.Equals(candidate.Designation?.Name?.Trim(), "Intern", StringComparison.OrdinalIgnoreCase))
                continue;

            var candRoleKey = ResolveRoleKey(
                candidate.DesignationId,
                candidate.Designation?.Name,
                candidate.Department?.Name,
                candidate.DesignationId.HasValue
                    ? ctx.OnFloorByDesig.GetValueOrDefault(candidate.DesignationId.Value)
                    : null,
                (candidate.DesignationId.HasValue
                    ? ctx.OrgMapByDesig.GetValueOrDefault(candidate.DesignationId.Value)
                    : null)
                ?? candidate.Designation?.DefaultRole?.Name
                ?? candidate.Role);

            var normCandRole = NormalizeRoleKey(candRoleKey);
            var isCoreLeader = string.Equals(normCandRole, "leader", StringComparison.OrdinalIgnoreCase);

            bool roleAndScopeAllowed;
            if (allowFunctionalSeniors)
            {
                var isSameDeptSenior = candidate.DepartmentId == departmentId.Value
                    && IsSeniorFunctionalDesignation(candidate.Designation?.Name, candRoleKey)
                    && SubDepartmentMatches(
                        effectiveTargetSubDept,
                        dept.Name,
                        candidate.SubDepartment,
                        candidate.Designation?.SubDepartment,
                        candidate.Department?.Name);
                roleAndScopeAllowed = isSameDeptSenior || (!isTargetIntern && isCoreLeader);
            }
            else
            {
                if (!allowedSet.Contains(normCandRole))
                    continue;

                if (rule.Scope == ReportingHierarchyScope.DepartmentOrCore
                    && candidate.DepartmentId == departmentId.Value
                    && (normCandRole is "hr" or "accounts" or "it admin")
                    && !IsSeniorFunctionalDesignation(candidate.Designation?.Name, candRoleKey))
                {
                    continue;
                }

                roleAndScopeAllowed = rule.Scope switch
                {
                    ReportingHierarchyScope.CrossDepartment => true,
                    ReportingHierarchyScope.DepartmentOrCore =>
                        isCoreLeader
                        || (candidate.DepartmentId == departmentId.Value
                            && SubDepartmentMatches(
                                effectiveTargetSubDept,
                                dept.Name,
                                candidate.SubDepartment,
                                candidate.Designation?.SubDepartment,
                                candidate.Department?.Name)),
                    _ => candidate.DepartmentId == departmentId.Value
                         && SubDepartmentMatches(
                             effectiveTargetSubDept,
                             dept.Name,
                             candidate.SubDepartment,
                             candidate.Designation?.SubDepartment,
                             candidate.Department?.Name),
                };
            }

            if (!roleAndScopeAllowed)
                continue;

            var candRule = FindRule(ctx.RulesByKey, candRoleKey);
            var fullName = $"{candidate.FirstName} {candidate.LastName}".Trim();
            eligible.Add(new MetaOptionDto(
                candidate.Id,
                candidate.EmployeeCode,
                $"{fullName} ({candidate.EmployeeCode})",
                candidate.DepartmentId,
                candidate.DesignationId,
                candidate.SubDepartment,
                candRule.RoleKey,
                candRule.DisplayName));
        }

        string? emptyReason = null;
        if (eligible.Count == 0 && rule.RequiresReportingManager)
        {
            var expectedLabels = allowedRoles
                .Select(r => FindRule(ctx.RulesByKey, r).DisplayName)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            var expectedText = expectedLabels.Length > 0
                ? string.Join(" / ", expectedLabels)
                : "senior-level manager";

            var scopeDetail = rule.Scope == ReportingHierarchyScope.CrossDepartment
                ? string.Empty
                : IsEmptyOrAllSubDepts(effectiveTargetSubDept, dept.Name)
                    ? $" in {dept.Name}"
                    : $" in {dept.Name} ({FormatSubDept(effectiveTargetSubDept)})";

            emptyReason = $"No eligible reporting manager ({expectedText}) exists{scopeDetail}.";
        }

        return new ReportingManagerEligibilityDto(
            RequiresReportingManager: rule.RequiresReportingManager,
            TargetRoleKey: rule.RoleKey,
            TargetRoleDisplay: rule.DisplayName,
            AllowedManagerRoles: allowedRoles,
            Managers: eligible,
            EmptyReason: emptyReason);
    }

    public static async Task<string?> CheckAssignmentErrorAsync(
        AppDbContext db,
        Guid? departmentId,
        Guid? designationId,
        string? subDepartment,
        Guid? reportingManagerId,
        Guid? excludeEmployeeId,
        CancellationToken ct = default)
    {
        if (!reportingManagerId.HasValue)
            return null;

        if (excludeEmployeeId.HasValue && reportingManagerId.Value == excludeEmployeeId.Value)
            return "An employee cannot report to themselves.";

        if (!departmentId.HasValue || !designationId.HasValue)
            return null;

        var eligibility = await GetEligibilityAsync(
            db,
            departmentId,
            designationId,
            subDepartment,
            excludeEmployeeCode: null,
            excludeEmployeeId: excludeEmployeeId,
            ct);

        if (!eligibility.RequiresReportingManager)
            return $"{eligibility.TargetRoleDisplay} designations do not require a Reporting Manager.";

        if (eligibility.Managers.Any(m => m.Id == reportingManagerId.Value))
            return null;

        return !string.IsNullOrWhiteSpace(eligibility.EmptyReason)
            ? eligibility.EmptyReason
            : $"Selected reporting manager is not eligible for {eligibility.TargetRoleDisplay}.";
    }

    private static bool IsSeniorFunctionalDesignation(string? designationName, string roleKey)
    {
        var normRole = NormalizeRoleKey(roleKey);
        if (normRole is "leader" or "head of department" or "sr. manager" or "manager" or "project manager" or "team leader")
            return true;

        var name = (designationName ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(name)) return false;
        if (name.Equals("Intern", StringComparison.OrdinalIgnoreCase)) return false;

        return name.Contains("Head", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Senior", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Lead", StringComparison.OrdinalIgnoreCase)
            || name.Equals("IT Admin", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Principal", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Director", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Manager", StringComparison.OrdinalIgnoreCase);
    }

    public static async Task ValidateAssignmentAsync(
        AppDbContext db,
        Guid? departmentId,
        Guid? designationId,
        string? subDepartment,
        Guid? reportingManagerId,
        Guid? excludeEmployeeId,
        CancellationToken ct = default)
    {
        var error = await CheckAssignmentErrorAsync(
            db,
            departmentId,
            designationId,
            subDepartment,
            reportingManagerId,
            excludeEmployeeId,
            ct);
        if (!string.IsNullOrWhiteSpace(error))
        {
            throw new ValidationException([new ValidationFailure("reportingManagerId", error)]);
        }
    }

    public static string ResolveRoleKey(
        Guid? designationId,
        string? designationName,
        string? departmentName,
        string? onFloorRoleName,
        string? rbacRoleName)
    {
        if (!string.IsNullOrWhiteSpace(onFloorRoleName))
        {
            return CanonicalizeRoleKey(onFloorRoleName);
        }

        if (!string.IsNullOrWhiteSpace(departmentName)
            && !string.IsNullOrWhiteSpace(designationName)
            && OrgRoleMatrix.TryFind(departmentName, designationName, out var row))
        {
            return CanonicalizeRoleKey(row.OnFloorRole);
        }

        if (string.Equals(departmentName?.Trim(), "Core", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(designationName?.Trim(), "Intern", StringComparison.OrdinalIgnoreCase))
        {
            return "Leader";
        }

        var rbac = (rbacRoleName ?? string.Empty).Trim();
        if (!string.IsNullOrWhiteSpace(rbac))
        {
            if (rbac.Equals("CEO", StringComparison.OrdinalIgnoreCase)
                || rbac.Equals("COO", StringComparison.OrdinalIgnoreCase)
                || rbac.Equals("CTO", StringComparison.OrdinalIgnoreCase))
                return "Leader";
            if (rbac.EndsWith("HOD", StringComparison.OrdinalIgnoreCase)
                || rbac.Contains("Head Of Department", StringComparison.OrdinalIgnoreCase))
                return "Head Of Department";
            if (rbac.Contains("Senior Manager", StringComparison.OrdinalIgnoreCase)
                || rbac.Contains("Sr. Manager", StringComparison.OrdinalIgnoreCase))
                return "Sr. Manager";
            if (rbac.Contains("Project Manager", StringComparison.OrdinalIgnoreCase))
                return "Project Manager";
            if (rbac.EndsWith("Manager", StringComparison.OrdinalIgnoreCase)
                && !rbac.Equals("EngagementManager", StringComparison.OrdinalIgnoreCase))
                return "Manager";
            if (rbac.Contains("Team Leader", StringComparison.OrdinalIgnoreCase))
                return "Team Leader";
            if (rbac.Equals("Accounts", StringComparison.OrdinalIgnoreCase))
                return "Accounts";
            if (rbac.Equals("HR", StringComparison.OrdinalIgnoreCase))
                return "HR";
            if (rbac.Equals("IT Admin", StringComparison.OrdinalIgnoreCase))
                return "IT Admin";
        }

        return "Team Member";
    }

    private static string CanonicalizeRoleKey(string raw)
    {
        var cleaned = TrailingParenRegex().Replace(MultiSpaceRegex().Replace(raw.Trim(), " "), string.Empty).Trim();
        return cleaned.ToLowerInvariant() switch
        {
            "leader" => "Leader",
            "head of department" or "hod" => "Head Of Department",
            "sr. manager" or "senior manager" or "senior project manager" => "Sr. Manager",
            "project manager" => "Project Manager",
            "manager" => "Manager",
            "team leader" => "Team Leader",
            "team member" => "Team Member",
            "accounts" => "Accounts",
            "hr" => "HR",
            "it admin" => "IT Admin",
            _ => cleaned,
        };
    }

    private static string NormalizeRoleKey(string? raw) =>
        string.IsNullOrWhiteSpace(raw) ? string.Empty : CanonicalizeRoleKey(raw).ToLowerInvariant();

    private static MstReportingHierarchy FindRule(
        IReadOnlyDictionary<string, MstReportingHierarchy> rulesByKey,
        string roleKey)
    {
        var normalized = NormalizeRoleKey(roleKey);
        if (rulesByKey.TryGetValue(normalized, out var match))
            return match;
        if (rulesByKey.TryGetValue("team member", out var fallback))
            return fallback;
        return ReportingHierarchySeed.DefaultRules.First(r => r.RoleKey == "Team Member");
    }

    private static IReadOnlyList<string> SplitRoles(string? csv) =>
        (csv ?? string.Empty)
            .Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .ToArray();

    private static string FormatSubDept(string? value)
    {
        var trimmed = MultiSpaceRegex().Replace((value ?? string.Empty).Trim(), " ");
        if (string.IsNullOrWhiteSpace(trimmed) || trimmed is "-" or "—")
            return trimmed;
        return trimmed.Replace(" Dept.", " Department", StringComparison.Ordinal);
    }

    private static string NormalizeSubDeptKey(string? value) =>
        FormatSubDept(value).ToLowerInvariant();

    private static bool IsEmptyOrAllSubDepts(string? subDept, string? deptName)
    {
        var norm = NormalizeSubDeptKey(subDept);
        if (string.IsNullOrWhiteSpace(norm) || norm is "-" or "—" or "across all sub departments")
            return true;
        var deptNorm = NormalizeSubDeptKey(deptName);
        return !string.IsNullOrWhiteSpace(deptNorm) && string.Equals(norm, deptNorm, StringComparison.Ordinal);
    }

    private static bool SubDepartmentMatches(
        string? targetSubDept,
        string? targetDeptName,
        string? candidateEmpSubDept,
        string? candidateDesigSubDept,
        string? candidateDeptName)
    {
        if (IsEmptyOrAllSubDepts(targetSubDept, targetDeptName))
            return true;

        var effectiveMgrSub = !string.IsNullOrWhiteSpace(candidateEmpSubDept)
            ? candidateEmpSubDept
            : candidateDesigSubDept;

        if (IsEmptyOrAllSubDepts(effectiveMgrSub, candidateDeptName))
            return true;

        var targetNorm = NormalizeSubDeptKey(targetSubDept);
        var tokens = effectiveMgrSub!
            .Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(NormalizeSubDeptKey);

        return tokens.Any(t => string.Equals(t, targetNorm, StringComparison.Ordinal));
    }
}


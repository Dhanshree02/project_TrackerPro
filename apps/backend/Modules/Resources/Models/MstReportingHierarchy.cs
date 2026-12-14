using PMS.API.Shared.Common.Models;

namespace PMS.API.Modules.Resources.Models;

/// <summary>
/// Configurable reporting hierarchy rule keyed by On-Floor Role (e.g. Manager, Sr. Manager, Head Of Department, Leader).
/// Controls which senior roles are eligible Reporting Managers, scope matching, and whether a Reporting Manager is required.
/// </summary>
public class MstReportingHierarchy : BaseEntity
{
    public string RoleKey { get; set; } = string.Empty;

    /// <summary>Role (On-Floor Role) | Designation (specific designation override).</summary>
    public string MatchType { get; set; } = ReportingHierarchyMatchType.Role;

    public string DisplayName { get; set; } = string.Empty;

    public int TierRank { get; set; }

    /// <summary>Comma-separated list of eligible manager <see cref="RoleKey"/> values.</summary>
    public string AllowedManagerRoles { get; set; } = string.Empty;

    /// <summary>CrossDepartment | DepartmentAndSubDepartment | DepartmentOrCore.</summary>
    public string Scope { get; set; } = ReportingHierarchyScope.DepartmentAndSubDepartment;

    public bool RequiresReportingManager { get; set; } = true;

    public int SortOrder { get; set; }

    public bool IsActive { get; set; } = true;
}

public static class ReportingHierarchyScope
{
    public const string CrossDepartment = "CrossDepartment";
    public const string DepartmentAndSubDepartment = "DepartmentAndSubDepartment";
    public const string DepartmentOrCore = "DepartmentOrCore";
}

public static class ReportingHierarchyMatchType
{
    public const string Role = "Role";
    public const string Designation = "Designation";
}


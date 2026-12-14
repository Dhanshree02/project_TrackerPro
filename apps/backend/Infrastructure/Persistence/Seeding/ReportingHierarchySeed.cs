using Microsoft.EntityFrameworkCore;
using PMS.API.Modules.Resources.Models;

namespace PMS.API.Infrastructure.Persistence.Seeding;

/// <summary>
/// Idempotently creates and seeds <c>master.mst_reporting_hierarchy</c>.
/// Administrators can customize rows in the database without changing code.
/// </summary>
public static class ReportingHierarchySeed
{
    public static IReadOnlyList<MstReportingHierarchy> DefaultRules =>
    [
        new()
        {
            RoleKey = "Leader",
            DisplayName = "Core Team",
            TierRank = 6,
            AllowedManagerRoles = "",
            Scope = ReportingHierarchyScope.CrossDepartment,
            RequiresReportingManager = false,
            SortOrder = 1,
            IsActive = true,
        },
        new()
        {
            RoleKey = "Head Of Department",
            DisplayName = "HOD",
            TierRank = 5,
            AllowedManagerRoles = "Leader",
            Scope = ReportingHierarchyScope.CrossDepartment,
            RequiresReportingManager = true,
            SortOrder = 2,
            IsActive = true,
        },
        new()
        {
            RoleKey = "Sr. Manager",
            DisplayName = "Senior Project Manager",
            TierRank = 4,
            AllowedManagerRoles = "Head Of Department",
            Scope = ReportingHierarchyScope.DepartmentAndSubDepartment,
            RequiresReportingManager = true,
            SortOrder = 3,
            IsActive = true,
        },
        new()
        {
            RoleKey = "Manager",
            DisplayName = "Manager",
            TierRank = 3,
            AllowedManagerRoles = "Sr. Manager",
            Scope = ReportingHierarchyScope.DepartmentAndSubDepartment,
            RequiresReportingManager = true,
            SortOrder = 4,
            IsActive = true,
        },
        new()
        {
            RoleKey = "Project Manager",
            DisplayName = "Project Manager",
            TierRank = 3,
            AllowedManagerRoles = "Sr. Manager",
            Scope = ReportingHierarchyScope.DepartmentAndSubDepartment,
            RequiresReportingManager = true,
            SortOrder = 5,
            IsActive = true,
        },
        new()
        {
            RoleKey = "Team Leader",
            DisplayName = "Team Leader",
            TierRank = 2,
            AllowedManagerRoles = "Manager,Project Manager,Sr. Manager,Head Of Department",
            Scope = ReportingHierarchyScope.DepartmentAndSubDepartment,
            RequiresReportingManager = true,
            SortOrder = 6,
            IsActive = true,
        },
        new()
        {
            RoleKey = "Team Member",
            DisplayName = "Team Member",
            TierRank = 1,
            AllowedManagerRoles = "Team Leader,Manager,Project Manager,Sr. Manager,Head Of Department",
            Scope = ReportingHierarchyScope.DepartmentAndSubDepartment,
            RequiresReportingManager = true,
            SortOrder = 7,
            IsActive = true,
        },
        new()
        {
            RoleKey = "Accounts",
            DisplayName = "Accounts",
            TierRank = 1,
            AllowedManagerRoles = "Accounts,Leader,Head Of Department,Sr. Manager,Manager,Project Manager",
            Scope = ReportingHierarchyScope.DepartmentOrCore,
            RequiresReportingManager = true,
            SortOrder = 8,
            IsActive = true,
        },
        new()
        {
            RoleKey = "HR",
            DisplayName = "HR",
            TierRank = 1,
            AllowedManagerRoles = "HR,Leader,Head Of Department,Sr. Manager,Manager,Project Manager",
            Scope = ReportingHierarchyScope.DepartmentOrCore,
            RequiresReportingManager = true,
            SortOrder = 9,
            IsActive = true,
        },
        new()
        {
            RoleKey = "IT Admin",
            DisplayName = "IT Admin",
            TierRank = 1,
            AllowedManagerRoles = "IT Admin,Leader,Head Of Department,Sr. Manager,Manager,Project Manager",
            Scope = ReportingHierarchyScope.DepartmentOrCore,
            RequiresReportingManager = true,
            SortOrder = 10,
            IsActive = true,
        },
        // Designation-level Core reporting rules (report directly to Core Team / Leader)
        new()
        {
            RoleKey = "HR Head",
            MatchType = ReportingHierarchyMatchType.Designation,
            DisplayName = "HR Head",
            TierRank = 5,
            AllowedManagerRoles = "Leader",
            Scope = ReportingHierarchyScope.CrossDepartment,
            RequiresReportingManager = true,
            SortOrder = 11,
            IsActive = true,
        },
        new()
        {
            RoleKey = "Director - Product Sales",
            MatchType = ReportingHierarchyMatchType.Designation,
            DisplayName = "Director - Product Sales",
            TierRank = 5,
            AllowedManagerRoles = "Leader",
            Scope = ReportingHierarchyScope.CrossDepartment,
            RequiresReportingManager = true,
            SortOrder = 12,
            IsActive = true,
        },
        new()
        {
            RoleKey = "Senior PMO - II",
            MatchType = ReportingHierarchyMatchType.Designation,
            DisplayName = "Senior PMO - II",
            TierRank = 5,
            AllowedManagerRoles = "Leader",
            Scope = ReportingHierarchyScope.CrossDepartment,
            RequiresReportingManager = true,
            SortOrder = 13,
            IsActive = true,
        },
        new()
        {
            RoleKey = "Senior Delivery Account Manager - II",
            MatchType = ReportingHierarchyMatchType.Designation,
            DisplayName = "Senior Delivery Account Manager - II",
            TierRank = 5,
            AllowedManagerRoles = "Leader",
            Scope = ReportingHierarchyScope.CrossDepartment,
            RequiresReportingManager = true,
            SortOrder = 14,
            IsActive = true,
        },
        new()
        {
            RoleKey = "Delivery Account Manager - II",
            MatchType = ReportingHierarchyMatchType.Designation,
            DisplayName = "Delivery Account Manager - II",
            TierRank = 5,
            AllowedManagerRoles = "Leader",
            Scope = ReportingHierarchyScope.CrossDepartment,
            RequiresReportingManager = true,
            SortOrder = 15,
            IsActive = true,
        },
    ];

    public static async Task EnsureSchemaAsync(AppDbContext db, CancellationToken ct = default)
    {
        var table = db.TableName<MstReportingHierarchy>();
        await db.Database.ExecuteSqlRawAsync(
            $"""
            CREATE TABLE IF NOT EXISTS {table} (
                "Id" uuid NOT NULL,
                "RoleKey" character varying(80) NOT NULL,
                "MatchType" character varying(30) NOT NULL DEFAULT 'Role',
                "DisplayName" character varying(120) NOT NULL,
                "TierRank" integer NOT NULL,
                "AllowedManagerRoles" character varying(500) NOT NULL DEFAULT '',
                "Scope" character varying(60) NOT NULL DEFAULT 'DepartmentAndSubDepartment',
                "RequiresReportingManager" boolean NOT NULL DEFAULT true,
                "SortOrder" integer NOT NULL DEFAULT 0,
                "IsActive" boolean NOT NULL DEFAULT true,
                "CreatedAtUtc" timestamp with time zone NOT NULL DEFAULT now(),
                "UpdatedAtUtc" timestamp with time zone,
                "CreatedBy" uuid,
                "UpdatedBy" uuid,
                "DeletedAtUtc" timestamp with time zone,
                CONSTRAINT "PK_mst_reporting_hierarchy" PRIMARY KEY ("Id")
            );
            """,
            ct);
        await db.Database.ExecuteSqlRawAsync(
            $"""ALTER TABLE {table} ADD COLUMN IF NOT EXISTS "MatchType" character varying(30) NOT NULL DEFAULT 'Role';""",
            ct);
        await db.Database.ExecuteSqlRawAsync(
            $"""
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_mst_reporting_hierarchy_RoleKey"
                ON {table} ("RoleKey")
                WHERE "DeletedAtUtc" IS NULL;
            """,
            ct);
    }

    public static async Task EnsureAsync(AppDbContext db, CancellationToken ct = default)
    {
        var existing = await db.ReportingHierarchies
            .IgnoreQueryFilters()
            .ToListAsync(ct);

        var leaderRow = existing.FirstOrDefault(r =>
            r.RoleKey.Equals("Leader", StringComparison.OrdinalIgnoreCase)
            && r.DeletedAtUtc == null);
        if (leaderRow is not null && !string.IsNullOrEmpty(leaderRow.AllowedManagerRoles))
        {
            leaderRow.AllowedManagerRoles = string.Empty;
        }

        var accountsRow = existing.FirstOrDefault(r =>
            r.RoleKey.Equals("Accounts", StringComparison.OrdinalIgnoreCase)
            && r.DeletedAtUtc == null);
        if (accountsRow is not null && !accountsRow.AllowedManagerRoles.Contains("Accounts", StringComparison.OrdinalIgnoreCase))
        {
            accountsRow.AllowedManagerRoles = "Accounts,Leader,Head Of Department,Sr. Manager,Manager,Project Manager";
        }

        var known = new HashSet<string>(existing.Select(r => r.RoleKey), StringComparer.OrdinalIgnoreCase);
        var toAdd = DefaultRules
            .Where(r => !known.Contains(r.RoleKey))
            .Select(r => new MstReportingHierarchy
            {
                RoleKey = r.RoleKey,
                MatchType = r.MatchType,
                DisplayName = r.DisplayName,
                TierRank = r.TierRank,
                AllowedManagerRoles = r.AllowedManagerRoles,
                Scope = r.Scope,
                RequiresReportingManager = r.RequiresReportingManager,
                SortOrder = r.SortOrder,
                IsActive = r.IsActive,
            })
            .ToList();

        if (toAdd.Count > 0)
            db.ReportingHierarchies.AddRange(toAdd);

        if (toAdd.Count > 0 || db.ChangeTracker.HasChanges())
            await db.SaveChangesAsync(ct);
    }
}


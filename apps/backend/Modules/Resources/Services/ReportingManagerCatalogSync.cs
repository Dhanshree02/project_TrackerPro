using Microsoft.EntityFrameworkCore;
using PMS.API.Infrastructure.Persistence;
using PMS.API.Modules.Resources.Models;

namespace PMS.API.Modules.Resources.Services;

/// <summary>
/// Keeps <c>master.mst_reporting_managers</c> synchronized with employees that serve as
/// Reporting Managers so filters can populate exclusively from the reporting manager master table.
/// </summary>
public static class ReportingManagerCatalogSync
{
    public static async Task<int> SyncFromAssignedEmployeesAsync(
        AppDbContext db,
        CancellationToken ct = default)
    {
        var managerIds = await db.Employees
            .AsNoTracking()
            .Where(e => e.DeletedAtUtc == null && e.ReportingManagerId != null)
            .Select(e => e.ReportingManagerId!.Value)
            .Distinct()
            .ToListAsync(ct);

        if (managerIds.Count == 0)
        {
            return 0;
        }

        var managers = await db.Employees
            .AsNoTracking()
            .Include(e => e.Designation)
            .Where(e => e.DeletedAtUtc == null && managerIds.Contains(e.Id))
            .OrderBy(e => e.FirstName)
            .ThenBy(e => e.LastName)
            .ToListAsync(ct);

        var existingRows = await db.ReportingManagers
            .IgnoreQueryFilters()
            .ToListAsync(ct);

        var byEmployeeId = existingRows
            .Where(r => r.EmployeeId.HasValue)
            .GroupBy(r => r.EmployeeId!.Value)
            .ToDictionary(g => g.Key, g => g.First());

        var usedCodes = new HashSet<string>(
            existingRows.Select(r => r.Code),
            StringComparer.OrdinalIgnoreCase);

        var changed = 0;

        foreach (var emp in managers)
        {
            var fullName = BuildDisplayName(emp.FirstName, emp.LastName, emp.EmployeeCode);
            var designation = emp.Designation?.Name ?? emp.Role;
            var email = string.IsNullOrWhiteSpace(emp.WorkEmail) ? null : emp.WorkEmail.Trim();

            if (byEmployeeId.TryGetValue(emp.Id, out var existing))
            {
                var updated = false;
                if (existing.DeletedAtUtc != null)
                {
                    existing.DeletedAtUtc = null;
                    updated = true;
                }
                if (!existing.IsActive)
                {
                    existing.IsActive = true;
                    updated = true;
                }
                if (!string.Equals(existing.Name, fullName, StringComparison.Ordinal))
                {
                    existing.Name = fullName;
                    updated = true;
                }
                if (!string.Equals(existing.Designation, designation, StringComparison.Ordinal))
                {
                    existing.Designation = designation;
                    updated = true;
                }
                if (!string.Equals(existing.Email, email, StringComparison.Ordinal))
                {
                    existing.Email = email;
                    updated = true;
                }
                if (updated)
                {
                    existing.UpdatedAtUtc = DateTime.UtcNow;
                    changed++;
                }
                continue;
            }

            var code = AllocateUniqueCode(emp.EmployeeCode, emp.Id, usedCodes);
            usedCodes.Add(code);

            db.ReportingManagers.Add(new MstReportingManager
            {
                Id = Guid.NewGuid(),
                Code = code,
                Name = fullName,
                Designation = designation,
                Email = email,
                EmployeeId = emp.Id,
                IsActive = true,
                SortOrder = 0,
            });
            changed++;
        }

        if (changed > 0)
        {
            await db.SaveChangesAsync(ct);
        }

        return changed;
    }

    public static async Task EnsureEntryForEmployeeAsync(
        AppDbContext db,
        Guid? reportingManagerEmployeeId,
        CancellationToken ct = default)
    {
        if (!reportingManagerEmployeeId.HasValue || reportingManagerEmployeeId.Value == Guid.Empty)
        {
            return;
        }

        var existing = await db.ReportingManagers
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(r => r.EmployeeId == reportingManagerEmployeeId.Value, ct);

        var emp = await db.Employees
            .AsNoTracking()
            .Include(e => e.Designation)
            .FirstOrDefaultAsync(e => e.Id == reportingManagerEmployeeId.Value && e.DeletedAtUtc == null, ct);

        if (emp is null)
        {
            return;
        }

        var fullName = BuildDisplayName(emp.FirstName, emp.LastName, emp.EmployeeCode);
        var designation = emp.Designation?.Name ?? emp.Role;
        var email = string.IsNullOrWhiteSpace(emp.WorkEmail) ? null : emp.WorkEmail.Trim();

        if (existing is not null)
        {
            existing.DeletedAtUtc = null;
            existing.IsActive = true;
            existing.Name = fullName;
            existing.Designation = designation;
            existing.Email = email;
            existing.UpdatedAtUtc = DateTime.UtcNow;
            return;
        }

        var existingCodes = await db.ReportingManagers
            .IgnoreQueryFilters()
            .Select(r => r.Code)
            .ToListAsync(ct);

        var usedCodes = new HashSet<string>(existingCodes, StringComparer.OrdinalIgnoreCase);
        var code = AllocateUniqueCode(emp.EmployeeCode, emp.Id, usedCodes);

        db.ReportingManagers.Add(new MstReportingManager
        {
            Id = Guid.NewGuid(),
            Code = code,
            Name = fullName,
            Designation = designation,
            Email = email,
            EmployeeId = emp.Id,
            IsActive = true,
            SortOrder = 0,
        });
    }

    internal static string BuildDisplayName(string? firstName, string? lastName, string? fallbackCode)
    {
        var combined = $"{firstName} {lastName}".Trim();
        return string.IsNullOrWhiteSpace(combined) ? (fallbackCode?.Trim() ?? "Reporting Manager") : combined;
    }

    internal static string AllocateUniqueCode(
        string? employeeCode,
        Guid employeeId,
        IReadOnlySet<string> usedCodes)
    {
        var baseCode = !string.IsNullOrWhiteSpace(employeeCode)
            ? employeeCode.Trim()
            : $"RM_{employeeId.ToString("N")[..8].ToUpperInvariant()}";

        if (baseCode.Length > 80)
        {
            baseCode = baseCode[..80];
        }

        if (!usedCodes.Contains(baseCode))
        {
            return baseCode;
        }

        var index = 2;
        while (true)
        {
            var suffix = $"_{index}";
            var prefix = baseCode.Length + suffix.Length > 80
                ? baseCode[..(80 - suffix.Length)]
                : baseCode;
            var candidate = prefix + suffix;
            if (!usedCodes.Contains(candidate))
            {
                return candidate;
            }
            index++;
        }
    }
}


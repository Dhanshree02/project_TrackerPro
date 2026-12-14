using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PMS.API.Infrastructure.Authorization;
using PMS.API.Infrastructure.Persistence;
using PMS.API.Modules.ActionCentre.DTOs;
using PMS.API.Modules.ActionCentre.Models;
using PMS.API.Modules.ActionCentre.Services;
using PMS.API.Modules.Audit.Services;
using PMS.API.Modules.Projects.DTOs;
using PMS.API.Modules.Projects.Models;
using PMS.API.Modules.Resources.Models;
using PMS.API.Modules.Sla.DTOs;
using PMS.API.Modules.Sla.Models;
using PMS.API.Modules.Sla.Services;
using PMS.API.Shared.Exceptions;

namespace PMS.API.Modules.Projects.Services;

public sealed class ProjectTeamMemberService(
    AppDbContext db,
    ICurrentUserService currentUser,
    ISlaTrackingService slaTrackingService,
    ISlaRecipientResolver recipientResolver,
    IActionNotificationService notificationService,
    ILogger<ProjectTeamMemberService> logger,
    IModuleActivityLogService? activityLogs = null) : IProjectTeamMemberService
{
    public async Task<IReadOnlyList<ProjectTeamMemberDto>> ListAsync(
        Guid projectId,
        bool shadowTeam = false,
        CancellationToken ct = default)
    {
        await EnsureProjectExistsAsync(projectId, ct);

        var rows = await db.ProjectTeamMembers
            .AsNoTracking()
            .Include(m => m.Employee)
            .Include(m => m.Department)
            .Where(m => m.ProjectId == projectId && (shadowTeam
                ? m.MemberRole == ProjectMemberRoles.ShadowTeam
                : m.MemberRole != ProjectMemberRoles.ShadowTeam))
            .ToListAsync(ct);

        return rows
            .OrderBy(TeamDisplayRank)
            .ThenBy(m => m.Employee?.FirstName)
            .ThenBy(m => m.Employee?.LastName)
            .Select(MapToDto)
            .ToList();
    }

    public async Task<ProjectTeamMemberDto?> GetByIdAsync(Guid projectId, Guid memberId, CancellationToken ct = default)
    {
        var row = await db.ProjectTeamMembers
            .AsNoTracking()
            .Include(m => m.Employee)
            .Include(m => m.Department)
            .FirstOrDefaultAsync(m => m.ProjectId == projectId && m.Id == memberId, ct);

        return row is null ? null : MapToDto(row);
    }

    public async Task<IReadOnlyList<ProjectTeamCandidateDto>> SearchCandidatesAsync(
        Guid projectId,
        string? search,
        int limit = 50,
        bool internsOnly = false,
        CancellationToken ct = default)
    {
        await EnsureProjectExistsAsync(projectId, ct);

        // One person has one membership on a project, including manager rows.
        var assignedEmployeeIds = await db.ProjectTeamMembers
            .Where(m => m.ProjectId == projectId)
            .Select(m => m.EmployeeId)
            .ToListAsync(ct);

        var take = Math.Clamp(limit, 1, 100);
        var query = db.Employees
            .AsNoTracking()
            .Include(e => e.Department)
            .Include(e => e.Designation)
            // Include Active / Active - Probation / Active - Notice Period
            .Where(e => e.Status == null || e.Status.StartsWith("Active"))
            .Where(e => !assignedEmployeeIds.Contains(e.Id));

        if (internsOnly)
        {
            query = query.Where(e =>
                (e.EmploymentType != null && e.EmploymentType.ToLower() == "intern") ||
                EF.Functions.ILike(e.EmployeeCode, "TKI-%") ||
                (e.Role != null && e.Role.ToLower().Contains("intern")) ||
                (e.Category != null && e.Category.ToLower().Contains("intern")) ||
                (e.Designation != null && e.Designation.Name != null && e.Designation.Name.ToLower().Contains("intern")));
        }
        else
        {
            query = query.Where(e =>
                (e.EmploymentType == null || e.EmploymentType.ToLower() != "intern") &&
                !EF.Functions.ILike(e.EmployeeCode, "TKI-%") &&
                (e.Role == null || !e.Role.ToLower().Contains("intern")) &&
                (e.Category == null || !e.Category.ToLower().Contains("intern")) &&
                (e.Designation == null || e.Designation.Name == null || !e.Designation.Name.ToLower().Contains("intern")));
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim().ToLower();
            query = query.Where(e =>
                (e.FirstName + " " + e.LastName).ToLower().Contains(s) ||
                e.EmployeeCode.ToLower().Contains(s) ||
                e.WorkEmail.ToLower().Contains(s));
        }

        var currentEmpId = (await FindCurrentEmployeeAsync(ct))?.Id;

        var items = await query
            .OrderBy(e => e.FirstName)
            .ThenBy(e => e.LastName)
            .Take(take)
            .ToListAsync(ct);

        return items.Select(e => new ProjectTeamCandidateDto(
            e.Id,
            e.EmployeeCode,
            FullName(e),
            e.WorkEmail,
            e.Role,
            e.Designation?.Name,
            e.DepartmentId,
            e.Department?.Name ?? e.PmoDepartment,
            e.SubDepartment,
            IsDirectReport: currentEmpId.HasValue && e.ReportingManagerId == currentEmpId.Value)).ToList();
    }

    public async Task<IReadOnlyList<EmployeeAllocationBookingDto>> ListOtherAllocationsAsync(
        Guid projectId,
        Guid employeeId,
        CancellationToken ct = default)
    {
        await EnsureProjectExistsAsync(projectId, ct);
        var today = TodayIst();

        var rows = await db.ProjectTeamMembers
            .AsNoTracking()
            .Include(m => m.Project)
            .Where(m => m.EmployeeId == employeeId && m.ProjectId != projectId && m.DeletedAtUtc == null)
            .Where(m => m.MemberRole == ProjectMemberRoles.ProjectTeam || m.MemberRole == ProjectMemberRoles.ShadowTeam)
            .Where(m => m.AllocationEndDate >= today || (m.ResourceType == "Dedicated" && m.IsCurrentlyWorking))
            .OrderBy(m => m.AllocationStartDate)
            .ToListAsync(ct);

        return rows.Select(m => new EmployeeAllocationBookingDto(
            m.ProjectId,
            m.Project?.Name ?? "Another project",
            m.AllocationStartDate,
            m.AllocationEndDate,
            m.ResourceType)).ToList();
    }

    public async Task<ProjectTeamMemberDto> AddAsync(
        Guid projectId,
        CreateProjectTeamMemberRequest request,
        CancellationToken ct = default)
    {
        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == projectId, ct)
            ?? throw new NotFoundException($"Project '{projectId}' was not found.");

        if (request.AllocationEndDate < request.AllocationStartDate)
        {
            throw new ConflictException("Allocation end date must not be before start date.");
        }

        var employee = await db.Employees
            .Include(e => e.Department)
            .Include(e => e.Designation)
            .FirstOrDefaultAsync(e => e.Id == request.EmployeeId, ct)
            ?? throw new NotFoundException($"Employee '{request.EmployeeId}' was not found.");

        var isShadow = request.IsShadowTeam;
        var isIntern = IsInternEmployee(employee);

        if (isShadow)
        {
            if (!isIntern)
            {
                throw new ConflictException("Only interns can be added to the Shadow Team.");
            }
        }
        else if (isIntern)
        {
            throw new ConflictException("Interns cannot be added to the Project Team. Use Shadow Team for interns.");
        }

        var alreadyAssigned = await db.ProjectTeamMembers
            .AnyAsync(m => m.ProjectId == projectId && m.EmployeeId == request.EmployeeId, ct);
        if (alreadyAssigned)
        {
            throw new ConflictException("Employee is already assigned to this project.");
        }

        await EnsureNoDedicatedOverlapAsync(projectId, request.EmployeeId, request.AllocationStartDate, request.AllocationEndDate, ct);

        // Shadow Team is always Non-Billable + Shared Resource; never Team Lead
        var billability = isShadow ? "Non-Billable" : NormalizeBillability(request.Billability);
        var resourceType = isShadow ? "Shared Resource" : NormalizeResourceType(request.ResourceType);
        var isTeamLead = !isShadow && request.IsTeamLead;

        var entity = new ProjectTeamMember
        {
            ProjectId = projectId,
            EmployeeId = employee.Id,
            DepartmentId = employee.DepartmentId,
            SubDepartment = string.IsNullOrWhiteSpace(employee.SubDepartment) ? null : employee.SubDepartment.Trim(),
            AllocationStartDate = request.AllocationStartDate,
            AllocationEndDate = request.AllocationEndDate,
            Billability = billability,
            IsTeamLead = isTeamLead,
            ResourceType = resourceType,
            IsShadowTeam = isShadow,
            MemberRole = isShadow ? ProjectMemberRoles.ShadowTeam : ProjectMemberRoles.ProjectTeam,
        };

        db.ProjectTeamMembers.Add(entity);

        if (isTeamLead)
        {
            project.TeamLeadId = employee.Id;
            project.UpdatedAtUtc = DateTime.UtcNow;
        }

        await db.SaveChangesAsync(ct);

        entity.Employee = employee;
        entity.Department = employee.Department;
        if (activityLogs is not null)
        {
            var groupLabel = isShadow ? "Shadow Team" : "Project Team";
            await activityLogs.LogAsync(
                AuditModuleNames.Projects,
                groupLabel,
                projectId.ToString(),
                project.Name,
                AuditActionNames.Created,
                $"Added {employee.FirstName} {employee.LastName} to {groupLabel}.",
                ct);
        }
        return MapToDto(entity);
    }

    public async Task<ProjectTeamMemberDto> UpdateAsync(
        Guid projectId,
        Guid memberId,
        UpdateProjectTeamMemberRequest request,
        CancellationToken ct = default)
    {
        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == projectId, ct)
            ?? throw new NotFoundException($"Project '{projectId}' was not found.");

        var entity = await db.ProjectTeamMembers
            .Include(m => m.Employee)
            .Include(m => m.Department)
            .FirstOrDefaultAsync(m => m.ProjectId == projectId && m.Id == memberId, ct)
            ?? throw new NotFoundException("Project team member was not found.");

        if (ProjectMemberRoles.IsManager(entity.MemberRole))
        {
            throw new ConflictException("Project Manager and Senior Project Manager are changed from WBS Project Allocation.");
        }

        var start = request.AllocationStartDate ?? entity.AllocationStartDate;
        var end = request.AllocationEndDate ?? entity.AllocationEndDate;
        if (end < start)
        {
            throw new ConflictException("Allocation end date must not be before start date.");
        }

        await EnsureNoDedicatedOverlapAsync(projectId, entity.EmployeeId, start, end, ct);

        entity.AllocationStartDate = start;
        entity.AllocationEndDate = end;

        if (entity.IsShadowTeam)
        {
            // Shadow stays Non-Billable / Shared / never Team Lead
            entity.Billability = "Non-Billable";
            entity.ResourceType = "Shared Resource";
            entity.IsTeamLead = false;
        }
        else
        {
            if (request.Billability is not null)
            {
                entity.Billability = NormalizeBillability(request.Billability);
            }

            if (request.ResourceType is not null)
            {
                entity.ResourceType = NormalizeResourceType(request.ResourceType);
            }

            if (request.IsTeamLead.HasValue)
            {
                entity.IsTeamLead = request.IsTeamLead.Value;
                if (request.IsTeamLead.Value)
                {
                    project.TeamLeadId = entity.EmployeeId;
                }
                else if (project.TeamLeadId == entity.EmployeeId)
                {
                    var otherLead = await db.ProjectTeamMembers
                        .Where(m => m.ProjectId == projectId && m.Id != memberId && m.IsTeamLead && m.MemberRole == ProjectMemberRoles.ProjectTeam)
                        .Select(m => (Guid?)m.EmployeeId)
                        .FirstOrDefaultAsync(ct);
                    project.TeamLeadId = otherLead;
                }

                project.UpdatedAtUtc = DateTime.UtcNow;
            }
        }

        entity.UpdatedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        if (activityLogs is not null)
        {
            var groupLabel = entity.IsShadowTeam ? "Shadow Team" : "Project Team";
            var empName = entity.Employee is not null ? $"{entity.Employee.FirstName} {entity.Employee.LastName}".Trim() : entity.EmployeeId.ToString();
            await activityLogs.LogAsync(
                AuditModuleNames.Projects,
                groupLabel,
                projectId.ToString(),
                project.Name,
                AuditActionNames.Updated,
                $"Updated {groupLabel} allocation for {empName}.",
                ct);
        }
        return MapToDto(entity);
    }

    public async Task<bool> RemoveAsync(Guid projectId, Guid memberId, CancellationToken ct = default)
    {
        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == projectId, ct);
        if (project is null) return false;

        var entity = await db.ProjectTeamMembers
            .FirstOrDefaultAsync(m => m.ProjectId == projectId && m.Id == memberId, ct);
        if (entity is null) return false;

        if (ProjectMemberRoles.IsManager(entity.MemberRole))
        {
            throw new ConflictException("Project Manager and Senior Project Manager are changed from WBS Project Allocation.");
        }

        if (entity.MemberRole == ProjectMemberRoles.ProjectTeam && project.TeamLeadId == entity.EmployeeId)
        {
            var otherLead = await db.ProjectTeamMembers
                .Where(m => m.ProjectId == projectId && m.Id != memberId && m.IsTeamLead && m.MemberRole == ProjectMemberRoles.ProjectTeam)
                .Select(m => (Guid?)m.EmployeeId)
                .FirstOrDefaultAsync(ct);
            project.TeamLeadId = otherLead;
            project.UpdatedAtUtc = DateTime.UtcNow;
        }

        db.ProjectTeamMembers.Remove(entity);
        await db.SaveChangesAsync(ct);
        if (activityLogs is not null)
        {
            var groupLabel = entity.IsShadowTeam ? "Shadow Team" : "Project Team";
            await activityLogs.LogAsync(
                AuditModuleNames.Projects,
                groupLabel,
                projectId.ToString(),
                project.Name,
                AuditActionNames.Deleted,
                $"Removed member ({entity.EmployeeId}) from {groupLabel}.",
                ct);
        }
        return true;
    }

    public async Task<IReadOnlyList<ProjectTeamMemberDto>> SetLeadershipAsync(
        Guid projectId,
        SetProjectLeadershipRequest request,
        CancellationToken ct = default)
    {
        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == projectId, ct)
            ?? throw new NotFoundException($"Project '{projectId}' was not found.");

        var previousPmIds = await db.ProjectTeamMembers
            .Where(m => m.ProjectId == projectId && m.MemberRole == ProjectMemberRoles.ProjectManager)
            .Select(m => m.EmployeeId)
            .ToListAsync(ct);

        var previousSpmIds = await db.ProjectTeamMembers
            .Where(m => m.ProjectId == projectId && m.MemberRole == ProjectMemberRoles.SeniorProjectManager)
            .Select(m => m.EmployeeId)
            .ToListAsync(ct);

        List<Guid>? newPmIds = null;
        if (request.ProjectManagerIds is not null)
        {
            newPmIds = DistinctIds(request.ProjectManagerIds);
            await ReplaceManagersAsync(project, ProjectMemberRoles.ProjectManager, newPmIds, ct);
            project.ProjectManagerId = newPmIds.Count == 0 ? null : newPmIds[0];
            project.UpdatedAtUtc = DateTime.UtcNow;
        }

        List<Guid>? newSpmIds = null;
        if (request.SeniorProjectManagerIds is not null)
        {
            newSpmIds = DistinctIds(request.SeniorProjectManagerIds);
            await ReplaceManagersAsync(project, ProjectMemberRoles.SeniorProjectManager, newSpmIds, ct);
        }

        await db.SaveChangesAsync(ct);

        // Notify newly assigned Project Managers & Senior Project Managers independently
        try
        {
            var actor = await FindCurrentEmployeeAsync(ct);
            var actorName = actor != null
                ? $"{actor.FirstName} {actor.LastName}".Trim()
                : (!string.IsNullOrWhiteSpace(currentUser.Name) ? currentUser.Name : "System");

            if (newPmIds is not null)
            {
                var newlyAssignedPmIds = newPmIds.Where(id => !previousPmIds.Contains(id)).ToList();
                foreach (var pmId in newlyAssignedPmIds)
                {
                    await notificationService.NotifyProjectLeadershipAssignedAsync(
                        project.Id,
                        project.Name,
                        project.ProjectCode,
                        pmId,
                        ProjectMemberRoles.ProjectManager,
                        actorName,
                        actor?.Id,
                        ct);
                }
            }

            if (newSpmIds is not null)
            {
                var newlyAssignedSpmIds = newSpmIds.Where(id => !previousSpmIds.Contains(id)).ToList();
                foreach (var spmId in newlyAssignedSpmIds)
                {
                    await notificationService.NotifyProjectLeadershipAssignedAsync(
                        project.Id,
                        project.Name,
                        project.ProjectCode,
                        spmId,
                        ProjectMemberRoles.SeniorProjectManager,
                        actorName,
                        actor?.Id,
                        ct);
                }
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to dispatch leadership assignment notification for project {ProjectId}", projectId);
        }

        // Check if both PM and SPM are assigned to stop pending reminder notifications
        try
        {
            var isPmNowAssigned = project.ProjectManagerId.HasValue || await db.ProjectTeamMembers.AnyAsync(m =>
                m.ProjectId == projectId &&
                (m.MemberRole == ProjectMemberRoles.ProjectManager || m.MemberRole == "Project Manager") &&
                m.DeletedAtUtc == null, ct);

            var isSpmNowAssigned = await db.ProjectTeamMembers.AnyAsync(m =>
                m.ProjectId == projectId &&
                (m.MemberRole == ProjectMemberRoles.SeniorProjectManager || m.MemberRole == "Senior Project Manager") &&
                m.DeletedAtUtc == null, ct);

            if (isPmNowAssigned && isSpmNowAssigned)
            {
                await notificationService.CancelProjectAllocationRemindersAsync(projectId, ct);
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to cancel project allocation reminder workflow for project {ProjectId}.", projectId);
        }

        var managers = await db.ProjectTeamMembers
            .AsNoTracking()
            .Include(m => m.Employee)
            .Include(m => m.Department)
            .Where(m => m.ProjectId == projectId &&
                        (m.MemberRole == ProjectMemberRoles.ProjectManager ||
                         m.MemberRole == ProjectMemberRoles.SeniorProjectManager))
            .ToListAsync(ct);

        if (activityLogs is not null)
        {
            await activityLogs.LogAsync(
                AuditModuleNames.Projects,
                "Project Leadership",
                projectId.ToString(),
                project.Name,
                AuditActionNames.Updated,
                $"Updated project leadership assignments on '{project.Name}'.",
                ct);
        }

        return managers
            .OrderBy(TeamDisplayRank)
            .ThenBy(m => m.Employee?.FirstName)
            .ThenBy(m => m.Employee?.LastName)
            .Select(MapToDto)
            .ToList();
    }

    private async Task ReplaceManagersAsync(
        Project project,
        string role,
        IReadOnlyList<Guid> employeeIds,
        CancellationToken ct)
    {
        var ids = DistinctIds(employeeIds);
        if (ids.Count == 0)
        {
            var clearing = await db.ProjectTeamMembers
                .Where(m => m.ProjectId == project.Id && m.MemberRole == role)
                .ToListAsync(ct);
            foreach (var row in clearing)
            {
                db.ProjectTeamMembers.Remove(row);
            }

            return;
        }

        var employees = await db.Employees
            .Include(e => e.Department)
            .Where(e => ids.Contains(e.Id))
            .ToListAsync(ct);
        if (employees.Count != ids.Count)
        {
            throw new NotFoundException("One or more selected employees were not found.");
        }

        var blocked = await db.ProjectTeamMembers
            .Where(m => m.ProjectId == project.Id && ids.Contains(m.EmployeeId) && m.MemberRole != role)
            .Select(m => m.MemberRole)
            .FirstOrDefaultAsync(ct);
        if (blocked is not null)
        {
            var label = blocked switch
            {
                ProjectMemberRoles.SeniorProjectManager => "a Senior Project Manager",
                ProjectMemberRoles.ProjectManager => "a Project Manager",
                ProjectMemberRoles.ShadowTeam => "on the Shadow Team",
                _ => "on the Project Team",
            };
            throw new ConflictException($"That person is already {label} on this project.");
        }

        var existing = await db.ProjectTeamMembers
            .Where(m => m.ProjectId == project.Id && m.MemberRole == role)
            .ToListAsync(ct);

        foreach (var row in existing.Where(r => !ids.Contains(r.EmployeeId)))
        {
            db.ProjectTeamMembers.Remove(row);
        }

        var (start, end) = ProjectAllocationDates(project);
        foreach (var id in ids)
        {
            var employee = employees.First(e => e.Id == id);
            var row = existing.FirstOrDefault(r => r.EmployeeId == id);
            if (row is null)
            {
                db.ProjectTeamMembers.Add(new ProjectTeamMember
                {
                    ProjectId = project.Id,
                    EmployeeId = employee.Id,
                    DepartmentId = employee.DepartmentId,
                    SubDepartment = string.IsNullOrWhiteSpace(employee.SubDepartment) ? null : employee.SubDepartment.Trim(),
                    AllocationStartDate = start,
                    AllocationEndDate = end,
                    Billability = "Billable",
                    IsTeamLead = false,
                    ResourceType = "Dedicated",
                    IsShadowTeam = false,
                    MemberRole = role,
                });
                continue;
            }

            row.DepartmentId = employee.DepartmentId;
            row.SubDepartment = string.IsNullOrWhiteSpace(employee.SubDepartment) ? null : employee.SubDepartment.Trim();
            row.AllocationStartDate = start;
            row.AllocationEndDate = end;
            row.IsTeamLead = false;
            row.IsShadowTeam = false;
            row.MemberRole = role;
        }
    }

    private static List<Guid> DistinctIds(IReadOnlyList<Guid> employeeIds)
    {
        var ids = new List<Guid>();
        foreach (var id in employeeIds)
        {
            if (id == Guid.Empty || ids.Contains(id)) continue;
            ids.Add(id);
        }

        return ids;
    }

    private static (DateOnly Start, DateOnly End) ProjectAllocationDates(Project project)
    {
        var start = project.StartDate ?? DateOnly.FromDateTime(DateTime.UtcNow);
        var end = project.EndDate ?? start;
        if (end < start) end = start;
        return (start, end);
    }

    private static int TeamDisplayRank(ProjectTeamMember member) => member.MemberRole switch
    {
        ProjectMemberRoles.SeniorProjectManager => 0,
        ProjectMemberRoles.ProjectManager => 1,
        _ when member.IsTeamLead => 2,
        _ => 3,
    };

    private async Task EnsureProjectExistsAsync(Guid projectId, CancellationToken ct)
    {
        var exists = await db.Projects.AnyAsync(p => p.Id == projectId, ct);
        if (!exists)
        {
            throw new NotFoundException($"Project '{projectId}' was not found.");
        }
    }

    internal static bool IsInternEmployee(Employee e)
    {
        if (e.EmploymentType?.Equals("intern", StringComparison.OrdinalIgnoreCase) == true)
            return true;

        if (e.EmployeeCode.StartsWith("TKI-", StringComparison.OrdinalIgnoreCase))
            return true;

        if (ContainsIntern(e.Role) || ContainsIntern(e.Category) || ContainsIntern(e.ContractType))
            return true;

        if (ContainsIntern(e.Designation?.Name) || ContainsIntern(e.Role))
            return true;

        return false;
    }

    private static bool ContainsIntern(string? value) =>
        !string.IsNullOrWhiteSpace(value) &&
        value.Contains("intern", StringComparison.OrdinalIgnoreCase);

    private static string NormalizeBillability(string value)
    {
        if (value.Equals("Non-Billable", StringComparison.OrdinalIgnoreCase))
            return "Non-Billable";
        if (value.Equals("Billable", StringComparison.OrdinalIgnoreCase))
            return "Billable";
        throw new ConflictException("Billability must be Billable or Non-Billable.");
    }

    private async Task EnsureNoDedicatedOverlapAsync(
        Guid projectId,
        Guid employeeId,
        DateOnly start,
        DateOnly end,
        CancellationToken ct)
    {
        var clash = await db.ProjectTeamMembers
            .AsNoTracking()
            .Include(m => m.Project)
            .Where(m => m.EmployeeId == employeeId && m.ProjectId != projectId && m.DeletedAtUtc == null)
            .Where(m => m.MemberRole == ProjectMemberRoles.ProjectTeam || m.MemberRole == ProjectMemberRoles.ShadowTeam)
            .Where(m => m.ResourceType == "Dedicated")
            .Where(m => m.AllocationStartDate <= end && m.AllocationEndDate >= start)
            .OrderBy(m => m.AllocationEndDate)
            .FirstOrDefaultAsync(ct);

        if (clash is null) return;

        var projectName = string.IsNullOrWhiteSpace(clash.Project?.Name) ? "another project" : clash.Project!.Name;
        throw new ConflictException(
            $"This person is Dedicated on {projectName} until {clash.AllocationEndDate:dd-MM-yyyy}. Choose dates that do not overlap that allocation.");
    }

    private async Task<bool> HasDedicatedElsewhereAsync(Guid projectId, Guid employeeId, CancellationToken ct)
    {
        return await db.ProjectTeamMembers
            .AsNoTracking()
            .AnyAsync(m => m.EmployeeId == employeeId
                && m.ProjectId != projectId
                && m.DeletedAtUtc == null
                && m.IsCurrentlyWorking
                && m.ResourceType == "Dedicated"
                && (m.MemberRole == ProjectMemberRoles.ProjectTeam || m.MemberRole == ProjectMemberRoles.ShadowTeam), ct);
    }

    private static string AppendHistory(string? existingJson, object entry)
    {
        var list = new List<object>();
        if (!string.IsNullOrWhiteSpace(existingJson))
        {
            try
            {
                var existing = JsonSerializer.Deserialize<List<JsonElement>>(existingJson);
                if (existing != null)
                {
                    foreach (var item in existing) list.Add(item);
                }
            }
            catch
            {
                // Keep the new entry when the stored history cannot be read.
            }
        }
        list.Add(entry);
        return JsonSerializer.Serialize(list);
    }

    private async Task<bool> HasOverlappingDedicatedAsync(
        Guid projectId,
        Guid employeeId,
        DateOnly start,
        DateOnly end,
        CancellationToken ct)
    {
        return await db.ProjectTeamMembers
            .AsNoTracking()
            .AnyAsync(m => m.EmployeeId == employeeId
                && m.ProjectId != projectId
                && m.DeletedAtUtc == null
                && (m.MemberRole == ProjectMemberRoles.ProjectTeam || m.MemberRole == ProjectMemberRoles.ShadowTeam)
                && m.ResourceType == "Dedicated"
                && m.AllocationStartDate <= end
                && m.AllocationEndDate >= start, ct);
    }

    private static DateOnly TodayIst()
    {
        TimeZoneInfo tz;
        try
        {
            tz = TimeZoneInfo.FindSystemTimeZoneById("Asia/Kolkata");
        }
        catch (TimeZoneNotFoundException)
        {
            tz = TimeZoneInfo.FindSystemTimeZoneById("India Standard Time");
        }

        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, tz));
    }

    private static string NormalizeResourceType(string value)
    {
        if (value.Equals("Shared Resource", StringComparison.OrdinalIgnoreCase))
            return "Shared Resource";
        if (value.Equals("Dedicated", StringComparison.OrdinalIgnoreCase))
            return "Dedicated";
        throw new ConflictException("ResourceType must be Dedicated or Shared Resource.");
    }

    private static string FullName(Employee e) => $"{e.FirstName} {e.LastName}".Trim();

    private static ProjectTeamMemberDto MapToDto(ProjectTeamMember m)
    {
        var emp = m.Employee;
        return new ProjectTeamMemberDto(
            m.Id,
            m.ProjectId,
            m.EmployeeId,
            emp is null ? string.Empty : FullName(emp),
            emp?.EmployeeCode ?? string.Empty,
            emp?.WorkEmail,
            emp?.Role,
            m.DepartmentId,
            m.Department?.Name ?? emp?.Department?.Name ?? emp?.PmoDepartment,
            m.SubDepartment ?? emp?.SubDepartment,
            m.AllocationStartDate,
            m.AllocationEndDate,
            m.Billability,
            m.IsTeamLead,
            m.ResourceType,
            m.IsShadowTeam,
            string.IsNullOrWhiteSpace(m.MemberRole) ? ProjectMemberRoles.ProjectTeam : m.MemberRole,
            m.CreatedAtUtc,
            m.UpdatedAtUtc,
            m.DeletedAtUtc,
            m.DeletedAtUtc == null,
            m.IsCurrentlyWorking);
    }

    public async Task<ProjectResourceAllocationRequestDto> RequestAllocationAsync(
        Guid projectId,
        CreateResourceAllocationRequest request,
        CancellationToken ct = default)
    {
        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == projectId, ct)
            ?? throw new NotFoundException($"Project '{projectId}' was not found.");

        if (request.AllocationEndDate < request.AllocationStartDate)
        {
            throw new ConflictException("Allocation end date must not be before start date.");
        }

        var employee = await db.Employees
            .Include(e => e.Department)
            .Include(e => e.Designation)
            .FirstOrDefaultAsync(e => e.Id == request.EmployeeId && e.DeletedAtUtc == null, ct)
            ?? throw new NotFoundException($"Employee '{request.EmployeeId}' was not found.");

        var isShadow = request.IsShadowTeam;
        var isIntern = IsInternEmployee(employee);

        if (isShadow)
        {
            if (!isIntern)
            {
                throw new ConflictException("Only interns can be added to the Shadow Team.");
            }
        }
        else if (isIntern)
        {
            throw new ConflictException("Interns cannot be added to the Project Team. Use Shadow Team for interns.");
        }

        var alreadyAssigned = await db.ProjectTeamMembers
            .AnyAsync(m => m.ProjectId == projectId && m.EmployeeId == request.EmployeeId && m.DeletedAtUtc == null, ct);
        if (alreadyAssigned)
        {
            throw new ConflictException("Employee is already assigned to this project.");
        }

        var pending = await db.ProjectResourceAllocationRequests
            .FirstOrDefaultAsync(r => r.ProjectId == projectId && r.EmployeeId == request.EmployeeId && r.Status == "Pending" && r.DeletedAtUtc == null, ct);

        var requester = await FindCurrentEmployeeAsync(ct);
        var requesterId = requester?.Id;
        var requesterName = requester != null
            ? $"{requester.FirstName} {requester.LastName}".Trim()
            : (!string.IsNullOrWhiteSpace(currentUser.Name) ? currentUser.Name : "Project Manager");

        // If the selected resource reports directly to the requester, they are already on the requester's team:
        // add immediately with no SPM / HOD / PMO approval needed, unless RequireReportingManagerApproval is set
        // (e.g. requests initiated from My Team -> Team Dashboard -> Request Allocation).
        var isDirectReportOfRequester = ShouldTreatAsDirectReportImmediateApproval(
            request.RequireReportingManagerApproval,
            requesterId,
            employee.ReportingManagerId);

        const bool requiresPmo = false;
        Guid? approverId;
        string approverName;

        if (isDirectReportOfRequester)
        {
            approverId = requesterId;
            approverName = requesterName;
        }
        else
        {
            Employee? reportingManager = null;
            if (employee.ReportingManagerId is Guid mgrId && mgrId != Guid.Empty)
            {
                reportingManager = await db.Employees
                    .AsNoTracking()
                    .FirstOrDefaultAsync(e => e.Id == mgrId && e.DeletedAtUtc == null, ct);
            }

            if (reportingManager == null)
            {
                var projectSpmId = await db.ProjectTeamMembers
                    .AsNoTracking()
                    .Where(m => m.ProjectId == projectId
                        && m.DeletedAtUtc == null
                        && (m.MemberRole == ProjectMemberRoles.SeniorProjectManager || m.MemberRole == "Senior Project Manager"))
                    .Select(m => (Guid?)m.EmployeeId)
                    .FirstOrDefaultAsync(ct);

                if (projectSpmId.HasValue)
                {
                    reportingManager = await db.Employees
                        .AsNoTracking()
                        .FirstOrDefaultAsync(e => e.Id == projectSpmId.Value && e.DeletedAtUtc == null, ct);
                }
            }

            if (reportingManager == null)
            {
                reportingManager = await db.Employees
                    .AsNoTracking()
                    .FirstOrDefaultAsync(e => e.Role == "Admin" && e.DeletedAtUtc == null, ct);
            }

            approverId = reportingManager?.Id;
            approverName = reportingManager != null
                ? $"{reportingManager.FirstName} {reportingManager.LastName}".Trim()
                : "Reporting Manager";
        }

        var allocReqId = Guid.NewGuid();
        var allocTaskCode = $"ALLOC-{allocReqId.ToString()[..8].ToUpper()}";
        var billability = isShadow ? "Non-Billable" : NormalizeBillability(request.Billability);
        var resourceType = isShadow ? "Shared Resource" : NormalizeResourceType(request.ResourceType);
        var isTeamLead = !isShadow && request.IsTeamLead;
        var initialStatus = isDirectReportOfRequester ? "Approved" : "Pending";

        var historyComment = request.Notes ?? (isDirectReportOfRequester
            ? $"Added directly to team by reporting manager {requesterName} (no additional approval required)"
            : $"Resource allocation approval request submitted to {approverName}");

        var history = new[]
        {
            new
            {
                status = initialStatus,
                at = DateTime.UtcNow.ToString("o"),
                updatedBy = requesterName,
                comment = historyComment
            }
        };

        object? initialComment = string.IsNullOrWhiteSpace(request.Notes)
            ? null
            : new
            {
                id = Guid.NewGuid().ToString("N"),
                authorId = requesterId?.ToString() ?? "",
                authorName = requesterName,
                text = request.Notes.Trim(),
                at = DateTime.UtcNow.ToString("o")
            };

        ProjectResourceAllocationRequest entity;
        if (pending != null)
        {
            entity = pending;
            allocReqId = pending.Id;
            allocTaskCode = $"ALLOC-{allocReqId.ToString()[..8].ToUpper()}";
            entity.DepartmentId = employee.DepartmentId;
            entity.SubDepartment = string.IsNullOrWhiteSpace(employee.SubDepartment) ? null : employee.SubDepartment.Trim();
            entity.AllocationStartDate = request.AllocationStartDate;
            entity.AllocationEndDate = request.AllocationEndDate;
            entity.Billability = billability;
            entity.IsTeamLead = isTeamLead;
            entity.ResourceType = resourceType;
            entity.IsShadowTeam = isShadow;
            entity.RequiresPmoApproval = requiresPmo;
            entity.Status = initialStatus;
            entity.RequestedByEmployeeId = requesterId;
            entity.RequestedByName = requesterName;
            entity.ApproverEmployeeId = approverId;
            entity.ApproverName = approverName;
            entity.LastEodReminderSentAtUtc = isDirectReportOfRequester ? entity.LastEodReminderSentAtUtc : null;
            entity.UpdatedAtUtc = DateTime.UtcNow;
            if (initialComment != null)
                entity.CommentsJson = AppendHistory(entity.CommentsJson, initialComment);
            entity.HistoryJson = AppendHistory(entity.HistoryJson, history[0]);
        }
        else
        {
            entity = new ProjectResourceAllocationRequest
            {
                Id = allocReqId,
                ProjectId = projectId,
                EmployeeId = employee.Id,
                DepartmentId = employee.DepartmentId,
                SubDepartment = string.IsNullOrWhiteSpace(employee.SubDepartment) ? null : employee.SubDepartment.Trim(),
                AllocationStartDate = request.AllocationStartDate,
                AllocationEndDate = request.AllocationEndDate,
                Billability = billability,
                IsTeamLead = isTeamLead,
                ResourceType = resourceType,
                IsShadowTeam = isShadow,
                RequiresPmoApproval = requiresPmo,
                Status = initialStatus,
                RequestedByEmployeeId = requesterId,
                RequestedByName = requesterName,
                ApproverEmployeeId = approverId,
                ApproverName = approverName,
                CommentsJson = initialComment != null ? JsonSerializer.Serialize(new[] { initialComment }) : "[]",
                HistoryJson = JsonSerializer.Serialize(history)
            };
            db.ProjectResourceAllocationRequests.Add(entity);
        }

        if (isDirectReportOfRequester)
        {
            await CommitApprovedTeamMemberAsync(
                project,
                projectId,
                employee.Id,
                employee.DepartmentId,
                entity.SubDepartment,
                request.AllocationStartDate,
                request.AllocationEndDate,
                billability,
                isTeamLead,
                resourceType,
                isShadow,
                ct);
        }

        // Dispatch notifications:
        // - If pending approval (cross-team): send "Resource Allocation Approval" ONLY to the Reporting Manager / fallback approver.
        // - Always send informational "Resource Allocation" notification (never an approval item) to PMO.
        var candidateName = $"{employee.FirstName} {employee.LastName}".Trim();
        var durationStr = $"{request.AllocationStartDate:dd/MM/yyyy} to {request.AllocationEndDate:dd/MM/yyyy}";
        var createdNotifs = new List<ActionNotification>();
        var pmoRecipients = await GetPmoNotificationRecipientIdsAsync(ct);

        if (isDirectReportOfRequester)
        {
            var candidateNotif = new ActionNotification
            {
                Id = Guid.NewGuid(),
                RecipientEmployeeId = employee.Id,
                ProjectId = projectId,
                ProjectCode = project.ProjectCode,
                ProjectName = project.Name,
                Title = $"Resource Allocation Approved: You have been assigned to {project.Name}",
                Type = "Resource Allocation",
                Priority = "Low",
                Status = "Approved",
                Unread = true,
                RaisedByEmployeeId = requesterId,
                RaisedByName = requesterName,
                RelatedTask = allocTaskCode,
                HistoryJson = JsonSerializer.Serialize(new[]
                {
                    new
                    {
                        action = $"Assigned to {project.Name} ({resourceType}, {billability}, Duration: {durationStr}) by {requesterName}",
                        date = DateTime.UtcNow.ToString("yyyy-MM-dd"),
                        time = DateTime.UtcNow.ToString("HH:mm:ss"),
                        by = requesterName,
                        status = "Approved"
                    }
                })
            };
            db.ActionNotifications.Add(candidateNotif);
            createdNotifs.Add(candidateNotif);

            foreach (var pmoRecip in pmoRecipients)
            {
                if (pmoRecip == employee.Id) continue;
                var pmoInfoNotif = new ActionNotification
                {
                    Id = Guid.NewGuid(),
                    RecipientEmployeeId = pmoRecip,
                    ProjectId = projectId,
                    ProjectCode = project.ProjectCode,
                    ProjectName = project.Name,
                    Title = $"Resource Allocation Request: {candidateName} — {project.Name}",
                    Type = "Resource Allocation",
                    Priority = "Low",
                    Status = "Approved",
                    Unread = true,
                    RaisedByEmployeeId = requesterId,
                    RaisedByName = requesterName,
                    RelatedTask = allocTaskCode,
                    HistoryJson = JsonSerializer.Serialize(new[]
                    {
                        new
                        {
                            action = $"{requesterName} added direct report {candidateName} ({resourceType}, {billability}, Duration: {durationStr}) to {project.Name}.",
                            date = DateTime.UtcNow.ToString("yyyy-MM-dd"),
                            time = DateTime.UtcNow.ToString("HH:mm:ss"),
                            by = requesterName,
                            status = "Approved"
                        }
                    })
                };
                db.ActionNotifications.Add(pmoInfoNotif);
                createdNotifs.Add(pmoInfoNotif);
            }
        }
        else
        {
            var notifTitle = $"Resource Allocation Request: {candidateName} — {project.Name}";
            if (approverId.HasValue && approverId != Guid.Empty)
            {
                var approvalNotif = new ActionNotification
                {
                    Id = Guid.NewGuid(),
                    RecipientEmployeeId = approverId.Value,
                    ProjectId = projectId,
                    ProjectCode = project.ProjectCode,
                    ProjectName = project.Name,
                    Title = notifTitle,
                    Type = "Resource Allocation Approval",
                    Priority = "High",
                    Status = "Pending",
                    Unread = true,
                    RaisedByEmployeeId = requesterId,
                    RaisedByName = requesterName,
                    RelatedTask = allocTaskCode,
                    HistoryJson = JsonSerializer.Serialize(new[]
                    {
                        new
                        {
                            action = $"Requested {candidateName} ({resourceType}, {billability}, Duration: {durationStr}) for {project.Name} by {requesterName}",
                            date = DateTime.UtcNow.ToString("yyyy-MM-dd"),
                            time = DateTime.UtcNow.ToString("HH:mm:ss"),
                            by = requesterName,
                            status = "Pending"
                        }
                    })
                };
                db.ActionNotifications.Add(approvalNotif);
                createdNotifs.Add(approvalNotif);
            }

            foreach (var pmoRecip in pmoRecipients)
            {
                if (approverId.HasValue && pmoRecip == approverId.Value) continue;
                var pmoInfoNotif = new ActionNotification
                {
                    Id = Guid.NewGuid(),
                    RecipientEmployeeId = pmoRecip,
                    ProjectId = projectId,
                    ProjectCode = project.ProjectCode,
                    ProjectName = project.Name,
                    Title = notifTitle,
                    Type = "Resource Allocation",
                    Priority = "Medium",
                    Status = "Pending",
                    Unread = true,
                    RaisedByEmployeeId = requesterId,
                    RaisedByName = requesterName,
                    RelatedTask = allocTaskCode,
                    HistoryJson = JsonSerializer.Serialize(new[]
                    {
                        new
                        {
                            action = $"Resource allocation request raised for {candidateName} ({resourceType}, {billability}, Duration: {durationStr}) on {project.Name} by {requesterName}. Sent to {approverName} for approval.",
                            date = DateTime.UtcNow.ToString("yyyy-MM-dd"),
                            time = DateTime.UtcNow.ToString("HH:mm:ss"),
                            by = requesterName,
                            status = "Pending"
                        }
                    })
                };
                db.ActionNotifications.Add(pmoInfoNotif);
                createdNotifs.Add(pmoInfoNotif);
            }
        }

        await db.SaveChangesAsync(ct);

        if (!isDirectReportOfRequester)
        {
            try
            {
                await slaTrackingService.StartTrackingAsync(new SlaStartTrackingRequest(
                    Module: "Team",
                    ActivityType: "Resource Allocation Approval",
                    EntityId: allocReqId,
                    EntityReference: allocTaskCode,
                    Stage: "Pending",
                    Priority: SlaPriority.High,
                    RecipientEmployeeId: approverId,
                    ProjectId: projectId
                ), ct);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "[ProjectTeamMember] Failed to start SLA tracking for allocation {AllocId}", allocReqId);
            }
        }
        else if (activityLogs is not null)
        {
            var groupLabel = isShadow ? "Shadow Team" : "Project Team";
            await activityLogs.LogAsync(
                AuditModuleNames.Projects,
                groupLabel,
                projectId.ToString(),
                project.Name,
                AuditActionNames.Created,
                $"Directly added reporting team member {candidateName} to {groupLabel}.",
                ct);
        }

        entity.Project = project;
        entity.Employee = employee;
        entity.Department = employee.Department;

        if (createdNotifs.Count > 0)
        {
            TrySyncNotificationsToOtherDatabase(createdNotifs);
        }
        TrySyncAllocationRequestToOtherDatabase(entity);

        return MapAllocationDto(entity);
    }

    public async Task<IReadOnlyList<ProjectResourceAllocationRequestDto>> ListPendingAllocationsAsync(
        CancellationToken ct = default)
    {
        var currentEmp = await FindCurrentEmployeeAsync(ct);
        var currentEmpId = currentEmp?.Id;
        // Only Admin / SuperAdmin retain system-wide approval visibility; PMO only receives notifications.
        var isAdminUser = currentUser.Role is "Admin" or "SuperAdmin"
            || string.Equals(currentUser.Email, "admin@talakunchi.com", StringComparison.OrdinalIgnoreCase)
            || (currentEmp != null && string.Equals(currentEmp.Role, "Admin", StringComparison.OrdinalIgnoreCase));

        var allRequests = await db.ProjectResourceAllocationRequests
            .Include(r => r.Project)
            .Include(r => r.Employee)
            .Include(r => r.Department)
            .AsNoTracking()
            .Where(r => r.DeletedAtUtc == null)
            .OrderByDescending(r => r.CreatedAtUtc)
            .ThenByDescending(r => r.Id)
            .ToListAsync(ct);

        var filtered = allRequests.Where(r =>
        {
            if (isAdminUser) return true;

            var namedApprover = (currentEmpId.HasValue && r.ApproverEmployeeId == currentEmpId.Value)
                || (currentUser.UserId.HasValue && r.ApproverEmployeeId == currentUser.UserId.Value);
            var isReportingManager = (currentEmpId.HasValue && r.Employee != null && r.Employee.ReportingManagerId == currentEmpId.Value)
                || (currentUser.UserId.HasValue && r.Employee != null && r.Employee.ReportingManagerId == currentUser.UserId.Value);
            return namedApprover || isReportingManager;
        }).ToList();

        return filtered.Select(MapAllocationDto).ToList();
    }

    public async Task<IReadOnlyList<ProjectResourceAllocationRequestDto>> ListProjectAllocationRequestsAsync(
        Guid projectId,
        CancellationToken ct = default)
    {
        var list = await db.ProjectResourceAllocationRequests
            .Include(r => r.Project)
            .Include(r => r.Employee)
            .Include(r => r.Department)
            .AsNoTracking()
            .Where(r => r.ProjectId == projectId && r.DeletedAtUtc == null)
            .OrderByDescending(r => r.CreatedAtUtc)
            .ThenByDescending(r => r.Id)
            .ToListAsync(ct);

        return list.Select(MapAllocationDto).ToList();
    }

    public Task<ProjectResourceAllocationRequestDto> TakeAllocationActionAsync(
        Guid projectId,
        Guid requestId,
        ResourceAllocationActionRequest request,
        CancellationToken ct = default)
    {
        return TakeAllocationActionAsync(projectId, requestId.ToString(), request, ct);
    }

    public async Task<ProjectResourceAllocationRequestDto> TakeAllocationActionAsync(
        Guid? projectId,
        string identifier,
        ResourceAllocationActionRequest request,
        CancellationToken ct = default)
    {
        var cleanId = (identifier ?? "").Trim();
        if (cleanId.StartsWith("APP-ALLOC-", StringComparison.OrdinalIgnoreCase))
        {
            cleanId = cleanId.Substring("APP-ALLOC-".Length).Trim();
        }
        else if (cleanId.StartsWith("ALLOC-", StringComparison.OrdinalIgnoreCase))
        {
            cleanId = cleanId.Substring("ALLOC-".Length).Trim();
        }
        else if (cleanId.StartsWith("APP-", StringComparison.OrdinalIgnoreCase))
        {
            cleanId = cleanId.Substring("APP-".Length).Trim();
        }

        ProjectResourceAllocationRequest? entity = null;

        if (Guid.TryParse(cleanId, out var parsedGuid))
        {
            // 1. Direct match by allocation request Id
            entity = await db.ProjectResourceAllocationRequests
                .Include(r => r.Project)
                .Include(r => r.Employee)
                .Include(r => r.Department)
                .FirstOrDefaultAsync(r => r.Id == parsedGuid && (projectId == null || projectId == Guid.Empty || r.ProjectId == projectId.Value) && r.DeletedAtUtc == null, ct);

            // 2. Check if parsedGuid is an ActionNotification.Id
            if (entity == null)
            {
                var notif = await db.ActionNotifications
                    .AsNoTracking()
                    .FirstOrDefaultAsync(n => n.Id == parsedGuid && n.DeletedAtUtc == null, ct);

                if (notif != null)
                {
                    if (notif.ProjectId.HasValue && (projectId == null || projectId == Guid.Empty))
                    {
                        projectId = notif.ProjectId;
                    }

                    if (!string.IsNullOrWhiteSpace(notif.RelatedTask))
                    {
                        var taskPrefix = notif.RelatedTask.Replace("ALLOC-", "", StringComparison.OrdinalIgnoreCase).Replace("APP-", "", StringComparison.OrdinalIgnoreCase).Trim().ToUpper();
                        entity = await db.ProjectResourceAllocationRequests
                            .Include(r => r.Project)
                            .Include(r => r.Employee)
                            .Include(r => r.Department)
                            .FirstOrDefaultAsync(r => r.Id.ToString().ToUpper().StartsWith(taskPrefix) && (projectId == null || projectId == Guid.Empty || r.ProjectId == projectId.Value) && r.DeletedAtUtc == null, ct);
                    }
                }
            }
        }

        // 3. Match by task code e.g. "ALLOC-7F8C43E1" or prefix "7F8C43E1"
        if (entity == null && !string.IsNullOrWhiteSpace(cleanId))
        {
            var taskPrefix = cleanId.Replace("ALLOC-", "", StringComparison.OrdinalIgnoreCase).Replace("APP-", "", StringComparison.OrdinalIgnoreCase).Trim().ToUpper();
            if (taskPrefix.Length >= 4)
            {
                entity = await db.ProjectResourceAllocationRequests
                    .Include(r => r.Project)
                    .Include(r => r.Employee)
                    .Include(r => r.Department)
                    .FirstOrDefaultAsync(r => r.Id.ToString().ToUpper().StartsWith(taskPrefix) && (projectId == null || projectId == Guid.Empty || r.ProjectId == projectId.Value) && r.DeletedAtUtc == null, ct);
            }
        }

        // 4. Fallback: if projectId is given and there is a pending allocation request
        if (entity == null && projectId.HasValue && projectId.Value != Guid.Empty)
        {
            entity = await db.ProjectResourceAllocationRequests
                .Include(r => r.Project)
                .Include(r => r.Employee)
                .Include(r => r.Department)
                .FirstOrDefaultAsync(r => r.ProjectId == projectId.Value && r.Status == "Pending" && r.DeletedAtUtc == null, ct);
        }

        if (entity == null)
        {
            throw new NotFoundException($"Allocation request '{identifier}' was not found.");
        }

        var effectiveProjectId = entity.ProjectId;

        var normStatus = (request.Status ?? "").Trim();
        var mappedStatus = normStatus.Equals("Approved", StringComparison.OrdinalIgnoreCase) || normStatus.Equals("Accept", StringComparison.OrdinalIgnoreCase) ? "Approved"
            : normStatus.Equals("Hold", StringComparison.OrdinalIgnoreCase) ? "Hold"
            : normStatus.Equals("Request Changes", StringComparison.OrdinalIgnoreCase) ? "Hold"
            : normStatus.Equals("Cancelled", StringComparison.OrdinalIgnoreCase) || normStatus.Equals("Cancel", StringComparison.OrdinalIgnoreCase) ? "Cancelled"
            : normStatus.Equals("Rejected", StringComparison.OrdinalIgnoreCase) || normStatus.Equals("Reject", StringComparison.OrdinalIgnoreCase) ? "Rejected"
            : normStatus;

        var actor = await FindCurrentEmployeeAsync(ct);
        var actorName = actor != null ? $"{actor.FirstName} {actor.LastName}".Trim() : (!string.IsNullOrWhiteSpace(currentUser.Name) ? currentUser.Name : "Reporting Manager");

        var allocTaskCode = $"ALLOC-{entity.Id.ToString()[..8].ToUpper()}";
        var candidateName = entity.Employee != null ? $"{entity.Employee.FirstName} {entity.Employee.LastName}".Trim() : "Resource";
        var projectName = entity.Project?.Name ?? "Project";

        entity.Status = mappedStatus;
        entity.ApproverEmployeeId = actor?.Id;
        entity.ApproverName = actorName;
        entity.UpdatedAtUtc = DateTime.UtcNow;

        var nowStr = DateTime.UtcNow.ToString("o");
        var histList = new List<object>();
        if (!string.IsNullOrWhiteSpace(entity.HistoryJson))
        {
            try
            {
                var existingHist = JsonSerializer.Deserialize<List<JsonElement>>(entity.HistoryJson);
                if (existingHist != null)
                {
                    foreach (var h in existingHist) histList.Add(h);
                }
            }
            catch {}
        }
        histList.Add(new
        {
            status = mappedStatus,
            at = nowStr,
            updatedBy = actorName,
            comment = request.Comment ?? $"{mappedStatus} by {actorName}"
        });
        entity.HistoryJson = JsonSerializer.Serialize(histList);

        if (!string.IsNullOrWhiteSpace(request.Comment))
        {
            var commentList = new List<object>();
            if (!string.IsNullOrWhiteSpace(entity.CommentsJson))
            {
                try
                {
                    var existingComments = JsonSerializer.Deserialize<List<JsonElement>>(entity.CommentsJson);
                    if (existingComments != null)
                    {
                        foreach (var c in existingComments) commentList.Add(c);
                    }
                }
                catch {}
            }
            commentList.Add(new
            {
                id = Guid.NewGuid().ToString("N"),
                authorId = actor?.Id.ToString() ?? "",
                authorName = actorName,
                text = request.Comment.Trim(),
                at = nowStr
            });
            entity.CommentsJson = JsonSerializer.Serialize(commentList);
        }

        var project = entity.Project ?? await db.Projects.Include(p => p.Client).FirstOrDefaultAsync(p => p.Id == effectiveProjectId, ct);

        if (mappedStatus == "Approved")
        {
            await CommitApprovedTeamMemberAsync(
                project,
                effectiveProjectId,
                entity.EmployeeId,
                entity.DepartmentId,
                entity.SubDepartment,
                entity.AllocationStartDate,
                entity.AllocationEndDate,
                entity.Billability,
                entity.IsTeamLead,
                entity.ResourceType,
                entity.IsShadowTeam,
                ct);
        }

        if (mappedStatus == "Approved" || mappedStatus == "Rejected")
        {
            try
            {
                await slaTrackingService.CompleteTrackingAsync(entity.Id, "Resource Allocation Approval", ct);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "[ProjectTeamMember] Failed to complete SLA tracking for allocation {AllocId}", entity.Id);
            }
        }
        else
        {
            // Hold / Request Changes: SLA tracking and Hangfire background jobs remain active for Level 1 escalation
            logger.LogInformation("[ProjectTeamMember] Allocation {AllocId} set to {Status}. SLA tracking remains active for Level 1 escalation.", entity.Id, mappedStatus);
        }

        await NotifyLeadershipOnAllocationStatusChangeAsync(entity, project, mappedStatus, actorName, actor?.Id, request.Comment, ct);

        await db.SaveChangesAsync(ct);

        TrySyncAllocationRequestToOtherDatabase(entity);

        return MapAllocationDto(entity);
    }

    private async Task NotifyLeadershipOnAllocationStatusChangeAsync(
        ProjectResourceAllocationRequest entity,
        Project? project,
        string mappedStatus,
        string actorName,
        Guid? actorEmployeeId,
        string? comment,
        CancellationToken ct)
    {
        var recipientIds = new HashSet<Guid>();
        var projId = entity.ProjectId;

        project ??= await db.Projects.Include(p => p.Client).FirstOrDefaultAsync(p => p.Id == projId, ct);
        if (project?.Client == null && project?.ClientId != null && project.ClientId != Guid.Empty)
        {
            project.Client = await db.Clients.FirstOrDefaultAsync(c => c.Id == project.ClientId && c.DeletedAtUtc == null, ct);
        }

        // 1. Assigned Project Manager(s)
        if (project?.ProjectManagerId.HasValue == true && project.ProjectManagerId.Value != Guid.Empty)
        {
            recipientIds.Add(project.ProjectManagerId.Value);
        }
        var pmTeamMembers = await db.ProjectTeamMembers
            .AsNoTracking()
            .Where(tm => tm.ProjectId == projId && tm.DeletedAtUtc == null &&
                         (tm.MemberRole == "ProjectManager" || tm.MemberRole == "PM" || tm.MemberRole == "Project Manager"))
            .Select(tm => tm.EmployeeId)
            .ToListAsync(ct);
        foreach (var id in pmTeamMembers) recipientIds.Add(id);

        // 1b. Assigned Senior Project Manager(s)
        var spmTeamMembers = await db.ProjectTeamMembers
            .AsNoTracking()
            .Where(tm => tm.ProjectId == projId && tm.DeletedAtUtc == null &&
                         (tm.MemberRole == ProjectMemberRoles.SeniorProjectManager ||
                          tm.MemberRole == "SPM" ||
                          tm.MemberRole == "Senior Project Manager"))
            .Select(tm => tm.EmployeeId)
            .ToListAsync(ct);
        foreach (var id in spmTeamMembers) recipientIds.Add(id);

        // 2. Assigned Engagement Manager(s) of the project (You can see him into the WBS)
        if (project?.EngagementManagerId.HasValue == true && project.EngagementManagerId.Value != Guid.Empty)
        {
            recipientIds.Add(project.EngagementManagerId.Value);
        }
        if (project?.Client != null && project.Client.EngagementManagerId.HasValue && project.Client.EngagementManagerId.Value != Guid.Empty)
        {
            recipientIds.Add(project.Client.EngagementManagerId.Value);
        }
        var emTeamMembers = await db.ProjectTeamMembers
            .AsNoTracking()
            .Where(tm => tm.ProjectId == projId && tm.DeletedAtUtc == null &&
                         (tm.MemberRole == "EngagementManager" || tm.MemberRole == "EM" || tm.MemberRole == "Engagement Manager"))
            .Select(tm => tm.EmployeeId)
            .ToListAsync(ct);
        foreach (var id in emTeamMembers) recipientIds.Add(id);
        if (project != null)
        {
            var emByName = await ResolveEngagementManagerAsync(project, ct);
            if (emByName != null) recipientIds.Add(emByName.Id);
        }

        // 3. Team Leads of the project
        if (project?.TeamLeadId.HasValue == true && project.TeamLeadId.Value != Guid.Empty)
        {
            recipientIds.Add(project.TeamLeadId.Value);
        }
        var tlMembers = await db.ProjectTeamMembers
            .AsNoTracking()
            .Where(tm => tm.ProjectId == projId && tm.DeletedAtUtc == null &&
                         (tm.IsTeamLead || tm.MemberRole == "TeamLead" || tm.MemberRole == "Team Leader" || (tm.MemberRole != null && tm.MemberRole.Contains("TeamLead"))))
            .Select(tm => tm.EmployeeId)
            .ToListAsync(ct);
        foreach (var id in tlMembers) recipientIds.Add(id);

        // 4. Candidate employee being allocated
        recipientIds.Add(entity.EmployeeId);

        // 5. For dedicated resource: Approval or rejection notification goes to candidate's reporting manager
        if (string.Equals(entity.ResourceType, "Dedicated", StringComparison.OrdinalIgnoreCase) &&
            (mappedStatus == "Approved" || mappedStatus == "Rejected"))
        {
            var emp = entity.Employee ?? await db.Employees.FirstOrDefaultAsync(e => e.Id == entity.EmployeeId, ct);
            if (emp?.ReportingManagerId != null && emp.ReportingManagerId != Guid.Empty)
            {
                recipientIds.Add(emp.ReportingManagerId.Value);
            }
        }

        var allocTaskCode = $"ALLOC-{entity.Id.ToString()[..8].ToUpper()}";
        var candidateName = entity.Employee != null ? $"{entity.Employee.FirstName} {entity.Employee.LastName}".Trim() : "Resource";
        var projectName = project?.Name ?? entity.Project?.Name ?? "Project";

        var actionVerb = mappedStatus switch
        {
            "Approved" => "approved",
            "Rejected" => "rejected",
            "Hold" or "Request Changes" => "on hold",
            _ => mappedStatus.ToLowerInvariant()
        };

        var notifCommentsJson = "[]";
        if (!string.IsNullOrWhiteSpace(comment))
        {
            var commentObjs = new[]
            {
                new AlertCommentDto
                {
                    Id = Guid.NewGuid().ToString("N"),
                    AuthorName = actorName,
                    AuthorEmail = currentUser.Email ?? "",
                    Text = comment.Trim(),
                    At = DateTime.UtcNow.ToString("o")
                }
            };
            notifCommentsJson = JsonSerializer.Serialize(commentObjs);
        }

        var createdNotifs = new List<ActionNotification>();

        foreach (var recipientId in recipientIds)
        {
            if (recipientId == Guid.Empty) continue;

            string title;
            string priority;

            if (recipientId == entity.EmployeeId)
            {
                title = mappedStatus switch
                {
                    "Approved" => $"Resource Allocation Approved: You have been assigned to {projectName}",
                    "Rejected" => $"Resource Allocation Rejected: Your allocation request for {projectName} was rejected",
                    "Hold" or "Request Changes" => $"Resource Allocation On Hold: Your allocation request for {projectName} is on hold",
                    _ => $"Resource Allocation {mappedStatus}: {projectName}"
                };
                priority = mappedStatus == "Approved" ? "Low" : "Medium";
            }
            else
            {
                title = $"{candidateName} is {actionVerb} for the {projectName}";
                priority = "-";
            }

            var notif = new ActionNotification
            {
                Id = Guid.NewGuid(),
                RecipientEmployeeId = recipientId,
                ProjectId = projId,
                ProjectCode = project?.ProjectCode,
                ProjectName = projectName,
                Title = title,
                Type = "Resource Allocation",
                Priority = priority,
                Status = mappedStatus,
                Unread = true,
                RaisedByEmployeeId = actorEmployeeId,
                RaisedByName = actorName,
                RelatedTask = allocTaskCode,
                CommentsJson = notifCommentsJson,
                HistoryJson = JsonSerializer.Serialize(new[]
                {
                    new
                    {
                        action = $"Allocation {actionVerb} by {actorName}",
                        date = DateTime.UtcNow.ToString("yyyy-MM-dd"),
                        time = DateTime.UtcNow.ToString("HH:mm:ss"),
                        by = actorName,
                        status = mappedStatus
                    }
                })
            };

            db.ActionNotifications.Add(notif);
            createdNotifs.Add(notif);
        }

        // In-line update prior pending notifications for this allocation request
        var priorNotifs = await db.ActionNotifications
            .Where(n => n.RelatedTask == allocTaskCode && n.DeletedAtUtc == null)
            .ToListAsync(ct);
        foreach (var p in priorNotifs)
        {
            p.Status = mappedStatus;
        }

        TrySyncNotificationsToOtherDatabase(createdNotifs, allocTaskCode, mappedStatus);
    }

    private async Task<Employee?> ResolveEngagementManagerAsync(Project project, CancellationToken ct)
    {
        var emName = project.EngagementManager ?? project.Client?.EngagementManager;
        if (string.IsNullOrWhiteSpace(emName)) return null;

        var parts = emName.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return null;

        var first = parts[0].ToLower();
        var last = parts.Length > 1 ? parts[^1].ToLower() : "";

        return await db.Employees
            .AsNoTracking()
            .FirstOrDefaultAsync(e =>
                e.DeletedAtUtc == null &&
                ((e.FirstName.ToLower() == first && (last == "" || e.LastName.ToLower() == last)) ||
                 ((e.FirstName + " " + e.LastName).ToLower() == emName.ToLower())), ct);
    }

    private static ProjectResourceAllocationRequestDto MapAllocationDto(ProjectResourceAllocationRequest r) => new(
        r.Id,
        r.ProjectId,
        r.Project?.Name ?? "Project",
        r.EmployeeId,
        r.Employee != null ? FullName(r.Employee) : "Resource",
        r.Employee?.EmployeeCode,
        r.Employee?.Role,
        r.Department?.Name ?? r.Employee?.Department?.Name,
        r.SubDepartment ?? r.Employee?.SubDepartment,
        r.AllocationStartDate,
        r.AllocationEndDate,
        r.Billability,
        r.ResourceType,
        r.IsTeamLead,
        r.IsShadowTeam,
        r.Status,
        r.RequestedByEmployeeId,
        r.RequestedByName,
        r.ApproverEmployeeId,
        r.ApproverName,
        r.CommentsJson,
        r.HistoryJson,
        r.CreatedAtUtc);

    private async Task CommitApprovedTeamMemberAsync(
        Project? project,
        Guid projectId,
        Guid employeeId,
        Guid? departmentId,
        string? subDepartment,
        DateOnly allocationStartDate,
        DateOnly allocationEndDate,
        string billability,
        bool isTeamLead,
        string resourceType,
        bool isShadowTeam,
        CancellationToken ct)
    {
        var alreadyInTeam = await db.ProjectTeamMembers
            .AnyAsync(m => m.ProjectId == projectId && m.EmployeeId == employeeId && m.DeletedAtUtc == null, ct);

        if (!alreadyInTeam)
        {
            var teamMember = new ProjectTeamMember
            {
                Id = Guid.NewGuid(),
                ProjectId = projectId,
                EmployeeId = employeeId,
                DepartmentId = departmentId,
                SubDepartment = subDepartment,
                AllocationStartDate = allocationStartDate,
                AllocationEndDate = allocationEndDate,
                Billability = billability,
                IsTeamLead = isTeamLead,
                ResourceType = resourceType,
                IsShadowTeam = isShadowTeam,
                MemberRole = isShadowTeam ? ProjectMemberRoles.ShadowTeam : ProjectMemberRoles.ProjectTeam,
                IsCurrentlyWorking = true
            };
            db.ProjectTeamMembers.Add(teamMember);

            if (isTeamLead && project != null)
            {
                project.TeamLeadId = employeeId;
                project.UpdatedAtUtc = DateTime.UtcNow;
            }

            TrySyncTeamMemberToOtherDatabase(teamMember);
        }

        // Dedicated on this project leaves every other team row in place.
        // Those rows stay Dedicated or Shared, and show as not currently working.
        if (string.Equals(resourceType, "Dedicated", StringComparison.OrdinalIgnoreCase))
        {
            var otherMemberships = await db.ProjectTeamMembers
                .Where(m => m.EmployeeId == employeeId &&
                            m.ProjectId != projectId &&
                            m.DeletedAtUtc == null &&
                            (m.MemberRole == ProjectMemberRoles.ProjectTeam || m.MemberRole == ProjectMemberRoles.ShadowTeam))
                .ToListAsync(ct);

            foreach (var prior in otherMemberships)
            {
                prior.IsCurrentlyWorking = false;
                prior.UpdatedAtUtc = DateTime.UtcNow;
                TrySyncTeamMemberToOtherDatabase(prior);
            }
        }
    }

    private async Task<HashSet<Guid>> GetPmoNotificationRecipientIdsAsync(CancellationToken ct)
    {
        var recipients = new HashSet<Guid>();
        var pmoEmps = await db.Employees
            .AsNoTracking()
            .Where(e => e.DeletedAtUtc == null &&
                ((e.Role != null && e.Role.Contains("PMO")) ||
                 (e.SubDepartment != null && e.SubDepartment.ToLower().Contains("pmo"))))
            .Select(e => e.Id)
            .ToListAsync(ct);
        foreach (var id in pmoEmps) recipients.Add(id);

        var pmoUsers = await db.Users
            .AsNoTracking()
            .Include(u => u.Role)
            .Where(u => u.IsActive && u.DeletedAtUtc == null && u.Role != null && u.Role.Name.ToUpper() == "PMO")
            .Select(u => u.EmployeeId)
            .ToListAsync(ct);
        foreach (var empIdStr in pmoUsers)
        {
            if (Guid.TryParse(empIdStr, out var empGuid)) recipients.Add(empGuid);
        }

        return recipients;
    }

    private async Task<Employee?> FindCurrentEmployeeAsync(CancellationToken ct)
    {
        if (currentUser.UserId is Guid userId)
        {
            var empById = await db.Employees
                .AsNoTracking()
                .FirstOrDefaultAsync(e => e.Id == userId && e.DeletedAtUtc == null, ct);
            if (empById != null) return empById;

            var empByUserId = await db.Employees
                .AsNoTracking()
                .FirstOrDefaultAsync(e => e.UserId == userId && e.DeletedAtUtc == null, ct);
            if (empByUserId != null) return empByUserId;
        }

        if (!string.IsNullOrWhiteSpace(currentUser.Email))
        {
            var normalized = currentUser.Email.Trim().ToLowerInvariant();
            var empByEmail = await db.Employees
                .AsNoTracking()
                .FirstOrDefaultAsync(e =>
                    e.DeletedAtUtc == null &&
                    ((e.WorkEmail != null && e.WorkEmail.ToLower() == normalized) ||
                     (e.PersonalEmail != null && e.PersonalEmail.ToLower() == normalized) ||
                     (e.EmployeeCode != null && e.EmployeeCode.ToLower() == normalized) ||
                     (e.EmployeeCode != null && normalized.Contains(e.EmployeeCode.ToLower()))), ct);
            if (empByEmail != null) return empByEmail;

            var user = await db.Users
                .AsNoTracking()
                .FirstOrDefaultAsync(u => u.Email.ToLower() == normalized && u.DeletedAtUtc == null, ct);
            if (user != null)
            {
                var empByUser = await db.Employees
                    .AsNoTracking()
                    .FirstOrDefaultAsync(e => (e.UserId == user.Id || e.Id == user.Id) && e.DeletedAtUtc == null, ct);
                if (empByUser != null) return empByUser;
            }
        }

        return null;
    }

    private static void TrySyncAllocationRequestToOtherDatabase(ProjectResourceAllocationRequest req)
    {
        if (DatabaseSyncHelper.IsPrimaryPmsUat) return;
        try
        {
            using var conn = new Npgsql.NpgsqlConnection("Host=127.0.0.1;Port=5432;Database=pms_uat;Username=postgres;Password=123;Timeout=2;Include Error Detail=true");
            conn.Open();

            using var cmd = conn.CreateCommand();
            cmd.CommandText = @"
                INSERT INTO project.tbl_resource_allocation_requests
                (""Id"", ""ProjectId"", ""EmployeeId"", ""DepartmentId"", ""SubDepartment"", ""AllocationStartDate"", ""AllocationEndDate"", ""Billability"", ""IsTeamLead"", ""ResourceType"", ""IsShadowTeam"", ""Status"", ""RequestedByEmployeeId"", ""RequestedByName"", ""ApproverEmployeeId"", ""ApproverName"", ""CommentsJson"", ""HistoryJson"", ""CreatedAtUtc"", ""UpdatedAtUtc"")
                VALUES (@id, @pid, @eid, @did, @subdept, @sdate, @edate, @bill, @lead, @rtype, @shadow, @stat, @reqid, @reqname, @appid, @appname, @cmts, @hist, @created, @updated)
                ON CONFLICT (""Id"") DO UPDATE SET ""Status"" = EXCLUDED.""Status"", ""ApproverEmployeeId"" = EXCLUDED.""ApproverEmployeeId"", ""ApproverName"" = EXCLUDED.""ApproverName"", ""CommentsJson"" = EXCLUDED.""CommentsJson"", ""HistoryJson"" = EXCLUDED.""HistoryJson"", ""UpdatedAtUtc"" = EXCLUDED.""UpdatedAtUtc"";";

            cmd.Parameters.AddWithValue("id", req.Id);
            cmd.Parameters.AddWithValue("pid", req.ProjectId);
            cmd.Parameters.AddWithValue("eid", req.EmployeeId);
            cmd.Parameters.AddWithValue("did", (object?)req.DepartmentId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("subdept", (object?)req.SubDepartment ?? DBNull.Value);
            cmd.Parameters.AddWithValue("sdate", req.AllocationStartDate.ToDateTime(TimeOnly.MinValue));
            cmd.Parameters.AddWithValue("edate", req.AllocationEndDate.ToDateTime(TimeOnly.MinValue));
            cmd.Parameters.AddWithValue("bill", req.Billability);
            cmd.Parameters.AddWithValue("lead", req.IsTeamLead);
            cmd.Parameters.AddWithValue("rtype", req.ResourceType);
            cmd.Parameters.AddWithValue("shadow", req.IsShadowTeam);
            cmd.Parameters.AddWithValue("stat", req.Status);
            cmd.Parameters.AddWithValue("reqid", (object?)req.RequestedByEmployeeId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("reqname", (object?)req.RequestedByName ?? DBNull.Value);
            cmd.Parameters.AddWithValue("appid", (object?)req.ApproverEmployeeId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("appname", (object?)req.ApproverName ?? DBNull.Value);
            cmd.Parameters.AddWithValue("cmts", (object?)req.CommentsJson ?? DBNull.Value);
            cmd.Parameters.AddWithValue("hist", (object?)req.HistoryJson ?? DBNull.Value);
            cmd.Parameters.AddWithValue("created", req.CreatedAtUtc);
            cmd.Parameters.AddWithValue("updated", (object?)req.UpdatedAtUtc ?? DBNull.Value);
            cmd.ExecuteNonQuery();
        }
        catch
        {
            // Best effort
        }
    }

    private static void TrySyncTeamMemberToOtherDatabase(ProjectTeamMember m)
    {
        if (DatabaseSyncHelper.IsPrimaryPmsUat) return;
        try
        {
            using var conn = new Npgsql.NpgsqlConnection("Host=127.0.0.1;Port=5432;Database=pms_uat;Username=postgres;Password=123;Timeout=2;Include Error Detail=true");
            conn.Open();

            using var cmd = conn.CreateCommand();
            cmd.CommandText = @"
                INSERT INTO project.tbl_project_team_members
                (""Id"", ""ProjectId"", ""EmployeeId"", ""DepartmentId"", ""SubDepartment"", ""AllocationStartDate"", ""AllocationEndDate"", ""Billability"", ""IsTeamLead"", ""ResourceType"", ""IsShadowTeam"", ""MemberRole"", ""CreatedAtUtc"", ""DeletedAtUtc"", ""UpdatedAtUtc"")
                VALUES (@id, @pid, @eid, @did, @subdept, @sdate, @edate, @bill, @lead, @rtype, @shadow, @role, @created, @deleted, @updated)
                ON CONFLICT (""Id"") DO UPDATE SET
                    ""AllocationEndDate"" = EXCLUDED.""AllocationEndDate"",
                    ""DeletedAtUtc"" = EXCLUDED.""DeletedAtUtc"",
                    ""UpdatedAtUtc"" = EXCLUDED.""UpdatedAtUtc"";";

            cmd.Parameters.AddWithValue("id", m.Id);
            cmd.Parameters.AddWithValue("pid", m.ProjectId);
            cmd.Parameters.AddWithValue("eid", m.EmployeeId);
            cmd.Parameters.AddWithValue("did", (object?)m.DepartmentId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("subdept", (object?)m.SubDepartment ?? DBNull.Value);
            cmd.Parameters.AddWithValue("sdate", m.AllocationStartDate.ToDateTime(TimeOnly.MinValue));
            cmd.Parameters.AddWithValue("edate", m.AllocationEndDate.ToDateTime(TimeOnly.MinValue));
            cmd.Parameters.AddWithValue("bill", m.Billability);
            cmd.Parameters.AddWithValue("lead", m.IsTeamLead);
            cmd.Parameters.AddWithValue("rtype", m.ResourceType);
            cmd.Parameters.AddWithValue("shadow", m.IsShadowTeam);
            cmd.Parameters.AddWithValue("role", m.MemberRole);
            cmd.Parameters.AddWithValue("created", m.CreatedAtUtc);
            cmd.Parameters.AddWithValue("deleted", (object?)m.DeletedAtUtc ?? DBNull.Value);
            cmd.Parameters.AddWithValue("updated", (object?)m.UpdatedAtUtc ?? DBNull.Value);
            cmd.ExecuteNonQuery();
        }
        catch
        {
            // Best effort
        }
    }

    private static void TrySyncNotificationsToOtherDatabase(
        IReadOnlyList<ActionNotification> notifications,
        string? relatedTask = null,
        string? newStatus = null)
    {
        if (DatabaseSyncHelper.IsPrimaryPmsUat) return;
        try
        {
            using var conn = new Npgsql.NpgsqlConnection("Host=127.0.0.1;Port=5432;Database=pms_uat;Username=postgres;Password=123;Timeout=2;Include Error Detail=true");
            conn.Open();

            if (!string.IsNullOrWhiteSpace(relatedTask) && !string.IsNullOrWhiteSpace(newStatus))
            {
                using var updateCmd = conn.CreateCommand();
                updateCmd.CommandText = "UPDATE action.tbl_notifications SET \"Status\" = @stat WHERE \"RelatedTask\" = @task AND \"DeletedAtUtc\" IS NULL";
                updateCmd.Parameters.AddWithValue("stat", newStatus);
                updateCmd.Parameters.AddWithValue("task", relatedTask);
                updateCmd.ExecuteNonQuery();
            }

            foreach (var n in notifications)
            {
                using var cmd = conn.CreateCommand();
                cmd.CommandText = @"
                    INSERT INTO action.tbl_notifications 
                    (""Id"", ""RecipientEmployeeId"", ""ProjectId"", ""ProjectCode"", ""ProjectName"", ""Title"", ""Type"", ""Priority"", ""Status"", ""Unread"", ""RaisedByName"", ""RelatedTask"", ""HistoryJson"", ""CommentsJson"", ""CreatedAtUtc"")
                    VALUES (@id, @recip, @pid, @pcode, @pname, @title, @type, @pri, @stat, @unread, @raised, @task, @hist, @comments, @created)
                    ON CONFLICT (""Id"") DO UPDATE SET ""Status"" = EXCLUDED.""Status"", ""HistoryJson"" = EXCLUDED.""HistoryJson"", ""CommentsJson"" = EXCLUDED.""CommentsJson"";";

                cmd.Parameters.AddWithValue("id", n.Id);
                cmd.Parameters.AddWithValue("recip", n.RecipientEmployeeId);
                cmd.Parameters.AddWithValue("pid", (object?)n.ProjectId ?? DBNull.Value);
                cmd.Parameters.AddWithValue("pcode", (object?)n.ProjectCode ?? DBNull.Value);
                cmd.Parameters.AddWithValue("pname", (object?)n.ProjectName ?? DBNull.Value);
                cmd.Parameters.AddWithValue("title", n.Title);
                cmd.Parameters.AddWithValue("type", n.Type);
                cmd.Parameters.AddWithValue("pri", n.Priority);
                cmd.Parameters.AddWithValue("stat", n.Status);
                cmd.Parameters.AddWithValue("unread", n.Unread);
                cmd.Parameters.AddWithValue("raised", (object?)n.RaisedByName ?? DBNull.Value);
                cmd.Parameters.AddWithValue("task", (object?)n.RelatedTask ?? DBNull.Value);
                cmd.Parameters.AddWithValue("hist", n.HistoryJson);
                cmd.Parameters.AddWithValue("comments", (object?)n.CommentsJson ?? "[]");
                cmd.Parameters.AddWithValue("created", n.CreatedAtUtc);
                cmd.ExecuteNonQuery();
            }
        }
        catch
        {
            // Best effort
        }
    }

    public async Task<EmployeeWorkloadDto> GetEmployeeWorkloadAsync(
        Guid employeeId,
        Guid? projectId = null,
        CancellationToken ct = default)
    {
        var emp = await db.Employees
            .AsNoTracking()
            .Include(e => e.Designation)
            .Include(e => e.Department)
            .FirstOrDefaultAsync(e => e.Id == employeeId && e.DeletedAtUtc == null, ct);

        var employeeName = emp is null ? "Unknown Resource" : FullName(emp);
        var employeeCode = emp?.EmployeeCode;
        var role = emp?.Designation?.Name ?? emp?.Department?.Name ?? "Team Member";
        var email = emp?.WorkEmail;

        // 1. Assigned Tasks from tbl_project_task_assignments
        var taskAssignmentsQuery = db.ProjectTaskAssignments
            .AsNoTracking()
            .Include(a => a.Task)
                .ThenInclude(t => t!.Project)
            .Where(a => a.EmployeeId == employeeId && a.IsActive && a.DeletedAtUtc == null && a.Task != null && a.Task.DeletedAtUtc == null);

        if (projectId.HasValue)
        {
            taskAssignmentsQuery = taskAssignmentsQuery.Where(a => a.Task!.ProjectId == projectId.Value);
        }

        var taskAssignments = await taskAssignmentsQuery.ToListAsync(ct);

        // 2. Assigned Tasks from tbl_bucket_tasks
        var bucketTasksQuery = db.BucketTasks
            .AsNoTracking()
            .Where(b => b.EmployeeId == employeeId && b.DeletedAtUtc == null);

        if (projectId.HasValue)
        {
            bucketTasksQuery = bucketTasksQuery.Where(b => b.ProjectId == projectId.Value);
        }

        var bucketTasks = await bucketTasksQuery.ToListAsync(ct);

        var tasks = new List<EmployeeAssignedTaskDto>();
        var seenTaskIds = new HashSet<Guid>();

        foreach (var a in taskAssignments)
        {
            if (a.Task == null || seenTaskIds.Contains(a.TaskId)) continue;
            seenTaskIds.Add(a.TaskId);
            tasks.Add(new EmployeeAssignedTaskDto(
                a.TaskId,
                a.Task.Title,
                a.Task.ProjectId,
                a.Task.Project?.Name ?? "Project",
                a.Task.Stage ?? "Ready to Start",
                a.Task.Progress,
                a.Task.Priority ?? "Medium",
                a.Role,
                a.Task.PlannedStartDate,
                a.Task.PlannedEndDate,
                a.Task.PlannedEndDate
            ));
        }

        foreach (var b in bucketTasks)
        {
            if (seenTaskIds.Contains(b.TaskId)) continue;
            seenTaskIds.Add(b.TaskId);
            tasks.Add(new EmployeeAssignedTaskDto(
                b.TaskId,
                b.TaskTitle,
                b.ProjectId,
                b.ProjectName,
                b.Status ?? "Ready to Start",
                string.Equals(b.Status, "Completed", StringComparison.OrdinalIgnoreCase) ? 100 : 0,
                b.Priority ?? "Medium",
                "Assigned",
                b.ActualStartDate,
                b.DueDate,
                b.DueDate
            ));
        }

        // 3. Assigned Projects from tbl_project_team_members
        var teamMemberships = await db.ProjectTeamMembers
            .AsNoTracking()
            .Include(m => m.Project)
            .Where(m => m.EmployeeId == employeeId && m.DeletedAtUtc == null && m.Project != null && m.Project.DeletedAtUtc == null)
            .OrderBy(m => m.AllocationStartDate)
            .ToListAsync(ct);

        // 4. Assigned Projects from tbl_projects (PM, SPM, TL)
        var leadershipProjects = await db.Projects
            .AsNoTracking()
            .Where(p => (p.ProjectManagerId == employeeId || p.TeamLeadId == employeeId) && p.DeletedAtUtc == null)
            .ToListAsync(ct);

        var projectsList = new List<EmployeeAssignedProjectDto>();
        var seenProjectKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var m in teamMemberships)
        {
            if (m.Project == null) continue;
            var projectRole = m.IsTeamLead ? "Team Lead" : (m.MemberRole ?? "Team Member");
            var key = $"{m.ProjectId}-{projectRole}";
            if (seenProjectKeys.Contains(key)) continue;
            seenProjectKeys.Add(key);

            projectsList.Add(new EmployeeAssignedProjectDto(
                m.ProjectId,
                m.Project.Name,
                m.Project.Status,
                projectRole,
                m.AllocationStartDate,
                m.AllocationEndDate,
                m.Billability,
                m.ResourceType
            ));
        }

        foreach (var lp in leadershipProjects)
        {
            if (lp.ProjectManagerId == employeeId)
            {
                var key = $"{lp.Id}-Project Manager";
                if (!seenProjectKeys.Contains(key))
                {
                    seenProjectKeys.Add(key);
                    projectsList.Add(new EmployeeAssignedProjectDto(
                        lp.Id,
                        lp.Name,
                        lp.Status,
                        "Project Manager",
                        lp.StartDate,
                        lp.EndDate,
                        "Billable",
                        "Dedicated"
                    ));
                }
            }

            if (lp.TeamLeadId == employeeId)
            {
                var key = $"{lp.Id}-Team Lead";
                if (!seenProjectKeys.Contains(key))
                {
                    seenProjectKeys.Add(key);
                    projectsList.Add(new EmployeeAssignedProjectDto(
                        lp.Id,
                        lp.Name,
                        lp.Status,
                        "Team Lead",
                        lp.StartDate,
                        lp.EndDate,
                        "Billable",
                        "Dedicated"
                    ));
                }
            }
        }

        return new EmployeeWorkloadDto(
            employeeId,
            employeeName,
            employeeCode,
            role,
            email,
            tasks,
            projectsList
        );
    }

    public async Task<int> ProcessPendingAllocationEodRemindersAsync(
        DateTime? utcNow = null,
        CancellationToken ct = default)
    {
        var nowUtc = utcNow ?? DateTime.UtcNow;
        var ist = ResolveIstTimeZone();
        var todayIst = TimeZoneInfo.ConvertTimeFromUtc(nowUtc, ist).Date;

        var pendingRequests = await db.ProjectResourceAllocationRequests
            .Include(r => r.Project)
            .Include(r => r.Employee)
            .Where(r => r.DeletedAtUtc == null && r.Status == "Pending" && r.CreatedAtUtc <= nowUtc)
            .OrderBy(r => r.CreatedAtUtc)
            .ToListAsync(ct);

        if (pendingRequests.Count == 0)
        {
            return 0;
        }

        var activeEmployeeIds = await db.Employees
            .AsNoTracking()
            .Where(e => e.DeletedAtUtc == null)
            .Select(e => e.Id)
            .ToHashSetAsync(ct);

        var createdNotifs = new List<ActionNotification>();
        var remindedCount = 0;

        foreach (var req in pendingRequests)
        {
            if (!ShouldSendAllocationEodReminder(req.Status, req.CreatedAtUtc, req.LastEodReminderSentAtUtc, nowUtc, ist))
            {
                continue;
            }

            var targetApproverId = req.ApproverEmployeeId.HasValue && req.ApproverEmployeeId.Value != Guid.Empty
                ? req.ApproverEmployeeId.Value
                : (req.Employee?.ReportingManagerId ?? Guid.Empty);

            if (targetApproverId == Guid.Empty || !activeEmployeeIds.Contains(targetApproverId))
            {
                continue;
            }

            var projName = req.Project?.Name ?? "Project";
            var candidateName = req.Employee != null ? FullName(req.Employee) : "Resource";
            var approverLabel = !string.IsNullOrWhiteSpace(req.ApproverName) ? req.ApproverName! : "Reporting Manager";
            var allocTaskCode = $"ALLOC-{req.Id.ToString()[..8].ToUpper()}";
            var durationStr = $"{req.AllocationStartDate:dd/MM/yyyy} to {req.AllocationEndDate:dd/MM/yyyy}";
            var requesterDisplay = !string.IsNullOrWhiteSpace(req.RequestedByName) ? req.RequestedByName! : "Requester";

            var notif = new ActionNotification
            {
                Id = Guid.NewGuid(),
                RecipientEmployeeId = targetApproverId,
                ProjectId = req.ProjectId,
                ProjectCode = req.Project?.ProjectCode,
                ProjectName = projName,
                Title = $"EOD Reminder: Resource allocation approval pending for {candidateName} ({projName})",
                Type = "Resource Allocation Reminder",
                Priority = "High",
                Status = "Pending",
                Unread = true,
                RaisedByEmployeeId = req.RequestedByEmployeeId,
                RaisedByName = "System / EOD Reminder",
                RelatedTask = allocTaskCode,
                CreatedAtUtc = nowUtc,
                HistoryJson = JsonSerializer.Serialize(new[]
                {
                    new
                    {
                        action = $"EOD Reminder: Resource allocation request for {candidateName} ({req.ResourceType}, {req.Billability}, Duration: {durationStr}) on {projName} (requested by {requesterDisplay}) is still Pending. Please approve or reject it in Action Center.",
                        date = TimeZoneInfo.ConvertTimeFromUtc(nowUtc, ist).ToString("yyyy-MM-dd"),
                        time = TimeZoneInfo.ConvertTimeFromUtc(nowUtc, ist).ToString("HH:mm:ss"),
                        by = "System / EOD Reminder",
                        status = "Pending"
                    }
                })
            };

            db.ActionNotifications.Add(notif);
            createdNotifs.Add(notif);

            if (!req.ApproverEmployeeId.HasValue || req.ApproverEmployeeId.Value == Guid.Empty)
            {
                req.ApproverEmployeeId = targetApproverId;
            }
            req.LastEodReminderSentAtUtc = nowUtc;
            req.UpdatedAtUtc = nowUtc;
            req.HistoryJson = AppendHistory(req.HistoryJson, new
            {
                status = req.Status,
                at = nowUtc.ToString("o"),
                updatedBy = "System / EOD Reminder",
                comment = $"EOD reminder sent to {approverLabel} for pending status ({todayIst:dd-MM-yyyy})."
            });

            remindedCount++;
        }

        if (remindedCount > 0)
        {
            await db.SaveChangesAsync(ct);
            TrySyncNotificationsToOtherDatabase(createdNotifs);
        }

        return remindedCount;
    }

    internal static bool ShouldTreatAsDirectReportImmediateApproval(
        bool requireReportingManagerApproval,
        Guid? requesterId,
        Guid? reportingManagerId)
        => !requireReportingManagerApproval
           && requesterId.HasValue
           && reportingManagerId.HasValue
           && reportingManagerId.Value == requesterId.Value;

    internal static bool ShouldSendAllocationEodReminder(
        string? status,
        DateTime createdAtUtc,
        DateTime? lastEodReminderSentAtUtc,
        DateTime nowUtc,
        TimeZoneInfo? timeZone = null)
    {
        if (!string.Equals(status?.Trim(), "Pending", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (createdAtUtc > nowUtc)
        {
            return false;
        }

        var tz = timeZone ?? ResolveIstTimeZone();
        var todayLocal = TimeZoneInfo.ConvertTimeFromUtc(nowUtc, tz).Date;

        if (lastEodReminderSentAtUtc.HasValue)
        {
            var lastSentLocalDate = TimeZoneInfo.ConvertTimeFromUtc(lastEodReminderSentAtUtc.Value, tz).Date;
            if (lastSentLocalDate >= todayLocal)
            {
                return false;
            }
        }

        return true;
    }

    private static TimeZoneInfo ResolveIstTimeZone()
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById("Asia/Kolkata"); }
        catch
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById("India Standard Time"); }
            catch
            {
                return TimeZoneInfo.CreateCustomTimeZone("IST", TimeSpan.FromHours(5.5), "India Standard Time", "IST");
            }
        }
    }

}

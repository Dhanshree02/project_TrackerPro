namespace PMS.API.Modules.Projects.DTOs;

public sealed record ProjectTeamMemberDto(
    Guid Id,
    Guid ProjectId,
    Guid EmployeeId,
    string EmployeeName,
    string EmployeeCode,
    string? EmployeeEmail,
    string? EmployeeRole,
    Guid? DepartmentId,
    string? Department,
    string? SubDepartment,
    DateOnly AllocationStartDate,
    DateOnly AllocationEndDate,
    string Billability,
    bool IsTeamLead,
    string ResourceType,
    bool IsShadowTeam,
    string MemberRole,
    DateTime CreatedAtUtc,
    DateTime? UpdatedAtUtc,
    DateTime? DeletedAtUtc = null,
    bool IsActive = true,
    bool IsCurrentlyWorking = true);

/// <summary>Employee eligible for Project Team / Shadow Team Add Resource.</summary>
public sealed record ProjectTeamCandidateDto(
    Guid Id,
    string EmployeeCode,
    string FullName,
    string WorkEmail,
    string? Role,
    string? Designation,
    Guid? DepartmentId,
    string? Department,
    string? SubDepartment,
    bool IsDirectReport = false);

/// <summary>
/// Another project's team booking for the person being added.
/// ResourceType is "Dedicated" or "Shared Resource".
/// </summary>
public sealed record EmployeeAllocationBookingDto(
    Guid ProjectId,
    string ProjectName,
    DateOnly StartDate,
    DateOnly EndDate,
    string ResourceType);

public sealed record CreateProjectTeamMemberRequest(
    Guid EmployeeId,
    DateOnly AllocationStartDate,
    DateOnly AllocationEndDate,
    string Billability = "Billable",
    bool IsTeamLead = false,
    string ResourceType = "Dedicated",
    bool IsShadowTeam = false);

public sealed record UpdateProjectTeamMemberRequest(
    DateOnly? AllocationStartDate = null,
    DateOnly? AllocationEndDate = null,
    string? Billability = null,
    bool? IsTeamLead = null,
    string? ResourceType = null);

/// <summary>
/// Replaces the Project Manager list, the Senior Project Manager list, or both.
/// A null list leaves that role unchanged. An empty list clears it.
/// </summary>
public sealed record SetProjectLeadershipRequest(
    IReadOnlyList<Guid>? ProjectManagerIds = null,
    IReadOnlyList<Guid>? SeniorProjectManagerIds = null);

public sealed record EmployeeWorkloadDto(
    Guid EmployeeId,
    string EmployeeName,
    string? EmployeeCode,
    string? Role,
    string? Email,
    IReadOnlyList<EmployeeAssignedTaskDto> AssignedTasks,
    IReadOnlyList<EmployeeAssignedProjectDto> AssignedProjects);

public sealed record EmployeeAssignedTaskDto(
    Guid TaskId,
    string TaskTitle,
    Guid ProjectId,
    string ProjectName,
    string Stage,
    int Progress,
    string Priority,
    string? Role,
    DateOnly? PlannedStartDate,
    DateOnly? PlannedEndDate,
    DateOnly? DueDate);

public sealed record EmployeeAssignedProjectDto(
    Guid ProjectId,
    string ProjectName,
    string ProjectStatus,
    string Role,
    DateOnly? AllocationStartDate,
    DateOnly? AllocationEndDate,
    string? Billability,
    string? ResourceType);

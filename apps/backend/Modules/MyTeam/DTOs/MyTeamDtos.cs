namespace PMS.API.Modules.MyTeam.DTOs;

public sealed record TeamCompanyHolidayDto(
    Guid Id,
    DateOnly Date,
    string Name);

public sealed record TeamCalendarDto(
    IReadOnlyList<TeamMemberDto> Members,
    IReadOnlyList<TeamDayEntryDto> Entries,
    IReadOnlyList<TeamMemberScheduleDto> Schedules,
    IReadOnlyList<TeamCompanyHolidayDto>? CompanyHolidays = null,
    bool IsPeerTeam = false,
    bool HasDirectReports = false);

public sealed record TeamMemberDto(
    Guid Id,
    string Name,
    string Initials,
    string Designation,
    string Department,
    /// <summary>On Floor Role name from <c>resource.tbl_onfloorrole</c>.</summary>
    string? JobRoleName,
    /// <summary>FK to <c>resource.tbl_onfloorrole.Id</c>.</summary>
    Guid? JobRoleId = null,
    bool DirectReport = true,
    string? EmployeeCode = null,
    string? ReportingManagerName = null,
    string? Status = null,
    string? AllocationStatus = null,
    string? AllocationType = null,
    DateOnly? AllocationStartDate = null,
    DateOnly? AllocationEndDate = null,
    string? AllocatedProjectName = null,
    IReadOnlyList<TeamMemberAllocationDto>? Allocations = null,
    Guid? ReportingManagerId = null);

public sealed record TeamMemberAllocationDto(
    Guid ProjectId,
    string ProjectName,
    string AllocationType,
    DateOnly AllocationStartDate,
    DateOnly AllocationEndDate,
    string Billability,
    string MemberRole);

public sealed record TeamDayEntryDto(
    Guid EmployeeId,
    DateOnly Date,
    string? Attendance,
    string? Shift);

public sealed record TeamMemberScheduleDto(
    Guid EmployeeId,
    IReadOnlyList<short> WorkingDays,
    string? Notes,
    IReadOnlyList<TeamHolidayDto> Holidays);

public sealed record TeamHolidayDto(DateOnly Date, string Name, string? Comment);

public sealed record UpsertTeamDaysRequest(
    Guid EmployeeId,
    IReadOnlyList<DateOnly> Dates,
    string? Attendance,
    string? Shift);

public sealed record SaveTeamScheduleRequest(
    IReadOnlyList<short> WorkingDays,
    string? Notes,
    IReadOnlyList<TeamHolidayInput> Holidays);

public sealed record TeamHolidayInput(DateOnly Date, string Name, string? Comment);

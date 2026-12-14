using PMS.API.Modules.Resources.DTOs;
using PMS.API.Shared.Common.Wrappers;

namespace PMS.API.Modules.Resources.Services;

public interface IEmployeeService
{
    Task<PagedResult<EmployeeListItemDto>> GetEmployeesAsync(
        int page,
        int perPage,
        string? search,
        Guid? departmentId,
        Guid? designationId,
        string? status,
        string? onFloorRole = null,
        string? role = null,
        CancellationToken ct = default);

    Task<EmployeeDetailDto?> GetEmployeeAsync(string idOrCode, CancellationToken ct = default);

    Task<EmployeeDetailDto> CreateEmployeeAsync(CreateEmployeeRequest request, CancellationToken ct = default);

    Task<EmployeeDetailDto> CreateEmployeeAsync(CreateEmployeeRequest request, bool checkIdentity, CancellationToken ct = default);

    Task<string> GetNextEmployeeCodeAsync(bool isIntern, CancellationToken ct = default);

    Task<EmployeeDetailDto?> UpdateEmployeeAsync(string idOrCode, UpdateEmployeeRequest request, CancellationToken ct = default);

    Task<SetEmployeeLoginAccessResult> SetLoginAccessManyAsync(SetEmployeeLoginAccessRequest request, CancellationToken ct = default);

    Task<byte[]> GetBulkSampleExcelAsync(CancellationToken ct = default);

    Task<EmployeeBulkUploadResult> BulkUploadAsync(Stream stream, CancellationToken ct = default);

    Task<EmployeeBulkUploadResult> BulkUploadAsync(Stream stream, string? originalFileName, CancellationToken ct = default);

    Task<ExitedEmployeeDto?> OffboardEmployeeAsync(string idOrCode, OffboardEmployeeRequest request, CancellationToken ct = default);

    Task<PagedResult<ExitedEmployeeDto>> GetExitedEmployeesAsync(int page, int perPage, string? search, CancellationToken ct = default);

    Task<IReadOnlyList<MetaOptionDto>> GetDepartmentsAsync(CancellationToken ct = default);

    Task<IReadOnlyList<MetaOptionDto>> GetDesignationsAsync(Guid? departmentId, CancellationToken ct = default);

    Task<IReadOnlyList<MetaOptionDto>> GetNationalitiesAsync(CancellationToken ct = default);

    Task<IReadOnlyList<MetaOptionDto>> GetJobRolesAsync(Guid? designationId, CancellationToken ct = default);

    Task<IReadOnlyList<MetaOptionDto>> GetSalaryBandsAsync(CancellationToken ct = default);

    Task<IReadOnlyList<MetaOptionDto>> GetEmailDomainsAsync(CancellationToken ct = default);

    Task<IReadOnlyList<MetaOptionDto>> GetReportingManagersAsync(
        Guid? departmentId = null,
        Guid? designationId = null,
        string? subDepartment = null,
        string? excludeEmployeeCode = null,
        CancellationToken ct = default);

    Task<IReadOnlyList<MetaOptionDto>> GetReportingManagerCatalogAsync(CancellationToken ct = default);

    Task<ReportingManagerEligibilityDto> GetReportingManagerEligibilityAsync(
        Guid? departmentId,
        Guid? designationId,
        string? subDepartment,
        string? excludeEmployeeCode = null,
        CancellationToken ct = default);

    Task<IReadOnlyList<ReportingHierarchyRuleDto>> GetReportingHierarchyRulesAsync(CancellationToken ct = default);

    Task<IReadOnlyList<MetaOptionDto>> GetBusinessUnitsAsync(CancellationToken ct = default);

    Task<IReadOnlyList<MetaOptionDto>> GetWorkLocationsAsync(CancellationToken ct = default);

    Task<IReadOnlyList<MetaOptionDto>> GetOfficesAsync(Guid? workLocationId = null, CancellationToken ct = default);

    Task<IReadOnlyList<MetaOptionDto>> GetEmployeeStatusesAsync(
        bool onboardingOnly = false,
        bool offboardOnly = false,
        CancellationToken ct = default);

    Task<MetaOptionDto> CreateDepartmentAsync(string name, CancellationToken ct = default);

    Task<MetaOptionDto> CreateDesignationAsync(string name, Guid departmentId, Guid? defaultRoleId = null, CancellationToken ct = default);

    Task<MetaOptionDto> CreateJobRoleAsync(string name, Guid designationId, CancellationToken ct = default);

    Task<MetaOptionDto> CreateReportingManagerAsync(string name, string? designation = null, CancellationToken ct = default);

    Task<MetaOptionDto> CreateBusinessUnitAsync(string name, CancellationToken ct = default);

    Task<MetaOptionDto> CreateWorkLocationAsync(string name, CancellationToken ct = default);

    Task<MetaOptionDto> CreateOfficeAsync(string name, Guid? workLocationId = null, CancellationToken ct = default);

    Task<IReadOnlyList<EmployeeLookupDto>> LookupEmployeesAsync(IReadOnlyList<Guid> ids, CancellationToken ct = default);

    Task<IReadOnlyList<MetaOptionDto>> GetCertificationsAsync(CancellationToken ct = default);
    Task<MetaOptionDto> CreateCertificationAsync(string name, CancellationToken ct = default);

    Task<IReadOnlyList<MetaOptionDto>> GetGraduationDegreesAsync(CancellationToken ct = default);
    Task<MetaOptionDto> CreateGraduationDegreeAsync(string name, CancellationToken ct = default);

    Task<IReadOnlyList<MetaOptionDto>> GetPostGraduationDegreesAsync(CancellationToken ct = default);
    Task<MetaOptionDto> CreatePostGraduationDegreeAsync(string name, CancellationToken ct = default);

    Task<EmployeeLookupDto?> GetEmployeeSummaryAsync(string idOrCode, CancellationToken ct = default);

    Task<IReadOnlyList<EmployeeActivityLogDto>> GetEmployeeLogsAsync(string idOrCode, CancellationToken ct = default);
}

using Microsoft.AspNetCore.Mvc;
using PMS.API.Infrastructure.Authorization;
using PMS.API.Modules.Resources.DTOs;
using PMS.API.Modules.Resources.Services;
using PMS.API.Shared.Common.Wrappers;
using PMS.API.Shared.Constants;

namespace PMS.API.Modules.Resources.Controllers;

[ApiController]
[Route("api/v1/employees")]
public class EmployeesController(IEmployeeService employees) : ControllerBase
{
    [HttpGet]
    [RequireRbac("employee-directory", RbacAccessType.View, "resources", "projects", "project-detail", "team-dashboard", "my-reportees", "all-employees", "timesheets", "action-centre", "action-center", RbacCatalogCodes.MyTeamTab, "6055ce3c-b466-4354-ba9a-b4c309111e9d")]
    public async Task<ActionResult<ApiResponse<PagedResult<EmployeeListItemDto>>>> List(
        [FromQuery] int page = 1,
        [FromQuery] int perPage = 20,
        [FromQuery] string? search = null,
        [FromQuery] Guid? departmentId = null,
        [FromQuery] Guid? designationId = null,
        [FromQuery] string? status = null,
        [FromQuery] string? onFloorRole = null,
        [FromQuery] string? role = null,
        CancellationToken ct = default)
    {
        page = Math.Max(1, page);
        perPage = Math.Clamp(perPage, 1, 500);
        var result = await employees.GetEmployeesAsync(page, perPage, search, departmentId, designationId, status, onFloorRole, role, ct);
        return Ok(ApiResponse<PagedResult<EmployeeListItemDto>>.Ok(result, new ApiMeta
        {
            Total = result.Total,
            Page = result.Page,
            PerPage = result.PerPage,
            TotalPages = result.TotalPages,
        }));
    }

    [HttpGet("exited")]
    [RequireRbac("exit-summary", RbacAccessType.View, "resources")]
    public async Task<ActionResult<ApiResponse<PagedResult<ExitedEmployeeDto>>>> Exited(
        [FromQuery] int page = 1,
        [FromQuery] int perPage = 20,
        [FromQuery] string? search = null,
        CancellationToken ct = default)
    {
        page = Math.Max(1, page);
        perPage = Math.Clamp(perPage, 1, 100);
        var result = await employees.GetExitedEmployeesAsync(page, perPage, search, ct);
        return Ok(ApiResponse<PagedResult<ExitedEmployeeDto>>.Ok(result, new ApiMeta
        {
            Total = result.Total,
            Page = result.Page,
            PerPage = result.PerPage,
            TotalPages = result.TotalPages,
        }));
    }

    [HttpGet("lookup")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<EmployeeLookupDto>>>> Lookup(
        [FromQuery] Guid[] ids,
        CancellationToken ct)
    {
        return Ok(ApiResponse<IReadOnlyList<EmployeeLookupDto>>.Ok(
            await employees.LookupEmployeesAsync(ids, ct)));
    }

    [HttpGet("meta/departments")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<MetaOptionDto>>>> Departments(CancellationToken ct)
    {
        return Ok(ApiResponse<IReadOnlyList<MetaOptionDto>>.Ok(await employees.GetDepartmentsAsync(ct)));
    }

    [HttpPost("meta/departments")]
    public async Task<ActionResult<ApiResponse<MetaOptionDto>>> CreateDepartment(
        CreateCatalogItemRequest request,
        CancellationToken ct)
    {
        var created = await employees.CreateDepartmentAsync(request.Name, ct);
        return Ok(ApiResponse<MetaOptionDto>.Ok(created));
    }

    [HttpGet("meta/designations")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<MetaOptionDto>>>> Designations(
        [FromQuery] Guid? departmentId,
        CancellationToken ct)
    {
        return Ok(ApiResponse<IReadOnlyList<MetaOptionDto>>.Ok(
            await employees.GetDesignationsAsync(departmentId, ct)));
    }

    [HttpPost("meta/designations")]
    public async Task<ActionResult<ApiResponse<MetaOptionDto>>> CreateDesignation(
        CreateCatalogItemRequest request,
        CancellationToken ct)
    {
        if (request.ParentId is not Guid departmentId)
            return BadRequest(ApiResponse<MetaOptionDto>.Fail("VALIDATION_ERROR", "Department is required."));
        var created = await employees.CreateDesignationAsync(request.Name, departmentId, request.DefaultRoleId, ct);
        return Ok(ApiResponse<MetaOptionDto>.Ok(created));
    }

    [HttpGet("meta/nationalities")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<MetaOptionDto>>>> Nationalities(CancellationToken ct)
    {
        return Ok(ApiResponse<IReadOnlyList<MetaOptionDto>>.Ok(await employees.GetNationalitiesAsync(ct)));
    }

    [HttpGet("meta/roles")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<MetaOptionDto>>>> Roles(
        [FromQuery] Guid? designationId,
        CancellationToken ct)
    {
        return Ok(ApiResponse<IReadOnlyList<MetaOptionDto>>.Ok(
            await employees.GetJobRolesAsync(designationId, ct)));
    }

    [HttpPost("meta/roles")]
    public async Task<ActionResult<ApiResponse<MetaOptionDto>>> CreateRole(
        CreateCatalogItemRequest request,
        CancellationToken ct)
    {
        if (request.ParentId is not Guid designationId)
            return BadRequest(ApiResponse<MetaOptionDto>.Fail("VALIDATION_ERROR", "Designation is required."));
        var created = await employees.CreateJobRoleAsync(request.Name, designationId, ct);
        return Ok(ApiResponse<MetaOptionDto>.Ok(created));
    }

    [HttpGet("meta/salary-bands")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<MetaOptionDto>>>> SalaryBands(CancellationToken ct)
    {
        return Ok(ApiResponse<IReadOnlyList<MetaOptionDto>>.Ok(await employees.GetSalaryBandsAsync(ct)));
    }

    [HttpGet("meta/next-code")]
    public async Task<ActionResult<ApiResponse<string>>> NextCode(
        [FromQuery] bool isIntern = false,
        CancellationToken ct = default)
    {
        return Ok(ApiResponse<string>.Ok(await employees.GetNextEmployeeCodeAsync(isIntern, ct)));
    }

    [HttpGet("meta/certifications")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<MetaOptionDto>>>> Certifications(CancellationToken ct)
    {
        return Ok(ApiResponse<IReadOnlyList<MetaOptionDto>>.Ok(await employees.GetCertificationsAsync(ct)));
    }

    [HttpPost("meta/certifications")]
    public async Task<ActionResult<ApiResponse<MetaOptionDto>>> CreateCertification(
        CreateCatalogItemRequest request,
        CancellationToken ct)
    {
        var created = await employees.CreateCertificationAsync(request.Name, ct);
        return Ok(ApiResponse<MetaOptionDto>.Ok(created));
    }

    [HttpGet("meta/graduation-degrees")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<MetaOptionDto>>>> GraduationDegrees(CancellationToken ct)
    {
        return Ok(ApiResponse<IReadOnlyList<MetaOptionDto>>.Ok(await employees.GetGraduationDegreesAsync(ct)));
    }

    [HttpPost("meta/graduation-degrees")]
    public async Task<ActionResult<ApiResponse<MetaOptionDto>>> CreateGraduationDegree(
        CreateCatalogItemRequest request,
        CancellationToken ct)
    {
        var created = await employees.CreateGraduationDegreeAsync(request.Name, ct);
        return Ok(ApiResponse<MetaOptionDto>.Ok(created));
    }

    [HttpGet("meta/post-graduation-degrees")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<MetaOptionDto>>>> PostGraduationDegrees(CancellationToken ct)
    {
        return Ok(ApiResponse<IReadOnlyList<MetaOptionDto>>.Ok(await employees.GetPostGraduationDegreesAsync(ct)));
    }

    [HttpPost("meta/post-graduation-degrees")]
    public async Task<ActionResult<ApiResponse<MetaOptionDto>>> CreatePostGraduationDegree(
        CreateCatalogItemRequest request,
        CancellationToken ct)
    {
        var created = await employees.CreatePostGraduationDegreeAsync(request.Name, ct);
        return Ok(ApiResponse<MetaOptionDto>.Ok(created));
    }

    [HttpGet("meta/email-domains")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<MetaOptionDto>>>> EmailDomains(CancellationToken ct)
    {
        return Ok(ApiResponse<IReadOnlyList<MetaOptionDto>>.Ok(await employees.GetEmailDomainsAsync(ct)));
    }

    [HttpGet("meta/reporting-managers")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<MetaOptionDto>>>> ReportingManagers(
        [FromQuery] Guid? departmentId,
        [FromQuery] Guid? designationId,
        [FromQuery] string? subDepartment,
        [FromQuery] string? excludeEmployeeCode,
        CancellationToken ct)
    {
        return Ok(ApiResponse<IReadOnlyList<MetaOptionDto>>.Ok(
            await employees.GetReportingManagersAsync(departmentId, designationId, subDepartment, excludeEmployeeCode, ct)));
    }

    [HttpGet("meta/reporting-managers/catalog")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<MetaOptionDto>>>> ReportingManagerCatalog(CancellationToken ct)
    {
        return Ok(ApiResponse<IReadOnlyList<MetaOptionDto>>.Ok(
            await employees.GetReportingManagerCatalogAsync(ct)));
    }

    [HttpGet("meta/reporting-managers/eligibility")]
    public async Task<ActionResult<ApiResponse<ReportingManagerEligibilityDto>>> ReportingManagerEligibility(
        [FromQuery] Guid? departmentId,
        [FromQuery] Guid? designationId,
        [FromQuery] string? subDepartment,
        [FromQuery] string? excludeEmployeeCode,
        CancellationToken ct)
    {
        return Ok(ApiResponse<ReportingManagerEligibilityDto>.Ok(
            await employees.GetReportingManagerEligibilityAsync(departmentId, designationId, subDepartment, excludeEmployeeCode, ct)));
    }

    [HttpGet("meta/reporting-hierarchy")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<ReportingHierarchyRuleDto>>>> ReportingHierarchy(CancellationToken ct)
    {
        return Ok(ApiResponse<IReadOnlyList<ReportingHierarchyRuleDto>>.Ok(
            await employees.GetReportingHierarchyRulesAsync(ct)));
    }

    [HttpPost("meta/reporting-managers")]
    public async Task<ActionResult<ApiResponse<MetaOptionDto>>> CreateReportingManager(
        CreateCatalogItemRequest request,
        CancellationToken ct)
    {
        var created = await employees.CreateReportingManagerAsync(request.Name, null, ct);
        return Ok(ApiResponse<MetaOptionDto>.Ok(created));
    }

    [HttpGet("meta/business-units")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<MetaOptionDto>>>> BusinessUnits(CancellationToken ct)
    {
        return Ok(ApiResponse<IReadOnlyList<MetaOptionDto>>.Ok(await employees.GetBusinessUnitsAsync(ct)));
    }

    [HttpPost("meta/business-units")]
    public async Task<ActionResult<ApiResponse<MetaOptionDto>>> CreateBusinessUnit(
        CreateCatalogItemRequest request,
        CancellationToken ct)
    {
        var created = await employees.CreateBusinessUnitAsync(request.Name, ct);
        return Ok(ApiResponse<MetaOptionDto>.Ok(created));
    }

    [HttpGet("meta/work-locations")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<MetaOptionDto>>>> WorkLocations(CancellationToken ct)
    {
        return Ok(ApiResponse<IReadOnlyList<MetaOptionDto>>.Ok(await employees.GetWorkLocationsAsync(ct)));
    }

    [HttpPost("meta/work-locations")]
    public async Task<ActionResult<ApiResponse<MetaOptionDto>>> CreateWorkLocation(
        CreateCatalogItemRequest request,
        CancellationToken ct)
    {
        var created = await employees.CreateWorkLocationAsync(request.Name, ct);
        return Ok(ApiResponse<MetaOptionDto>.Ok(created));
    }

    [HttpGet("meta/offices")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<MetaOptionDto>>>> Offices(
        [FromQuery] Guid? workLocationId,
        CancellationToken ct)
    {
        return Ok(ApiResponse<IReadOnlyList<MetaOptionDto>>.Ok(await employees.GetOfficesAsync(workLocationId, ct)));
    }

    [HttpPost("meta/offices")]
    public async Task<ActionResult<ApiResponse<MetaOptionDto>>> CreateOffice(
        CreateCatalogItemRequest request,
        CancellationToken ct)
    {
        var created = await employees.CreateOfficeAsync(request.Name, request.ParentId, ct);
        return Ok(ApiResponse<MetaOptionDto>.Ok(created));
    }

    [HttpGet("meta/employee-statuses")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<MetaOptionDto>>>> EmployeeStatuses(
        [FromQuery] bool onboardingOnly = false,
        [FromQuery] bool offboardOnly = false,
        CancellationToken ct = default)
    {
        return Ok(ApiResponse<IReadOnlyList<MetaOptionDto>>.Ok(
            await employees.GetEmployeeStatusesAsync(onboardingOnly, offboardOnly, ct)));
    }

    [HttpGet("bulk/sample")]
    public async Task<IActionResult> BulkSample(CancellationToken ct)
    {
        var bytes = await employees.GetBulkSampleExcelAsync(ct);
        return File(
            bytes,
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            "employee-bulk-upload-sample.xlsx");
    }

    [HttpPost("bulk")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(5 * 1024 * 1024)]
    [RequireRbac("employee-directory", RbacAccessType.Manage, "resources")]
    public async Task<ActionResult<ApiResponse<EmployeeBulkUploadResult>>> BulkUpload(
        [FromForm] EmployeeBulkUploadRequest request,
        CancellationToken ct)
    {
        var file = request?.File;
        if (file is null || file.Length == 0)
            return BadRequest(ApiResponse<EmployeeBulkUploadResult>.Fail(
                "VALIDATION_ERROR", "Please upload an Excel file (.xlsx)."));

        var ext = Path.GetExtension(file.FileName);
        if (!string.Equals(ext, ".xlsx", StringComparison.OrdinalIgnoreCase))
            return BadRequest(ApiResponse<EmployeeBulkUploadResult>.Fail(
                "VALIDATION_ERROR", "Only Excel (.xlsx) files are allowed."));

        if (file.Length > EmployeeBulkWorkbook.MaxBytes)
            return BadRequest(ApiResponse<EmployeeBulkUploadResult>.Fail(
                "VALIDATION_ERROR", "The Excel file must be 5 MB or smaller."));

        await using var stream = file.OpenReadStream();
        var result = await employees.BulkUploadAsync(stream, file.FileName, ct);
        return Ok(ApiResponse<EmployeeBulkUploadResult>.Ok(result));
    }

    [HttpPost("login-access")]
    [RequireRbac("employee-directory", RbacAccessType.Manage, "resources")]
    public async Task<ActionResult<ApiResponse<SetEmployeeLoginAccessResult>>> SetLoginAccess(
        SetEmployeeLoginAccessRequest request,
        CancellationToken ct)
    {
        if (request.EmployeeIds is null || request.EmployeeIds.Count == 0)
            return BadRequest(ApiResponse<SetEmployeeLoginAccessResult>.Fail(
                "VALIDATION_ERROR", "Select at least one employee."));

        var result = await employees.SetLoginAccessManyAsync(request, ct);
        return Ok(ApiResponse<SetEmployeeLoginAccessResult>.Ok(result));
    }

    [HttpPost]
    [RequireRbac("employee-directory", RbacAccessType.Manage, "resources")]
    public async Task<ActionResult<ApiResponse<EmployeeDetailDto>>> Create(CreateEmployeeRequest request, CancellationToken ct)
    {
        var employee = await employees.CreateEmployeeAsync(request, ct);
        return CreatedAtAction(nameof(Get), new { idOrCode = employee.Id }, ApiResponse<EmployeeDetailDto>.Ok(employee));
    }

    [HttpGet("{idOrCode}")]
    [RequireRbac("employee-detail", RbacAccessType.View, "employee-directory", "resources", "projects", "project-detail", "team-dashboard", "my-reportees", "all-employees", RbacCatalogCodes.MyTeamTab, "6055ce3c-b466-4354-ba9a-b4c309111e9d")]
    public async Task<ActionResult<ApiResponse<EmployeeDetailDto>>> Get(string idOrCode, CancellationToken ct)
    {
        var employee = await employees.GetEmployeeAsync(idOrCode, ct);
        return employee is null
            ? NotFound(ApiResponse<EmployeeDetailDto>.Fail("NOT_FOUND", "Employee not found."))
            : Ok(ApiResponse<EmployeeDetailDto>.Ok(employee));
    }

    [HttpPut("{idOrCode}")]
    [RequireRbac("employee-detail", RbacAccessType.Manage, "employee-directory", "resources")]
    public async Task<ActionResult<ApiResponse<EmployeeDetailDto>>> Update(string idOrCode, UpdateEmployeeRequest request, CancellationToken ct)
    {
        var employee = await employees.UpdateEmployeeAsync(idOrCode, request, ct);
        return employee is null
            ? NotFound(ApiResponse<EmployeeDetailDto>.Fail("NOT_FOUND", "Employee not found."))
            : Ok(ApiResponse<EmployeeDetailDto>.Ok(employee));
    }

    [HttpPost("{idOrCode}/offboard")]
    [RequireRbac("employee-detail", RbacAccessType.Manage, "employee-directory", "resources")]
    public async Task<ActionResult<ApiResponse<ExitedEmployeeDto>>> Offboard(string idOrCode, OffboardEmployeeRequest request, CancellationToken ct)
    {
        var exited = await employees.OffboardEmployeeAsync(idOrCode, request, ct);
        return exited is null
            ? NotFound(ApiResponse<ExitedEmployeeDto>.Fail("NOT_FOUND", "Employee not found."))
            : Ok(ApiResponse<ExitedEmployeeDto>.Ok(exited));
    }

    [HttpGet("{idOrCode}/summary")]
    public async Task<ActionResult<ApiResponse<EmployeeLookupDto>>> Summary(string idOrCode, CancellationToken ct)
    {
        var summary = await employees.GetEmployeeSummaryAsync(idOrCode, ct);
        return summary is null
            ? NotFound(ApiResponse<EmployeeLookupDto>.Fail("NOT_FOUND", "Employee not found."))
            : Ok(ApiResponse<EmployeeLookupDto>.Ok(summary));
    }

    [HttpGet("{idOrCode}/logs")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<EmployeeActivityLogDto>>>> Logs(string idOrCode, CancellationToken ct)
    {
        var logs = await employees.GetEmployeeLogsAsync(idOrCode, ct);
        return Ok(ApiResponse<IReadOnlyList<EmployeeActivityLogDto>>.Ok(logs));
    }
}


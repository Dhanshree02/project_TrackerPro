using Microsoft.AspNetCore.Mvc;

using PMS.API.Infrastructure.Authorization;

using PMS.API.Modules.Projects.DTOs;

using PMS.API.Modules.Projects.Services;

using PMS.API.Shared.BulkImport;

using PMS.API.Shared.Common.Wrappers;

using PMS.API.Shared.Constants;



namespace PMS.API.Modules.Projects.Controllers;



[ApiController]

[Route("api/v1/projects")]

public class ProjectsController(

    IProjectAppService projectService,

    IProjectTeamMemberService teamMemberService,

    IProjectInterviewService interviewService,

    IProjectExtensionRequestService extensionRequestService,

    IProjectServiceEscalationService serviceEscalationService,

    IProjectTaskService taskService,

    IProjectIssueService issueService,

    IProjectAppreciationService appreciationService,

    IProjectFeedbackService feedbackService,

    IProjectAdditionalRequirementService additionalRequirementService,

    IProjectBulkImportService bulkImport) : ControllerBase

{

    [HttpGet]
    [RequireRbac("projects", RbacAccessType.View)]
    public async Task<ActionResult<ApiResponse<PagedResult<ProjectDto>>>> GetProjects(

        [FromQuery] ProjectQueryParameters queryParams,

        CancellationToken ct)

    {

        var result = await projectService.GetProjectsAsync(queryParams, ct);

        return Ok(ApiResponse<PagedResult<ProjectDto>>.Ok(result));

    }



    [HttpGet("{id:guid}")]
    [RequireRbac("project-detail", RbacAccessType.View, "projects")]
    public async Task<ActionResult<ApiResponse<ProjectDto>>> GetProjectById(

        Guid id,

        CancellationToken ct)

    {

        var project = await projectService.GetProjectByIdAsync(id, ct);

        if (project == null)

        {

            return NotFound(ApiResponse<ProjectDto>.Fail("NOT_FOUND", "Project not found"));

        }

        return Ok(ApiResponse<ProjectDto>.Ok(project));

    }



    [HttpGet("next-code")]

    public async Task<ActionResult<ApiResponse<NextProjectCodeDto>>> GetNextProjectCode(

        [FromQuery] Guid clientId,

        [FromQuery] Guid? subVentureId,

        CancellationToken ct)

    {

        var result = await projectService.GetNextProjectCodeAsync(clientId, subVentureId, ct);

        return Ok(ApiResponse<NextProjectCodeDto>.Ok(result));

    }



    [HttpPost]
    [RequireRbac("projects", RbacAccessType.Manage)]
    public async Task<ActionResult<ApiResponse<ProjectDto>>> CreateProject(

        [FromBody] CreateProjectRequest request,

        CancellationToken ct)

    {

        var project = await projectService.CreateProjectAsync(request, ct);

        return CreatedAtAction(nameof(GetProjectById), new { id = project.Id }, ApiResponse<ProjectDto>.Ok(project));

    }

    [HttpGet("bulk/sample")]
    [RequireRbac("projects", RbacAccessType.View)]
    public async Task<IActionResult> BulkProjectsSample(CancellationToken ct)
    {
        var bytes = await bulkImport.BuildProjectsSampleAsync(ct);
        return File(
            bytes,
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            "projects-bulk-upload-sample.xlsx");
    }

    [HttpPost("bulk")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(BulkExcelHelper.MaxBytes)]
    [RequireRbac("projects", RbacAccessType.Manage)]
    public async Task<ActionResult<ApiResponse<BulkUploadResult>>> BulkUploadProjects(
        [FromForm] BulkUploadFileRequest request,
        CancellationToken ct)
    {
        BulkExcelHelper.ValidateExcelFile(request?.File);
        await using var stream = request!.File.OpenReadStream();
        var result = await bulkImport.ImportProjectsAsync(stream, ct);
        return Ok(ApiResponse<BulkUploadResult>.Ok(result));
    }

    [HttpGet("wbs/bulk/sample")]
    [RequireRbac("projects", RbacAccessType.View, "project-wbs")]
    public async Task<IActionResult> BulkWbsSample(
        [FromQuery] string? contractType = null,
        [FromQuery] string? projectType = null,
        [FromQuery] Guid? projectId = null,
        CancellationToken ct = default)
    {
        var bytes = await bulkImport.BuildWbsSampleAsync(contractType, projectType, projectId, ct);
        return File(
            bytes,
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            "wbs-services-bulk-upload-sample.xlsx");
    }

    [HttpPost("wbs/bulk/validate")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(BulkExcelHelper.MaxBytes)]
    [RequireRbac("projects", RbacAccessType.Manage, "project-wbs")]
    public async Task<ActionResult<ApiResponse<WbsBulkValidationResult>>> BulkValidateWbs(
        [FromForm] BulkUploadFileRequest request,
        [FromQuery] string? contractType = null,
        [FromQuery] string? projectType = null,
        CancellationToken ct = default)
    {
        BulkExcelHelper.ValidateExcelFile(request?.File);
        await using var stream = request!.File.OpenReadStream();
        var result = await bulkImport.ValidateWbsRowsAsync(stream, contractType, projectType, null, ct);
        return Ok(ApiResponse<WbsBulkValidationResult>.Ok(result));
    }



    [HttpPut("{id:guid}")]
    [RequireRbac("project-detail", RbacAccessType.Manage, "projects")]
    public async Task<ActionResult<ApiResponse<ProjectDto>>> UpdateProject(

        Guid id,

        [FromBody] UpdateProjectRequest request,

        CancellationToken ct)

    {
        if (request.TeamLeadId.HasValue)
        {
            var rbac = HttpContext.RequestServices.GetRequiredService<IRbacAuthorizationService>();
            var canManageTl = await rbac.HasAccessAsync(User, "overview-team-leads", RbacAccessType.Manage, ct);
            if (!canManageTl)
            {
                return StatusCode(StatusCodes.Status403Forbidden,
                    ApiResponse<ProjectDto>.Fail("FORBIDDEN", "You do not have permission to manage Team Leads."));
            }
        }

        var project = await projectService.UpdateProjectAsync(id, request, ct);

        return Ok(ApiResponse<ProjectDto>.Ok(project));

    }



    [HttpDelete("{id:guid}")]
    [RequireRbac("projects", RbacAccessType.Manage)]
    public async Task<ActionResult<ApiResponse<bool>>> DeleteProject(

        Guid id,

        CancellationToken ct)

    {

        var success = await projectService.DeleteProjectAsync(id, ct);

        if (!success)

        {

            return NotFound(ApiResponse<bool>.Fail("NOT_FOUND", "Project not found"));

        }

        return Ok(ApiResponse<bool>.Ok(true));

    }



    [HttpPatch("{id:guid}/status")]

    public async Task<ActionResult<ApiResponse<ProjectDto>>> UpdateStatus(

        Guid id,

        [FromBody] UpdateProjectStatusRequest request,

        CancellationToken ct)

    {

        var project = await projectService.UpdateStatusAsync(id, request.Status, ct);

        return Ok(ApiResponse<ProjectDto>.Ok(project));

    }



    [HttpPatch("{id:guid}/wbs-status")]

    public async Task<ActionResult<ApiResponse<ProjectDto>>> UpdateWbsStatus(

        Guid id,

        [FromBody] UpdateWbsStatusRequest request,

        CancellationToken ct)

    {

        var project = await projectService.UpdateWbsStatusAsync(id, request.WbsStatus, request.WbsSubStatus, ct);

        return Ok(ApiResponse<ProjectDto>.Ok(project));

    }



    // ── Project Services Endpoints ──



    [HttpGet("{projectId:guid}/services")]

    public async Task<ActionResult<ApiResponse<IReadOnlyList<ProjectServiceDto>>>> GetProjectServices(

        Guid projectId,

        [FromQuery] bool includeDeleted = false,

        CancellationToken ct = default)

    {

        var services = await projectService.GetProjectServicesAsync(projectId, includeDeleted, ct);

        return Ok(ApiResponse<IReadOnlyList<ProjectServiceDto>>.Ok(services));

    }



    [HttpGet("{projectId:guid}/services/{serviceId:guid}")]

    public async Task<ActionResult<ApiResponse<ProjectServiceDto>>> GetProjectServiceById(

        Guid projectId,

        Guid serviceId,

        CancellationToken ct)

    {

        var service = await projectService.GetProjectServiceByIdAsync(projectId, serviceId, ct);

        if (service == null)

        {

            return NotFound(ApiResponse<ProjectServiceDto>.Fail("NOT_FOUND", "Project service not found"));

        }

        return Ok(ApiResponse<ProjectServiceDto>.Ok(service));

    }



    [HttpGet("{projectId:guid}/services/{serviceId:guid}/modification-impact")]

    public async Task<ActionResult<ApiResponse<ServiceModificationImpactDto>>> GetServiceModificationImpact(

        Guid projectId,

        Guid serviceId,

        [FromQuery] int targetQty,

        CancellationToken ct = default)

    {

        var impact = await projectService.GetServiceModificationImpactAsync(projectId, serviceId, targetQty, ct);

        return Ok(ApiResponse<ServiceModificationImpactDto>.Ok(impact));

    }



    [HttpPost("{projectId:guid}/services/{serviceId:guid}/apply-modification")]
    [RequireRbac("project-wbs", RbacAccessType.Manage)]
    public async Task<ActionResult<ApiResponse<ProjectServiceDto>>> ApplyServiceModification(

        Guid projectId,

        Guid serviceId,

        CancellationToken ct = default)

    {

        var service = await projectService.ApplyServiceModificationAsync(projectId, serviceId, ct);

        return Ok(ApiResponse<ProjectServiceDto>.Ok(service));

    }



    [HttpPost("{projectId:guid}/services")]
    [RequireRbac("project-wbs", RbacAccessType.Manage)]
    public async Task<ActionResult<ApiResponse<ProjectServiceDto>>> AddProjectService(

        Guid projectId,

        [FromBody] CreateProjectServiceRequest request,

        CancellationToken ct)

    {

        var service = await projectService.AddProjectServiceAsync(projectId, request, ct);

        return CreatedAtAction(nameof(GetProjectServiceById), new { projectId, serviceId = service.Id }, ApiResponse<ProjectServiceDto>.Ok(service));

    }

    [HttpPost("{projectId:guid}/services/bulk")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(BulkExcelHelper.MaxBytes)]
    [RequireRbac("project-wbs", RbacAccessType.Manage)]
    public async Task<ActionResult<ApiResponse<BulkUploadResult>>> BulkUploadProjectServices(
        Guid projectId,
        [FromForm] BulkUploadFileRequest request,
        CancellationToken ct)
    {
        BulkExcelHelper.ValidateExcelFile(request?.File);
        await using var stream = request!.File.OpenReadStream();
        var result = await bulkImport.ImportProjectWbsAsync(projectId, stream, ct);
        return Ok(ApiResponse<BulkUploadResult>.Ok(result));
    }



    [HttpPut("{projectId:guid}/services/{serviceId:guid}")]
    [RequireRbac("project-wbs", RbacAccessType.Manage)]
    public async Task<ActionResult<ApiResponse<ProjectServiceDto>>> UpdateProjectService(

        Guid projectId,

        Guid serviceId,

        [FromBody] UpdateProjectServiceRequest request,

        CancellationToken ct)

    {

        var service = await projectService.UpdateProjectServiceAsync(projectId, serviceId, request, ct);

        return Ok(ApiResponse<ProjectServiceDto>.Ok(service));

    }



    [HttpPatch("{projectId:guid}/services/{serviceId:guid}/prerequisite")]
    [RequireRbac("project-wbs", RbacAccessType.Manage, "project-invoices")]
    public async Task<ActionResult<ApiResponse<ProjectServiceDto>>> UpdateServicePrerequisite(

        Guid projectId,

        Guid serviceId,

        [FromBody] UpdateServicePrerequisiteRequest request,

        CancellationToken ct)

    {

        var service = await projectService.UpdateServicePrerequisiteAsync(projectId, serviceId, request, ct);

        return Ok(ApiResponse<ProjectServiceDto>.Ok(service));

    }



    [HttpDelete("{projectId:guid}/services/{serviceId:guid}")]
    [RequireRbac("project-wbs", RbacAccessType.Manage)]
    public async Task<ActionResult<ApiResponse<bool>>> DeleteProjectService(

        Guid projectId,

        Guid serviceId,

        CancellationToken ct)

    {

        var success = await projectService.DeleteProjectServiceAsync(projectId, serviceId, ct);

        if (!success)

        {

            return NotFound(ApiResponse<bool>.Fail("NOT_FOUND", "Project service not found"));

        }

        return Ok(ApiResponse<bool>.Ok(true));

    }



    // ── Project Tasks Endpoints ──



    [HttpGet("task-search")]

    [RequireRbac("projects", RbacAccessType.View)]

    public async Task<ActionResult<ApiResponse<IReadOnlyList<TaskSearchHitDto>>>> SearchTasks(

        [FromQuery] string? search,

        [FromQuery] int limit = 8,

        CancellationToken ct = default)

    {

        var items = await projectService.SearchTasksAsync(search, limit, ct);

        return Ok(ApiResponse<IReadOnlyList<TaskSearchHitDto>>.Ok(items));

    }



    [HttpGet("{projectId:guid}/tasks")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<ProjectTaskDto>>>> GetProjectTasks(
        Guid projectId,
        [FromQuery] Guid? employeeId = null,
        [FromQuery] bool includeDeleted = false,
        CancellationToken ct = default)
    {
        var tasks = await projectService.GetProjectTasksAsync(projectId, employeeId, includeDeleted, ct);
        return Ok(ApiResponse<IReadOnlyList<ProjectTaskDto>>.Ok(tasks));
    }



    [HttpGet("{projectId:guid}/tasks/{taskId:guid}")]

    public async Task<ActionResult<ApiResponse<ProjectTaskDto>>> GetProjectTaskById(

        Guid projectId,

        Guid taskId,

        CancellationToken ct)

    {

        var task = await projectService.GetProjectTaskByIdAsync(projectId, taskId, ct);

        if (task == null)

        {

            return NotFound(ApiResponse<ProjectTaskDto>.Fail("NOT_FOUND", "Project task not found"));

        }

        return Ok(ApiResponse<ProjectTaskDto>.Ok(task));

    }



    [HttpPost("{projectId:guid}/tasks")]
    [RequireRbac("project-tasks", RbacAccessType.Manage)]
    public async Task<ActionResult<ApiResponse<ProjectTaskDto>>> CreateProjectTask(

        Guid projectId,

        [FromBody] CreateProjectTaskRequest request,

        CancellationToken ct)

    {

        var task = await projectService.CreateProjectTaskAsync(projectId, request, ct);

        return CreatedAtAction(nameof(GetProjectTaskById), new { projectId, taskId = task.Id }, ApiResponse<ProjectTaskDto>.Ok(task));

    }

    [HttpGet("{projectId:guid}/tasks/bulk/sample")]
    [RequireRbac("project-tasks", RbacAccessType.View)]
    public async Task<IActionResult> BulkTasksSample(Guid projectId, CancellationToken ct)
    {
        var bytes = await bulkImport.BuildTasksSampleAsync(projectId, ct);
        return File(
            bytes,
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            "tasks-bulk-upload-sample.xlsx");
    }

    [HttpPost("{projectId:guid}/tasks/bulk")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(BulkExcelHelper.MaxBytes)]
    [RequireRbac("project-tasks", RbacAccessType.Manage)]
    public async Task<ActionResult<ApiResponse<BulkUploadResult>>> BulkUploadTasks(
        Guid projectId,
        [FromForm] BulkUploadFileRequest request,
        CancellationToken ct)
    {
        BulkExcelHelper.ValidateExcelFile(request?.File);
        await using var stream = request!.File.OpenReadStream();
        var result = await bulkImport.ImportTasksAsync(projectId, stream, ct);
        return Ok(ApiResponse<BulkUploadResult>.Ok(result));
    }



    [HttpPut("{projectId:guid}/tasks/{taskId:guid}")]
    [RequireRbac("project-tasks", RbacAccessType.Manage)]
    public async Task<ActionResult<ApiResponse<ProjectTaskDto>>> UpdateProjectTask(

        Guid projectId,

        Guid taskId,

        [FromBody] UpdateProjectTaskRequest request,

        CancellationToken ct)

    {

        var task = await projectService.UpdateProjectTaskAsync(projectId, taskId, request, ct);

        return Ok(ApiResponse<ProjectTaskDto>.Ok(task));

    }



    [HttpDelete("{projectId:guid}/tasks/{taskId:guid}")]
    [RequireRbac("project-tasks", RbacAccessType.Manage)]
    public async Task<ActionResult<ApiResponse<bool>>> DeleteProjectTask(

        Guid projectId,

        Guid taskId,

        CancellationToken ct)

    {

        var success = await projectService.DeleteProjectTaskAsync(projectId, taskId, ct);

        if (!success)

        {

            return NotFound(ApiResponse<bool>.Fail("NOT_FOUND", "Project task not found"));

        }

        return Ok(ApiResponse<bool>.Ok(true));

    }



    [HttpPatch("{projectId:guid}/tasks/{taskId:guid}/stage")]
    [RequireRbac("project-tasks", RbacAccessType.Manage)]
    public async Task<ActionResult<ApiResponse<ProjectTaskDto>>> UpdateTaskStage(

        Guid projectId,

        Guid taskId,

        [FromBody] UpdateTaskStageRequest request,

        CancellationToken ct)

    {

        var task = await projectService.UpdateTaskStageAsync(projectId, taskId, request.Stage, ct);

        return Ok(ApiResponse<ProjectTaskDto>.Ok(task));

    }



    [HttpPost("{projectId:guid}/tasks/auto-generate")]
    [RequireRbac("project-tasks", RbacAccessType.Manage)]
    public async Task<ActionResult<ApiResponse<AutoGeneratedTasksSummaryDto>>> AutoGenerateTasks(

        Guid projectId,

        CancellationToken ct)

    {

        var result = await taskService.GenerateMissingTasksAsync(projectId, ct);
        await projectService.RecalculateProjectProgressAsync(projectId, ct);

        return Ok(ApiResponse<AutoGeneratedTasksSummaryDto>.Ok(result));

    }



    [HttpGet("{projectId:guid}/tasks/{taskId:guid}/assignable-resources")]

    public async Task<ActionResult<ApiResponse<IReadOnlyList<AssignableTaskResourceDto>>>> GetAssignableResources(

        Guid projectId,

        Guid taskId,

        CancellationToken ct)

    {

        var items = await taskService.GetAssignableResourcesAsync(projectId, taskId, ct);

        return Ok(ApiResponse<IReadOnlyList<AssignableTaskResourceDto>>.Ok(items));

    }



    [HttpGet("{projectId:guid}/tasks/{taskId:guid}/assignment-history")]

    public async Task<ActionResult<ApiResponse<IReadOnlyList<ProjectTaskAssignmentHistoryDto>>>> GetAssignmentHistory(

        Guid projectId,

        Guid taskId,

        CancellationToken ct)

    {

        var items = await taskService.GetAssignmentHistoryAsync(projectId, taskId, ct);

        return Ok(ApiResponse<IReadOnlyList<ProjectTaskAssignmentHistoryDto>>.Ok(items));

    }



    [HttpPut("{projectId:guid}/tasks/{taskId:guid}/assignments")]
    [RequireRbac("project-tasks", RbacAccessType.Manage)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<ProjectTaskAssignmentDto>>>> SyncTaskAssignments(

        Guid projectId,

        Guid taskId,

        [FromBody] SyncTaskAssignmentsRequest request,

        CancellationToken ct)

    {

        var items = await taskService.SynchronizeAssignmentsAsync(projectId, taskId, request.EmployeeIds ?? [], request.Priority, ct);

        return Ok(ApiResponse<IReadOnlyList<ProjectTaskAssignmentDto>>.Ok(items));

    }



    // ── Task Assignments & Timer Endpoints ──



    [HttpGet("{projectId:guid}/tasks/{taskId:guid}/assignments")]

    public async Task<ActionResult<ApiResponse<IReadOnlyList<ProjectTaskAssignmentDto>>>> GetTaskAssignments(

        Guid projectId,

        Guid taskId,

        CancellationToken ct)

    {

        var assignments = await projectService.GetTaskAssignmentsAsync(projectId, taskId, ct);

        return Ok(ApiResponse<IReadOnlyList<ProjectTaskAssignmentDto>>.Ok(assignments));

    }



    [HttpPost("{projectId:guid}/tasks/{taskId:guid}/assignments")]
    [RequireRbac("project-tasks", RbacAccessType.Manage)]
    public async Task<ActionResult<ApiResponse<ProjectTaskAssignmentDto>>> AssignTaskResource(

        Guid projectId,

        Guid taskId,

        [FromBody] AssignTaskResourceRequest request,

        CancellationToken ct)

    {

        var assignment = await projectService.AssignTaskResourceAsync(projectId, taskId, request, ct);

        return Ok(ApiResponse<ProjectTaskAssignmentDto>.Ok(assignment));

    }



    [HttpPut("{projectId:guid}/tasks/{taskId:guid}/assignments/{assignmentId:guid}")]
    [RequireRbac("project-tasks", RbacAccessType.Manage)]
    public async Task<ActionResult<ApiResponse<ProjectTaskAssignmentDto>>> UpdateTaskAssignment(

        Guid projectId,

        Guid taskId,

        Guid assignmentId,

        [FromBody] UpdateTaskAssignmentRequest request,

        CancellationToken ct)

    {

        var assignment = await projectService.UpdateTaskAssignmentAsync(projectId, taskId, assignmentId, request, ct);

        return Ok(ApiResponse<ProjectTaskAssignmentDto>.Ok(assignment));

    }



    [HttpDelete("{projectId:guid}/tasks/{taskId:guid}/assignments/{assignmentId:guid}")]
    [RequireRbac("project-tasks", RbacAccessType.Manage)]
    public async Task<ActionResult<ApiResponse<bool>>> RemoveTaskAssignment(

        Guid projectId,

        Guid taskId,

        Guid assignmentId,

        CancellationToken ct)

    {

        var success = await projectService.RemoveTaskAssignmentAsync(projectId, taskId, assignmentId, ct);

        if (!success)

        {

            return NotFound(ApiResponse<bool>.Fail("NOT_FOUND", "Task assignment not found"));

        }

        return Ok(ApiResponse<bool>.Ok(true));

    }



    [HttpPost("{projectId:guid}/tasks/{taskId:guid}/assignments/{assignmentId:guid}/start-timer")]

    public async Task<ActionResult<ApiResponse<TimerStatusDto>>> StartTaskTimer(

        Guid projectId,

        Guid taskId,

        Guid assignmentId,

        CancellationToken ct)

    {

        var status = await projectService.StartTaskTimerAsync(projectId, taskId, assignmentId, ct);

        return Ok(ApiResponse<TimerStatusDto>.Ok(status));

    }



    [HttpPost("{projectId:guid}/tasks/{taskId:guid}/assignments/{assignmentId:guid}/stop-timer")]

    public async Task<ActionResult<ApiResponse<TimerStatusDto>>> StopTaskTimer(

        Guid projectId,

        Guid taskId,

        Guid assignmentId,

        CancellationToken ct)

    {

        var status = await projectService.StopTaskTimerAsync(projectId, taskId, assignmentId, ct);

        return Ok(ApiResponse<TimerStatusDto>.Ok(status));

    }



    // ── Project Invoices Endpoints ──



    [HttpGet("{projectId:guid}/invoices")]

    public async Task<ActionResult<ApiResponse<IReadOnlyList<ProjectInvoiceDto>>>> GetProjectInvoices(

        Guid projectId,

        [FromQuery] bool includeDeleted = false,

        CancellationToken ct = default)

    {

        var invoices = await projectService.GetProjectInvoicesAsync(projectId, includeDeleted, ct);

        return Ok(ApiResponse<IReadOnlyList<ProjectInvoiceDto>>.Ok(invoices));

    }



    [HttpGet("{projectId:guid}/invoices/{invoiceId:guid}")]

    public async Task<ActionResult<ApiResponse<ProjectInvoiceDto>>> GetProjectInvoiceById(

        Guid projectId,

        Guid invoiceId,

        CancellationToken ct)

    {

        var invoice = await projectService.GetProjectInvoiceByIdAsync(projectId, invoiceId, ct);

        if (invoice == null)

        {

            return NotFound(ApiResponse<ProjectInvoiceDto>.Fail("NOT_FOUND", "Project invoice not found"));

        }

        return Ok(ApiResponse<ProjectInvoiceDto>.Ok(invoice));

    }



    [HttpPost("{projectId:guid}/invoices")]

    public async Task<ActionResult<ApiResponse<ProjectInvoiceDto>>> CreateProjectInvoice(

        Guid projectId,

        [FromBody] CreateProjectInvoiceRequest request,

        CancellationToken ct)

    {

        var invoice = await projectService.CreateProjectInvoiceAsync(projectId, request, ct);

        return CreatedAtAction(nameof(GetProjectInvoiceById), new { projectId, invoiceId = invoice.Id }, ApiResponse<ProjectInvoiceDto>.Ok(invoice));

    }



    [HttpPut("{projectId:guid}/invoices/{invoiceId:guid}")]

    public async Task<ActionResult<ApiResponse<ProjectInvoiceDto>>> UpdateProjectInvoice(

        Guid projectId,

        Guid invoiceId,

        [FromBody] UpdateProjectInvoiceRequest request,

        CancellationToken ct)

    {

        var invoice = await projectService.UpdateProjectInvoiceAsync(projectId, invoiceId, request, ct);

        return Ok(ApiResponse<ProjectInvoiceDto>.Ok(invoice));

    }



    [HttpDelete("{projectId:guid}/invoices/{invoiceId:guid}")]

    public async Task<ActionResult<ApiResponse<bool>>> DeleteProjectInvoice(

        Guid projectId,

        Guid invoiceId,

        CancellationToken ct)

    {

        var success = await projectService.DeleteProjectInvoiceAsync(projectId, invoiceId, ct);

        if (!success)

        {

            return NotFound(ApiResponse<bool>.Fail("NOT_FOUND", "Project invoice not found"));

        }

        return Ok(ApiResponse<bool>.Ok(true));

    }



    [HttpPost("{projectId:guid}/invoices/auto-generate")]

    public async Task<ActionResult<ApiResponse<AutoGenerateInvoicesSummaryDto>>> AutoGenerateInvoices(

        Guid projectId,

        CancellationToken ct)

    {

        var result = await projectService.AutoGenerateInvoicesAsync(projectId, ct);

        return Ok(ApiResponse<AutoGenerateInvoicesSummaryDto>.Ok(result));

    }



    // ── Project Documents Endpoints ──



    [HttpGet("{projectId:guid}/documents")]

    public async Task<ActionResult<ApiResponse<IReadOnlyList<ProjectDocumentDto>>>> GetProjectDocuments(

        Guid projectId,

        CancellationToken ct)

    {

        var docs = await projectService.GetProjectDocumentsAsync(projectId, ct);

        return Ok(ApiResponse<IReadOnlyList<ProjectDocumentDto>>.Ok(docs));

    }



    [HttpGet("{projectId:guid}/documents/{documentId:guid}")]

    public async Task<ActionResult<ApiResponse<ProjectDocumentDto>>> GetProjectDocumentById(

        Guid projectId,

        Guid documentId,

        CancellationToken ct)

    {

        var doc = await projectService.GetProjectDocumentByIdAsync(projectId, documentId, ct);

        if (doc == null)

        {

            return NotFound(ApiResponse<ProjectDocumentDto>.Fail("NOT_FOUND", "Project document not found"));

        }

        return Ok(ApiResponse<ProjectDocumentDto>.Ok(doc));

    }



    [HttpPost("{projectId:guid}/documents")]

    [Consumes("multipart/form-data")]

    public async Task<ActionResult<ApiResponse<ProjectDocumentDto>>> UploadProjectDocument(

        Guid projectId,

        [FromForm] UploadProjectDocumentRequest request,

        CancellationToken ct)

    {

        var docType = !string.IsNullOrWhiteSpace(request.DocumentType) ? request.DocumentType : request.Category;

        var doc = await projectService.UploadProjectDocumentAsync(projectId, docType, request.Description, request.File, ct);

        return CreatedAtAction(nameof(GetProjectDocumentById), new { projectId, documentId = doc.Id }, ApiResponse<ProjectDocumentDto>.Ok(doc));

    }



    [HttpGet("{projectId:guid}/documents/{documentId:guid}/download")]

    public async Task<IActionResult> DownloadProjectDocument(

        Guid projectId,

        Guid documentId,

        CancellationToken ct)

    {

        var (stream, contentType, downloadFileName) = await projectService.DownloadProjectDocumentAsync(projectId, documentId, ct);

        return File(stream, contentType, downloadFileName);

    }



    [HttpDelete("{projectId:guid}/documents/{documentId:guid}")]

    public async Task<ActionResult<ApiResponse<bool>>> DeleteProjectDocument(

        Guid projectId,

        Guid documentId,

        CancellationToken ct)

    {

        var success = await projectService.DeleteProjectDocumentAsync(projectId, documentId, ct);

        if (!success)

        {

            return NotFound(ApiResponse<bool>.Fail("NOT_FOUND", "Project document not found"));

        }

        return Ok(ApiResponse<bool>.Ok(true));

    }



    // ── Project Renewal Endpoint ──



    [HttpPost("{id:guid}/renew")]

    public async Task<ActionResult<ApiResponse<ProjectDto>>> RenewProject(

        Guid id,

        [FromBody] RenewProjectRequest request,

        CancellationToken ct)

    {

        var renewed = await projectService.RenewProjectAsync(id, request, ct);

        return CreatedAtAction(nameof(GetProjectById), new { id = renewed.Id }, ApiResponse<ProjectDto>.Ok(renewed));

    }



    // ── WBS Draft & Publish Endpoints ──



    [HttpPost("{id:guid}/wbs/draft")]
    [RequireRbac("project-wbs", RbacAccessType.Manage)]
    public async Task<ActionResult<ApiResponse<ProjectDto>>> SaveWbsDraft(

        Guid id,

        [FromBody] SaveWbsDraftRequest request,

        CancellationToken ct)

    {

        var project = await projectService.SaveWbsDraftAsync(id, request, ct);

        return Ok(ApiResponse<ProjectDto>.Ok(project));

    }



    [HttpPost("{id:guid}/wbs/publish")]
    [RequireRbac("project-wbs", RbacAccessType.Manage)]
    public async Task<ActionResult<ApiResponse<WbsPublishResultDto>>> PublishWbs(

        Guid id,

        [FromBody] PublishWbsRequest? request,

        CancellationToken ct)

    {

        var result = await projectService.PublishWbsAsync(id, request, ct);

        return Ok(ApiResponse<WbsPublishResultDto>.Ok(result));

    }



    // ── Project Team Members ──



    [HttpPut("{projectId:guid}/leadership")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<ProjectTeamMemberDto>>>> SetLeadership(

        Guid projectId,

        [FromBody] SetProjectLeadershipRequest request,

        CancellationToken ct)

    {
        var rbac = HttpContext.RequestServices.GetRequiredService<IRbacAuthorizationService>();
        if (request.SeniorProjectManagerIds != null)
        {
            var canManageSpm = await rbac.HasAccessAsync(User, "overview-senior-project-managers", RbacAccessType.Manage, ct);
            if (!canManageSpm)
            {
                return StatusCode(StatusCodes.Status403Forbidden,
                    ApiResponse<IReadOnlyList<ProjectTeamMemberDto>>.Fail("FORBIDDEN", "You do not have permission to manage Senior Project Managers."));
            }
        }

        if (request.ProjectManagerIds != null)
        {
            var canManagePm = await rbac.HasAccessAsync(User, "overview-project-managers", RbacAccessType.Manage, ct);
            if (!canManagePm)
            {
                return StatusCode(StatusCodes.Status403Forbidden,
                    ApiResponse<IReadOnlyList<ProjectTeamMemberDto>>.Fail("FORBIDDEN", "You do not have permission to manage Project Managers."));
            }
        }

        var items = await teamMemberService.SetLeadershipAsync(projectId, request, ct);

        return Ok(ApiResponse<IReadOnlyList<ProjectTeamMemberDto>>.Ok(items));

    }



    [HttpGet("{projectId:guid}/team-members")]

    public async Task<ActionResult<ApiResponse<IReadOnlyList<ProjectTeamMemberDto>>>> GetTeamMembers(

        Guid projectId,

        [FromQuery] bool shadow = false,

        CancellationToken ct = default)

    {

        var items = await teamMemberService.ListAsync(projectId, shadow, ct);

        return Ok(ApiResponse<IReadOnlyList<ProjectTeamMemberDto>>.Ok(items));

    }



    [HttpGet("{projectId:guid}/team-members/candidates")]

    public async Task<ActionResult<ApiResponse<IReadOnlyList<ProjectTeamCandidateDto>>>> SearchTeamCandidates(

        Guid projectId,

        [FromQuery] string? search,

        [FromQuery] int limit = 50,

        [FromQuery] bool internsOnly = false,

        CancellationToken ct = default)

    {

        var items = await teamMemberService.SearchCandidatesAsync(projectId, search, limit, internsOnly, ct);

        return Ok(ApiResponse<IReadOnlyList<ProjectTeamCandidateDto>>.Ok(items));

    }



    [HttpGet("{projectId:guid}/team-members/allocations")]

    public async Task<ActionResult<ApiResponse<IReadOnlyList<EmployeeAllocationBookingDto>>>> GetEmployeeAllocations(

        Guid projectId,

        [FromQuery] Guid employeeId,

        CancellationToken ct = default)

    {

        var items = await teamMemberService.ListOtherAllocationsAsync(projectId, employeeId, ct);

        return Ok(ApiResponse<IReadOnlyList<EmployeeAllocationBookingDto>>.Ok(items));

    }



    [HttpGet("service-escalation-stakeholders")]

    public async Task<ActionResult<ApiResponse<IReadOnlyList<ServiceEscalationStakeholderDto>>>> GetServiceEscalationStakeholders(

        CancellationToken ct)

    {

        var items = await serviceEscalationService.ListStakeholdersAsync(ct);

        return Ok(ApiResponse<IReadOnlyList<ServiceEscalationStakeholderDto>>.Ok(items));

    }



    [HttpGet("{projectId:guid}/service-escalations")]

    public async Task<ActionResult<ApiResponse<IReadOnlyList<ProjectServiceEscalationDto>>>> GetServiceEscalations(

        Guid projectId,

        CancellationToken ct)

    {

        var items = await serviceEscalationService.ListAsync(projectId, ct);

        return Ok(ApiResponse<IReadOnlyList<ProjectServiceEscalationDto>>.Ok(items));

    }



    [HttpPost("{projectId:guid}/service-escalations")]
    [Consumes("multipart/form-data")]
    [RequireRbac("project-wbs", RbacAccessType.Manage)]
    public async Task<ActionResult<ApiResponse<ProjectServiceEscalationDto>>> CreateServiceEscalation(

        Guid projectId,

        [FromForm] CreateProjectServiceEscalationForm request,

        CancellationToken ct)

    {

        var created = await serviceEscalationService.CreateAsync(projectId, request, ct);

        return Ok(ApiResponse<ProjectServiceEscalationDto>.Ok(created));

    }



    [HttpGet("{projectId:guid}/service-escalations/{escalationId:guid}/attachment")]

    public async Task<IActionResult> DownloadServiceEscalationAttachment(

        Guid projectId,

        Guid escalationId,

        CancellationToken ct)

    {

        var result = await serviceEscalationService.DownloadAttachmentAsync(projectId, escalationId, ct);

        if (result == null) return NotFound();



        Response.Headers["Content-Disposition"] = $"inline; filename=\"{result.Value.FileName}\"";

        return File(result.Value.Stream, result.Value.ContentType);

    }



    [HttpGet("extension-approvers")]

    public async Task<ActionResult<ApiResponse<IReadOnlyList<ExtensionApproverDto>>>> GetExtensionApprovers(

        CancellationToken ct)

    {

        var items = await extensionRequestService.ListApproversAsync(ct);

        return Ok(ApiResponse<IReadOnlyList<ExtensionApproverDto>>.Ok(items));

    }



    [HttpGet("{projectId:guid}/extension-requests")]

    public async Task<ActionResult<ApiResponse<IReadOnlyList<ProjectExtensionRequestDto>>>> GetExtensionRequests(

        Guid projectId,

        CancellationToken ct)

    {

        var items = await extensionRequestService.ListAsync(projectId, ct);

        return Ok(ApiResponse<IReadOnlyList<ProjectExtensionRequestDto>>.Ok(items));

    }



    [HttpPost("{projectId:guid}/extension-requests")]
    [RequireRbac(RbacCatalogCodes.HealthExtensionRequest, RbacAccessType.Manage)]
    public async Task<ActionResult<ApiResponse<ProjectExtensionRequestDto>>> CreateExtensionRequest(
        Guid projectId,
        [FromBody] CreateProjectExtensionRequest request,
        CancellationToken ct)
    {
        var created = await extensionRequestService.CreateAsync(projectId, request, ct);
        return Ok(ApiResponse<ProjectExtensionRequestDto>.Ok(created));
    }

    [HttpGet("extension-requests/pending-approvals")]
    [RequireRbac(RbacCatalogCodes.HealthExtensionRequest, RbacAccessType.View, RbacCatalogCodes.ActionApprovals, "approvals")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<PendingExtensionApprovalDto>>>> GetPendingExtensionApprovals(
        CancellationToken ct)
    {
        var items = await extensionRequestService.ListPendingApprovalsAsync(ct);
        return Ok(ApiResponse<IReadOnlyList<PendingExtensionApprovalDto>>.Ok(items));
    }

    [HttpPost("{projectId:guid}/extension-requests/{extensionRequestId:guid}/approve")]
    [RequireRbac(RbacCatalogCodes.HealthExtensionRequest, RbacAccessType.Manage, RbacCatalogCodes.ActionApprovals, "approvals")]
    public async Task<ActionResult<ApiResponse<ProjectExtensionRequestDto>>> ApproveExtensionRequest(
        Guid projectId,
        Guid extensionRequestId,
        [FromBody] ApproveExtensionRequestDto request,
        CancellationToken ct)
    {
        var updated = await extensionRequestService.ApproveAsync(projectId, extensionRequestId, request, ct);
        return Ok(ApiResponse<ProjectExtensionRequestDto>.Ok(updated));
    }

    [HttpPost("{projectId:guid}/extension-requests/{extensionRequestId:guid}/reject")]
    [RequireRbac(RbacCatalogCodes.HealthExtensionRequest, RbacAccessType.Manage, RbacCatalogCodes.ActionApprovals, "approvals")]
    public async Task<ActionResult<ApiResponse<ProjectExtensionRequestDto>>> RejectExtensionRequest(
        Guid projectId,
        Guid extensionRequestId,
        [FromBody] RejectExtensionRequestDto request,
        CancellationToken ct)
    {
        var updated = await extensionRequestService.RejectAsync(projectId, extensionRequestId, request, ct);
        return Ok(ApiResponse<ProjectExtensionRequestDto>.Ok(updated));
    }

    [HttpPost("{projectId:guid}/extension-requests/{extensionRequestId:guid}/action")]
    [RequireRbac(RbacCatalogCodes.ActionApprovals, RbacAccessType.View, "action-centre", "action-center", RbacCatalogCodes.HealthExtensionRequest, "approvals", RbacCatalogCodes.Projects)]
    public async Task<ActionResult<ApiResponse<ProjectExtensionRequestDto>>> TakeExtensionAction(
        Guid projectId,
        Guid extensionRequestId,
        [FromBody] TakeExtensionActionRequest request,
        CancellationToken ct)
    {
        var updated = await extensionRequestService.TakeActionAsync(projectId, extensionRequestId, request, ct);
        return Ok(ApiResponse<ProjectExtensionRequestDto>.Ok(updated));
    }

    [HttpPost("{projectId:guid}/extension-requests/{extensionRequestId:guid}/comments")]
    [RequireRbac(RbacCatalogCodes.ActionApprovals, RbacAccessType.View, "action-centre", "action-center", RbacCatalogCodes.HealthExtensionRequest, "approvals", RbacCatalogCodes.Projects)]
    public async Task<ActionResult<ApiResponse<ProjectExtensionRequestDto>>> AddExtensionComment(
        Guid projectId,
        Guid extensionRequestId,
        [FromBody] AddExtensionCommentRequest request,
        CancellationToken ct)
    {
        var updated = await extensionRequestService.AddCommentAsync(projectId, extensionRequestId, request, ct);
        return Ok(ApiResponse<ProjectExtensionRequestDto>.Ok(updated));
    }



    [HttpGet("{projectId:guid}/interviews")]

    public async Task<ActionResult<ApiResponse<IReadOnlyList<ProjectInterviewDto>>>> GetInterviews(

        Guid projectId,

        CancellationToken ct)

    {

        var items = await interviewService.ListAsync(projectId, ct);

        return Ok(ApiResponse<IReadOnlyList<ProjectInterviewDto>>.Ok(items));

    }



    [HttpPost("{projectId:guid}/interviews")]
    [RequireRbac(RbacCatalogCodes.HealthCustomerEngagement, RbacAccessType.Manage)]
    public async Task<ActionResult<ApiResponse<ProjectInterviewDto>>> CreateInterview(
        Guid projectId,
        [FromBody] CreateProjectInterviewRequest request,
        CancellationToken ct)
    {
        var created = await interviewService.CreateAsync(projectId, request, ct);
        return Ok(ApiResponse<ProjectInterviewDto>.Ok(created));
    }

    [HttpPut("{projectId:guid}/interviews/{interviewId:guid}")]
    [RequireRbac(RbacCatalogCodes.HealthCustomerEngagement, RbacAccessType.Manage)]
    public async Task<ActionResult<ApiResponse<ProjectInterviewDto>>> UpdateInterview(
        Guid projectId,
        Guid interviewId,
        [FromBody] UpdateProjectInterviewRequest request,
        CancellationToken ct)
    {
        var updated = await interviewService.UpdateAsync(projectId, interviewId, request, ct);
        return Ok(ApiResponse<ProjectInterviewDto>.Ok(updated));
    }



    [HttpGet("{projectId:guid}/team-members/{employeeId:guid}/workload")]
    [HttpGet("resources/{employeeId:guid}/workload")]
    public async Task<ActionResult<ApiResponse<EmployeeWorkloadDto>>> GetEmployeeWorkload(
        Guid employeeId,
        [FromRoute] Guid? projectId,
        CancellationToken ct)
    {
        var workload = await teamMemberService.GetEmployeeWorkloadAsync(employeeId, projectId, ct);
        return Ok(ApiResponse<EmployeeWorkloadDto>.Ok(workload));
    }

[HttpGet("{projectId:guid}/team-members/{memberId:guid}")]

    public async Task<ActionResult<ApiResponse<ProjectTeamMemberDto>>> GetTeamMember(

        Guid projectId,

        Guid memberId,

        CancellationToken ct)

    {

        var item = await teamMemberService.GetByIdAsync(projectId, memberId, ct);

        if (item is null)

        {

            return NotFound(ApiResponse<ProjectTeamMemberDto>.Fail("NOT_FOUND", "Project team member not found"));

        }

        return Ok(ApiResponse<ProjectTeamMemberDto>.Ok(item));

    }



    [HttpPost("{projectId:guid}/team-members")]
    [RequireRbac("project-team", RbacAccessType.Manage)]
    public async Task<ActionResult<ApiResponse<ProjectTeamMemberDto>>> AddTeamMember(

        Guid projectId,

        [FromBody] CreateProjectTeamMemberRequest request,

        CancellationToken ct)

    {
        if (request.IsTeamLead)
        {
            var rbac = HttpContext.RequestServices.GetRequiredService<IRbacAuthorizationService>();
            var canManageTl = await rbac.HasAccessAsync(User, "overview-team-leads", RbacAccessType.Manage, ct);
            if (!canManageTl)
            {
                return StatusCode(StatusCodes.Status403Forbidden,
                    ApiResponse<ProjectTeamMemberDto>.Fail("FORBIDDEN", "You do not have permission to manage Team Leads."));
            }
        }

        var created = await teamMemberService.AddAsync(projectId, request, ct);

        return CreatedAtAction(

            nameof(GetTeamMember),

            new { projectId, memberId = created.Id },

            ApiResponse<ProjectTeamMemberDto>.Ok(created));

    }



    [HttpPut("{projectId:guid}/team-members/{memberId:guid}")]
    [RequireRbac("project-team", RbacAccessType.Manage)]
    public async Task<ActionResult<ApiResponse<ProjectTeamMemberDto>>> UpdateTeamMember(

        Guid projectId,

        Guid memberId,

        [FromBody] UpdateProjectTeamMemberRequest request,

        CancellationToken ct)

    {
        if (request.IsTeamLead.HasValue)
        {
            var rbac = HttpContext.RequestServices.GetRequiredService<IRbacAuthorizationService>();
            var canManageTl = await rbac.HasAccessAsync(User, "overview-team-leads", RbacAccessType.Manage, ct);
            if (!canManageTl)
            {
                return StatusCode(StatusCodes.Status403Forbidden,
                    ApiResponse<ProjectTeamMemberDto>.Fail("FORBIDDEN", "You do not have permission to manage Team Leads."));
            }
        }

        var updated = await teamMemberService.UpdateAsync(projectId, memberId, request, ct);

        return Ok(ApiResponse<ProjectTeamMemberDto>.Ok(updated));

    }



    [HttpDelete("{projectId:guid}/team-members/{memberId:guid}")]
    [RequireRbac("project-team", RbacAccessType.Manage)]
    public async Task<ActionResult<ApiResponse<bool>>> RemoveTeamMember(

        Guid projectId,

        Guid memberId,

        CancellationToken ct)

    {

        var success = await teamMemberService.RemoveAsync(projectId, memberId, ct);

        if (!success)

        {

            return NotFound(ApiResponse<bool>.Fail("NOT_FOUND", "Project team member not found"));

        }

        return Ok(ApiResponse<bool>.Ok(true));

    }



    [HttpGet("my-assigned-projects")]

    public async Task<ActionResult<ApiResponse<IReadOnlyList<AssignedProjectSummaryDto>>>> GetMyAssignedProjects(

        CancellationToken ct)

    {

        var list = await issueService.GetEmployeeAssignedProjectsAsync(ct);

        return Ok(ApiResponse<IReadOnlyList<AssignedProjectSummaryDto>>.Ok(list));

    }



    [HttpGet("{projectId:guid}/issues")]

    public async Task<ActionResult<ApiResponse<IReadOnlyList<ProjectIssueDto>>>> GetProjectIssues(

        Guid projectId,

        CancellationToken ct)

    {

        var issues = await issueService.GetProjectIssuesAsync(projectId, ct);

        return Ok(ApiResponse<IReadOnlyList<ProjectIssueDto>>.Ok(issues));

    }



    [HttpPost("{projectId:guid}/issues")]
    [RequireRbac(RbacCatalogCodes.HealthIssues, RbacAccessType.Manage)]
    public async Task<ActionResult<ApiResponse<ProjectIssueDto>>> CreateProjectIssue(
        Guid projectId,
        [FromBody] CreateProjectIssueRequest request,
        CancellationToken ct)
    {
        var issue = await issueService.CreateIssueAsync(projectId, request, ct);
        return Ok(ApiResponse<ProjectIssueDto>.Ok(issue));
    }

    [HttpPost("issues")]
    [RequireRbac(RbacCatalogCodes.HealthIssues, RbacAccessType.Manage)]
    public async Task<ActionResult<ApiResponse<ProjectIssueDto>>> CreateProjectIssueDirect(
        [FromBody] CreateProjectIssueRequest request,
        CancellationToken ct)
    {
        if (request.ProjectId is not Guid pId || pId == Guid.Empty)
        {
            return BadRequest(ApiResponse<ProjectIssueDto>.Fail("VALIDATION_ERROR", "Project is required."));
        }

        var issue = await issueService.CreateIssueAsync(pId, request, ct);
        return Ok(ApiResponse<ProjectIssueDto>.Ok(issue));
    }



    [HttpGet("{projectId:guid}/alerts")]

    public async Task<ActionResult<ApiResponse<IReadOnlyList<ProjectAlertDto>>>> GetProjectAlerts(

        Guid projectId,

        CancellationToken ct)

    {

        var alerts = await issueService.GetProjectAlertsAsync(projectId, ct);

        return Ok(ApiResponse<IReadOnlyList<ProjectAlertDto>>.Ok(alerts));

    }



    [HttpPut("{projectId:guid}/alerts/{alertId:guid}/status")]

    public async Task<ActionResult<ApiResponse<ProjectAlertDto>>> UpdateAlertStatus(

        Guid projectId,

        Guid alertId,

        [FromBody] UpdateAlertStatusRequest request,

        CancellationToken ct)

    {

        var alert = await issueService.UpdateAlertStatusAsync(projectId, alertId, request.Status, request.Comment, ct);

        return Ok(ApiResponse<ProjectAlertDto>.Ok(alert));

    }



    [HttpGet("{projectId:guid}/appreciations")]

    public async Task<ActionResult<ApiResponse<IReadOnlyList<ProjectAppreciationDto>>>> GetAppreciations(

        Guid projectId,

        CancellationToken ct)

    {

        var items = await appreciationService.ListAsync(projectId, ct);

        return Ok(ApiResponse<IReadOnlyList<ProjectAppreciationDto>>.Ok(items));

    }



    [HttpPost("{projectId:guid}/appreciations")]
    [RequireRbac(RbacCatalogCodes.HealthAppreciation, RbacAccessType.Manage)]
    public async Task<ActionResult<ApiResponse<ProjectAppreciationDto>>> CreateAppreciation(
        Guid projectId,
        [FromBody] CreateProjectAppreciationRequest request,
        CancellationToken ct)
    {
        var created = await appreciationService.CreateAsync(projectId, request, ct);
        return Ok(ApiResponse<ProjectAppreciationDto>.Ok(created));
    }



    // ── Project Feedbacks & Feedback Requests ──



    [HttpGet("{projectId:guid}/feedbacks")]

    public async Task<ActionResult<ApiResponse<IReadOnlyList<ProjectFeedbackDto>>>> GetFeedbacks(

        Guid projectId,

        [FromQuery] Guid? employeeId,

        CancellationToken ct)

    {

        var items = await feedbackService.ListByProjectAsync(projectId, employeeId, ct);

        return Ok(ApiResponse<IReadOnlyList<ProjectFeedbackDto>>.Ok(items));

    }



    [HttpPost("{projectId:guid}/feedbacks")]

    public async Task<ActionResult<ApiResponse<ProjectFeedbackDto>>> CreateFeedback(

        Guid projectId,

        [FromBody] CreateProjectFeedbackRequest request,

        CancellationToken ct)

    {

        var created = await feedbackService.CreateAsync(projectId, request, ct);

        return Ok(ApiResponse<ProjectFeedbackDto>.Ok(created));

    }



    // ── Additional Customer Requirements ──



    [HttpGet("{projectId:guid}/additional-requirements")]

    public async Task<ActionResult<ApiResponse<IReadOnlyList<ProjectAdditionalRequirementDto>>>> GetAdditionalRequirements(

        Guid projectId,

        CancellationToken ct)

    {

        var items = await additionalRequirementService.ListAsync(projectId, ct);

        return Ok(ApiResponse<IReadOnlyList<ProjectAdditionalRequirementDto>>.Ok(items));

    }



    [HttpPost("{projectId:guid}/additional-requirements")]
    [Consumes("multipart/form-data")]
    [RequireRbac(RbacCatalogCodes.HealthCustomerEngagement, RbacAccessType.Manage)]
    public async Task<ActionResult<ApiResponse<ProjectAdditionalRequirementDto>>> CreateAdditionalRequirement(
        Guid projectId,
        [FromForm] CreateProjectAdditionalRequirementRequest request,
        CancellationToken ct)
    {
        var created = await additionalRequirementService.CreateAsync(projectId, request, request.AttachmentFile, ct);
        return Ok(ApiResponse<ProjectAdditionalRequirementDto>.Ok(created));
    }

    [HttpPost("{projectId:guid}/additional-requirements/{requirementId}/approve")]
    [RequireRbac(RbacCatalogCodes.ActionApprovals, RbacAccessType.View, "action-centre", "action-center", RbacCatalogCodes.HealthCustomerEngagement, "approvals", RbacCatalogCodes.Projects)]
    public async Task<ActionResult<ApiResponse<ProjectAdditionalRequirementDto>>> ApproveAdditionalRequirement(
        Guid projectId,
        string requirementId,
        [FromBody] ApproveAdditionalRequirementRequest request,
        CancellationToken ct)
    {
        var approved = await additionalRequirementService.ApproveByIdentifierAsync(projectId, requirementId, request, ct);
        return Ok(ApiResponse<ProjectAdditionalRequirementDto>.Ok(approved));
    }

    [HttpPost("{projectId:guid}/additional-requirements/{requirementId}/reject")]
    [RequireRbac(RbacCatalogCodes.ActionApprovals, RbacAccessType.View, "action-centre", "action-center", RbacCatalogCodes.HealthCustomerEngagement, "approvals", RbacCatalogCodes.Projects)]
    public async Task<ActionResult<ApiResponse<ProjectAdditionalRequirementDto>>> RejectAdditionalRequirement(
        Guid projectId,
        string requirementId,
        [FromBody] RejectAdditionalRequirementRequest request,
        CancellationToken ct)
    {
        var rejected = await additionalRequirementService.RejectByIdentifierAsync(projectId, requirementId, request, ct);
        return Ok(ApiResponse<ProjectAdditionalRequirementDto>.Ok(rejected));
    }

    [HttpPost("{projectId:guid}/additional-requirements/{requirementId}/action")]
    [RequireRbac(RbacCatalogCodes.ActionApprovals, RbacAccessType.View, "action-centre", "action-center", RbacCatalogCodes.HealthCustomerEngagement, "approvals", RbacCatalogCodes.Projects)]
    public async Task<ActionResult<ApiResponse<ProjectAdditionalRequirementDto>>> TakeActionAdditionalRequirement(
        Guid projectId,
        string requirementId,
        [FromBody] AdditionalRequirementActionRequest request,
        CancellationToken ct)
    {
        var result = await additionalRequirementService.TakeActionByIdentifierAsync(projectId, requirementId, request, ct);
        return Ok(ApiResponse<ProjectAdditionalRequirementDto>.Ok(result));
    }

    [HttpPost("{projectId:guid}/additional-requirements/{requirementId}/comments")]
    [RequireRbac(RbacCatalogCodes.ActionApprovals, RbacAccessType.View, "action-centre", "action-center", RbacCatalogCodes.HealthCustomerEngagement, "approvals", RbacCatalogCodes.Projects)]
    public async Task<ActionResult<ApiResponse<ProjectAdditionalRequirementDto>>> AddCommentAdditionalRequirement(
        Guid projectId,
        string requirementId,
        [FromBody] AddRequirementCommentRequest request,
        CancellationToken ct)
    {
        var result = await additionalRequirementService.AddCommentByIdentifierAsync(projectId, requirementId, request, ct);
        return Ok(ApiResponse<ProjectAdditionalRequirementDto>.Ok(result));
    }


    [HttpPost("{projectId:guid}/allocation-requests")]
    [RequireRbac("project-team", RbacAccessType.Manage, "team-dashboard", "my-team", "my-reportees", "all-employees")]
    public async Task<ActionResult<ApiResponse<ProjectResourceAllocationRequestDto>>> RequestAllocation(
        Guid projectId,
        [FromBody] CreateResourceAllocationRequest request,
        CancellationToken ct)
    {
        var result = await teamMemberService.RequestAllocationAsync(projectId, request, ct);
        return Ok(ApiResponse<ProjectResourceAllocationRequestDto>.Ok(result));
    }

    [HttpGet("{projectId:guid}/allocation-requests")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<ProjectResourceAllocationRequestDto>>>> GetProjectAllocationRequests(
        Guid projectId,
        CancellationToken ct)
    {
        var items = await teamMemberService.ListProjectAllocationRequestsAsync(projectId, ct);
        return Ok(ApiResponse<IReadOnlyList<ProjectResourceAllocationRequestDto>>.Ok(items));
    }

    [HttpPost("{projectId:guid}/allocation-requests/{requestId}/action")]
    public async Task<ActionResult<ApiResponse<ProjectResourceAllocationRequestDto>>> TakeAllocationAction(
        Guid projectId,
        string requestId,
        [FromBody] ResourceAllocationActionRequest request,
        CancellationToken ct)
    {
        var result = await teamMemberService.TakeAllocationActionAsync(projectId, requestId, request, ct);
        return Ok(ApiResponse<ProjectResourceAllocationRequestDto>.Ok(result));
    }

}

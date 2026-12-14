using Microsoft.AspNetCore.Mvc;
using PMS.API.Infrastructure.Authorization;
using PMS.API.Infrastructure.Storage;
using PMS.API.Modules.Catalogs.DTOs;
using PMS.API.Modules.Catalogs.Services;
using PMS.API.Shared.Constants;
using PMS.API.Modules.Customers.Services;
using PMS.API.Modules.Customers.DTOs;
using PMS.API.Shared.BulkImport;
using PMS.API.Shared.Common.Wrappers;

namespace PMS.API.Modules.Customers.Controllers;

[ApiController]
[Route("api/v1/clients")]
public class ClientsController(
    IClientService clients,
    IClientBulkImportService bulkImport,
    ICatalogService catalogs,
    IFileStorageService storage,
    IClientManagerChangeService managerChanges) : ControllerBase
{
    [HttpGet]
    [RequireRbac("customers", RbacAccessType.View, "projects", "project-detail")]
    public async Task<ActionResult<ApiResponse<PagedResult<ClientDto>>>> List(
        [FromQuery] int page = 1,
        [FromQuery] int perPage = 20,
        [FromQuery] string? search = null,
        CancellationToken ct = default)
    {
        page = Math.Max(1, page);
        perPage = Math.Clamp(perPage, 1, 100);
        var result = await clients.GetClientsAsync(page, perPage, search, ct);

        return Ok(ApiResponse<PagedResult<ClientDto>>.Ok(result, new ApiMeta
        {
            Total = result.Total,
            Page = result.Page,
            PerPage = result.PerPage,
            TotalPages = result.TotalPages,
        }));
    }

    [HttpGet("next-code")]
    public async Task<ActionResult<ApiResponse<string>>> GetNextCode(CancellationToken ct)
    {
        var code = await clients.GetNextClientCodeAsync(ct);
        return Ok(ApiResponse<string>.Ok(code));
    }

    [HttpGet("bulk/sample")]
    [RequireRbac("customers", RbacAccessType.View)]
    public async Task<IActionResult> BulkSample(CancellationToken ct)
    {
        var bytes = await bulkImport.BuildSampleAsync(ct);
        return File(
            bytes,
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            "customers-bulk-upload-sample.xlsx");
    }

    [HttpPost("bulk")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(BulkExcelHelper.MaxBytes)]
    [RequireRbac("customers", RbacAccessType.Manage)]
    public async Task<ActionResult<ApiResponse<BulkUploadResult>>> BulkUpload(
        [FromForm] BulkUploadFileRequest request,
        CancellationToken ct)
    {
        BulkExcelHelper.ValidateExcelFile(request?.File);
        await using var stream = request!.File.OpenReadStream();
        var result = await bulkImport.ImportAsync(stream, ct);
        return Ok(ApiResponse<BulkUploadResult>.Ok(result));
    }

    [HttpGet("{id:guid}")]
    [RequireRbac("customer-detail", RbacAccessType.View, "customers", "projects", "project-detail")]
    public async Task<ActionResult<ApiResponse<ClientDto>>> Get(Guid id, CancellationToken ct)
    {
        var client = await clients.GetClientAsync(id, ct);
        return client is null ? NotFound(ApiResponse<ClientDto>.Fail("NOT_FOUND", "Client not found."))
            : Ok(ApiResponse<ClientDto>.Ok(client));
    }

    [HttpPost]
    [RequireRbac("customers", RbacAccessType.Manage)]
    public async Task<ActionResult<ApiResponse<ClientDto>>> Create(CreateClientRequest request, CancellationToken ct)
    {
        var client = await clients.CreateClientAsync(request, ct);
        return CreatedAtAction(nameof(Get), new { id = client.Id }, ApiResponse<ClientDto>.Ok(client));
    }

    [HttpPut("{id:guid}")]
    [RequireRbac("customer-detail", RbacAccessType.Manage, "customers")]
    public async Task<ActionResult<ApiResponse<ClientDto>>> Update(Guid id, UpdateClientRequest request, CancellationToken ct)
    {
        var client = await clients.UpdateClientAsync(id, request, ct);
        return client is null ? NotFound(ApiResponse<ClientDto>.Fail("NOT_FOUND", "Client not found."))
            : Ok(ApiResponse<ClientDto>.Ok(client));
    }

    [HttpGet("{id:guid}/manager-change-requests")]
    [RequireRbac("customer-detail", RbacAccessType.View, "customers")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<ManagerChangeApprovalDto>>>> GetManagerChangeRequests(
        Guid id,
        CancellationToken ct)
    {
        var items = await managerChanges.ListForClientAsync(id, ct);
        return Ok(ApiResponse<IReadOnlyList<ManagerChangeApprovalDto>>.Ok(items));
    }

    [HttpPost("{id:guid}/manager-change-requests")]
    [RequireRbac("customer-detail", RbacAccessType.Manage, "customers")]
    public async Task<ActionResult<ApiResponse<ManagerChangeApprovalDto>>> RequestManagerChange(
        Guid id,
        [FromBody] CreateManagerChangeRequest request,
        CancellationToken ct)
    {
        var created = await managerChanges.SubmitChangeRequestAsync(id, request, ct);
        return Ok(ApiResponse<ManagerChangeApprovalDto>.Ok(created));
    }

    [HttpDelete("{id:guid}")]
    [RequireRbac("customers", RbacAccessType.Manage)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var deleted = await clients.SoftDeleteClientAsync(id, ct);
        return deleted ? NoContent() : NotFound(ApiResponse<ClientDto>.Fail("NOT_FOUND", "Client not found."));
    }

    /// <summary>Uploads the client's KYC document into the Documents/KYC folder and stores its reference.</summary>
    [HttpPost("{id:guid}/kyc")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(21 * 1024 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = 21 * 1024 * 1024)]
    [RequireRbac("customer-detail", RbacAccessType.Manage, "customers")]
    public async Task<ActionResult<ApiResponse<ClientDto>>> UploadKyc(Guid id, IFormFile file, CancellationToken ct)
    {
        if (file is null || file.Length == 0)
        {
            return BadRequest(ApiResponse<ClientDto>.Fail("NO_FILE", "Please attach a KYC document."));
        }

        var kycRef = await clients.GetClientKycRefAsync(id, ct);
        if (kycRef is null)
        {
            return NotFound(ApiResponse<ClientDto>.Fail("NOT_FOUND", "Client not found."));
        }

        var stored = await storage.SaveKycDocumentAsync(kycRef.Value.ClientName, file, ct);
        var updated = await clients.SetClientKycAsync(id, stored.OriginalFileName, stored.RelativePath, ct);
        return updated is null
            ? NotFound(ApiResponse<ClientDto>.Fail("NOT_FOUND", "Client not found."))
            : Ok(ApiResponse<ClientDto>.Ok(updated));
    }

    /// <summary>Streams the stored KYC document (inline preview, or download=true for attachment).</summary>
    [HttpGet("{id:guid}/kyc")]
    public async Task<IActionResult> GetKyc(Guid id, [FromQuery] bool download = false, CancellationToken ct = default)
    {
        var kycRef = await clients.GetClientKycRefAsync(id, ct);
        if (kycRef is null)
        {
            return NotFound(ApiResponse<object>.Fail("NOT_FOUND", "Client not found."));
        }

        var lookup = !string.IsNullOrWhiteSpace(kycRef.Value.KycPath)
            ? kycRef.Value.KycPath!
            : kycRef.Value.KycName;

        if (string.IsNullOrWhiteSpace(lookup))
        {
            return NotFound(ApiResponse<object>.Fail("NO_KYC", "No KYC document is attached to this client."));
        }

        var fileResult = storage.GetKycFileStream(lookup);
        if (fileResult is null)
        {
            return NotFound(ApiResponse<object>.Fail("FILE_NOT_FOUND", "The KYC document file was not found on the server."));
        }

        var (stream, contentType, _) = fileResult.Value;
        var downloadName = string.IsNullOrWhiteSpace(kycRef.Value.KycName) ? "kyc-document" : kycRef.Value.KycName!;

        if (download)
        {
            return File(stream, contentType, downloadName);
        }

        Response.Headers["Content-Disposition"] = $"inline; filename=\"{downloadName.Replace("\"", "")}\"";
        return File(stream, contentType);
    }

    /// <summary>Uploads a sub-venture's KYC document into Documents/KYC and stores its reference.</summary>
    [HttpPost("{clientId:guid}/subventures/{subVentureId:guid}/kyc")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(21 * 1024 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = 21 * 1024 * 1024)]
    [RequireRbac("customer-detail", RbacAccessType.Manage, "customers")]
    public async Task<ActionResult<ApiResponse<ClientDto>>> UploadSubVentureKyc(Guid clientId, Guid subVentureId, IFormFile file, CancellationToken ct)
    {
        if (file is null || file.Length == 0)
        {
            return BadRequest(ApiResponse<ClientDto>.Fail("NO_FILE", "Please attach a KYC document."));
        }

        var kycRef = await clients.GetSubVentureKycRefAsync(clientId, subVentureId, ct);
        if (kycRef is null)
        {
            return NotFound(ApiResponse<ClientDto>.Fail("NOT_FOUND", "Client or sub-venture not found."));
        }

        var label = $"{kycRef.Value.ClientName}_{kycRef.Value.SubVentureName}";
        var stored = await storage.SaveKycDocumentAsync(label, file, ct);
        var updated = await clients.SetSubVentureKycAsync(clientId, subVentureId, stored.OriginalFileName, stored.RelativePath, ct);
        return updated is null
            ? NotFound(ApiResponse<ClientDto>.Fail("NOT_FOUND", "Client or sub-venture not found."))
            : Ok(ApiResponse<ClientDto>.Ok(updated));
    }

    /// <summary>Streams a sub-venture's stored KYC document (inline preview, or download=true for attachment).</summary>
    [HttpGet("{clientId:guid}/subventures/{subVentureId:guid}/kyc")]
    public async Task<IActionResult> GetSubVentureKyc(Guid clientId, Guid subVentureId, [FromQuery] bool download = false, CancellationToken ct = default)
    {
        var kycRef = await clients.GetSubVentureKycRefAsync(clientId, subVentureId, ct);
        if (kycRef is null)
        {
            return NotFound(ApiResponse<object>.Fail("NOT_FOUND", "Client or sub-venture not found."));
        }

        var lookup = !string.IsNullOrWhiteSpace(kycRef.Value.KycPath)
            ? kycRef.Value.KycPath!
            : kycRef.Value.KycName;

        if (string.IsNullOrWhiteSpace(lookup))
        {
            return NotFound(ApiResponse<object>.Fail("NO_KYC", "No KYC document is attached to this sub-venture."));
        }

        var fileResult = storage.GetKycFileStream(lookup);
        if (fileResult is null)
        {
            return NotFound(ApiResponse<object>.Fail("FILE_NOT_FOUND", "The KYC document file was not found on the server."));
        }

        var (stream, contentType, _) = fileResult.Value;
        var downloadName = string.IsNullOrWhiteSpace(kycRef.Value.KycName) ? "kyc-document" : kycRef.Value.KycName!;

        if (download)
        {
            return File(stream, contentType, downloadName);
        }

        Response.Headers["Content-Disposition"] = $"inline; filename=\"{downloadName.Replace("\"", "")}\"";
        return File(stream, contentType);
    }

    [HttpGet("meta/industries")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<string>>>> Industries(CancellationToken ct)
    {
        return Ok(ApiResponse<IReadOnlyList<string>>.Ok(await clients.GetIndustriesAsync(ct)));
    }

    [HttpGet("meta/countries")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<CatalogOptionDto>>>> Countries(CancellationToken ct)
    {
        return Ok(ApiResponse<IReadOnlyList<CatalogOptionDto>>.Ok(await catalogs.GetCountriesAsync(ct)));
    }

    [HttpGet("meta/cities")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<CityCatalogOptionDto>>>> Cities(
        [FromQuery] Guid? countryId,
        CancellationToken ct)
    {
        return Ok(ApiResponse<IReadOnlyList<CityCatalogOptionDto>>.Ok(
            await catalogs.GetCitiesAsync(countryId, ct)));
    }
}

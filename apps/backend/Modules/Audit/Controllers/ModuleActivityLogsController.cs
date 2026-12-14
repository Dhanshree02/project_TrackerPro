using Microsoft.AspNetCore.Mvc;
using PMS.API.Infrastructure.Authorization;
using PMS.API.Modules.Audit.DTOs;
using PMS.API.Modules.Audit.Services;
using PMS.API.Shared.Common.Wrappers;

namespace PMS.API.Modules.Audit.Controllers;

[ApiController]
[Route("api/v1/activity-logs")]
public sealed class ModuleActivityLogsController(
    IModuleActivityLogService activityLogs,
    ICurrentUserService currentUser) : ControllerBase
{
    [HttpGet("{module}")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<ModuleActivityLogDto>>>> List(
        string module,
        [FromQuery] string? entityId = null,
        [FromQuery] string? action = null,
        [FromQuery] string? search = null,
        [FromQuery] int limit = 250,
        CancellationToken ct = default)
    {
        if (!string.Equals(currentUser.Role?.Trim(), "Admin", StringComparison.OrdinalIgnoreCase))
        {
            return StatusCode(
                StatusCodes.Status403Forbidden,
                ApiResponse<object>.Fail("FORBIDDEN", "Activity logs are accessible to Admin login only."));
        }

        var canonicalModule = module.Trim().ToLowerInvariant() switch
        {
            "customers" => AuditModuleNames.Customers,
            "projects" => AuditModuleNames.Projects,
            "settings" => AuditModuleNames.Settings,
            _ => null,
        };

        if (canonicalModule is null)
        {
            return BadRequest(ApiResponse<object>.Fail(
                "INVALID_MODULE",
                "Module must be one of: customers, projects, settings."));
        }

        var items = await activityLogs.GetLogsAsync(canonicalModule, entityId, action, search, limit, ct);
        return Ok(ApiResponse<IReadOnlyList<ModuleActivityLogDto>>.Ok(items));
    }
}


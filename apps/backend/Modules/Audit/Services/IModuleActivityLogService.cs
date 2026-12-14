using PMS.API.Modules.Audit.DTOs;

namespace PMS.API.Modules.Audit.Services;

public static class AuditModuleNames
{
    public const string Customers = "Customers";
    public const string Projects = "Projects";
    public const string Settings = "Settings";
}

public static class AuditActionNames
{
    public const string Created = "Created";
    public const string Updated = "Updated";
    public const string Deleted = "Deleted";
}

public interface IModuleActivityLogService
{
    Task LogAsync(
        string module,
        string entityType,
        string? entityId,
        string? entityName,
        string action,
        string? details = null,
        CancellationToken ct = default);

    Task<IReadOnlyList<ModuleActivityLogDto>> GetLogsAsync(
        string module,
        string? entityId = null,
        string? action = null,
        string? search = null,
        int limit = 250,
        CancellationToken ct = default);
}


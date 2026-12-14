namespace PMS.API.Modules.Audit.DTOs;

public sealed record ModuleActivityLogDto(
    Guid Id,
    string Module,
    string EntityType,
    string? EntityId,
    string? EntityName,
    string Action,
    Guid? PerformedByUserId,
    string PerformedByName,
    string PerformedByEmail,
    string? Details,
    DateTime CreatedAtUtc);


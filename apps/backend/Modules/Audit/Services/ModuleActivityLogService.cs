using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PMS.API.Infrastructure.Authorization;
using PMS.API.Infrastructure.Persistence;
using PMS.API.Modules.Audit.DTOs;
using PMS.API.Modules.Audit.Models;

namespace PMS.API.Modules.Audit.Services;

public sealed class ModuleActivityLogService(
    AppDbContext db,
    ICurrentUserService currentUser,
    ILogger<ModuleActivityLogService> logger) : IModuleActivityLogService
{
    public async Task LogAsync(
        string module,
        string entityType,
        string? entityId,
        string? entityName,
        string action,
        string? details = null,
        CancellationToken ct = default)
    {
        try
        {
            var actorName = !string.IsNullOrWhiteSpace(currentUser.Name)
                ? currentUser.Name.Trim()
                : !string.IsNullOrWhiteSpace(currentUser.Email)
                    ? currentUser.Email.Trim()
                    : "System User";

            var actorEmail = !string.IsNullOrWhiteSpace(currentUser.Email)
                ? currentUser.Email.Trim()
                : string.Empty;

            var entry = new ModuleActivityLog
            {
                Module = module.Trim(),
                EntityType = entityType.Trim(),
                EntityId = string.IsNullOrWhiteSpace(entityId) ? null : Truncate(entityId.Trim(), 120),
                EntityName = string.IsNullOrWhiteSpace(entityName) ? null : Truncate(entityName.Trim(), 255),
                Action = action.Trim(),
                PerformedByUserId = currentUser.UserId,
                PerformedByName = Truncate(actorName, 255),
                PerformedByEmail = Truncate(actorEmail, 255),
                Details = string.IsNullOrWhiteSpace(details) ? null : details.Trim(),
                CreatedAtUtc = DateTime.UtcNow,
            };

            db.ModuleActivityLogs.Add(entry);
            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex,
                "Failed to record module activity log for {Module} {Action} {EntityType} ({EntityId}).",
                module, action, entityType, entityId);
        }
    }

    public async Task<IReadOnlyList<ModuleActivityLogDto>> GetLogsAsync(
        string module,
        string? entityId = null,
        string? action = null,
        string? search = null,
        int limit = 250,
        CancellationToken ct = default)
    {
        var query = db.ModuleActivityLogs
            .AsNoTracking()
            .Where(l => l.Module == module);

        if (!string.IsNullOrWhiteSpace(entityId))
        {
            var idFilter = entityId.Trim();
            query = query.Where(l => l.EntityId == idFilter);
        }

        if (!string.IsNullOrWhiteSpace(action))
        {
            var actionFilter = action.Trim().ToLower();
            query = query.Where(l => l.Action.ToLower() == actionFilter);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var needle = search.Trim().ToLower();
            query = query.Where(l =>
                l.EntityType.ToLower().Contains(needle) ||
                (l.EntityName != null && l.EntityName.ToLower().Contains(needle)) ||
                l.PerformedByName.ToLower().Contains(needle) ||
                l.PerformedByEmail.ToLower().Contains(needle) ||
                (l.Details != null && l.Details.ToLower().Contains(needle)));
        }

        return await query
            .OrderByDescending(l => l.CreatedAtUtc)
            .Take(Math.Clamp(limit, 1, 500))
            .Select(l => new ModuleActivityLogDto(
                l.Id,
                l.Module,
                l.EntityType,
                l.EntityId,
                l.EntityName,
                l.Action,
                l.PerformedByUserId,
                l.PerformedByName,
                l.PerformedByEmail,
                l.Details,
                l.CreatedAtUtc))
            .ToListAsync(ct);
    }

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];
}


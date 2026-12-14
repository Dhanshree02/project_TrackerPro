using PMS.API.Shared.Common.Models;

namespace PMS.API.Modules.Audit.Models;

/// <summary>
/// Audit log entry tracking user create, update, and delete actions across
/// Customers, Projects, and Settings modules.
/// </summary>
public class ModuleActivityLog : BaseEntity
{
    public string Module { get; set; } = string.Empty;

    public string EntityType { get; set; } = string.Empty;

    public string? EntityId { get; set; }

    public string? EntityName { get; set; }

    public string Action { get; set; } = string.Empty;

    public Guid? PerformedByUserId { get; set; }

    public string PerformedByName { get; set; } = string.Empty;

    public string PerformedByEmail { get; set; } = string.Empty;

    public string? Details { get; set; }
}


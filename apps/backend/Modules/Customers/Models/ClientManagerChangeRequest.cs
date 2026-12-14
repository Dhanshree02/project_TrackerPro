using PMS.API.Shared.Common.Models;

namespace PMS.API.Modules.Customers.Models;

/// <summary>
/// Approval request created whenever someone attempts to change a customer's
/// Engagement Manager or Sales Manager. The change only takes effect once an HOD approves it.
/// Maps to <c>customer.tbl_manager_change_requests</c>.
/// </summary>
public class ClientManagerChangeRequest : BaseEntity
{
    public Guid ClientId { get; set; }

    public Client? Client { get; set; }

    public string ClientName { get; set; } = string.Empty;

    public string? ClientCode { get; set; }

    /// <summary>"Engagement Manager" or "Sales Manager".</summary>
    public string ManagerRole { get; set; } = string.Empty;

    public Guid? OldManagerEmployeeId { get; set; }

    public string? OldManagerName { get; set; }

    public Guid NewManagerEmployeeId { get; set; }

    public string NewManagerName { get; set; } = string.Empty;

    public Guid? RequesterEmployeeId { get; set; }

    public string RequesterName { get; set; } = string.Empty;

    public Guid? ReportingManagerId { get; set; }

    public string? ReportingManagerName { get; set; }

    public Guid? ActionedByEmployeeId { get; set; }

    public string? ActionedByName { get; set; }

    public DateTime? ActionedAtUtc { get; set; }

    /// <summary>"Pending", "Approved", "Rejected", "Hold", "Request Changes", "Cancelled".</summary>
    public string Status { get; set; } = "Pending";

    public string? RequestComment { get; set; }

    public string? ActionComment { get; set; }

    /// <summary>UTC timestamp of the last 2-day overdue EOD reminder sent to HODs.</summary>
    public DateTime? LastEodReminderSentAtUtc { get; set; }

    public string CommentsJson { get; set; } = "[]";

    public string HistoryJson { get; set; } = "[]";
}

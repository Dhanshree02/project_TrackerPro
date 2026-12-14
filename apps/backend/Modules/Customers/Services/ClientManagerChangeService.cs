using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PMS.API.Infrastructure.Authorization;
using PMS.API.Infrastructure.Persistence;
using PMS.API.Modules.ActionCentre.Models;
using PMS.API.Modules.Audit.Services;
using PMS.API.Modules.Customers.DTOs;
using PMS.API.Modules.Customers.Models;
using PMS.API.Modules.Resources.Models;
using PMS.API.Shared.Exceptions;

namespace PMS.API.Modules.Customers.Services;

public sealed class ClientManagerChangeService(
    AppDbContext db,
    ICurrentUserService currentUser,
    ILogger<ClientManagerChangeService> logger,
    IModuleActivityLogService? activityLogs = null) : IClientManagerChangeService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private static readonly string[] UnresolvedStatuses = ["Pending", "Hold", "Request Changes"];

    public async Task<ManagerChangeApprovalDto> SubmitChangeRequestAsync(
        Guid clientId,
        CreateManagerChangeRequest request,
        CancellationToken ct = default)
    {
        var managerRole = NormalizeManagerRole(request.ManagerRole);
        var requestedName = (request.RequestedManagerName ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(requestedName))
            throw new ConflictException($"New {managerRole} name is required.");

        var client = await db.Clients.FirstOrDefaultAsync(c => c.Id == clientId && c.DeletedAtUtc == null, ct)
            ?? throw new NotFoundException($"Customer '{clientId}' was not found.");

        var previousName = managerRole == "Engagement Manager"
            ? client.EngagementManager?.Trim()
            : client.SalesManager?.Trim();
        var previousId = managerRole == "Engagement Manager"
            ? client.EngagementManagerId
            : client.SalesManagerId;

        if (!string.IsNullOrWhiteSpace(previousName) &&
            string.Equals(previousName, requestedName, StringComparison.OrdinalIgnoreCase))
        {
            throw new ConflictException($"{requestedName} is already the {managerRole} for {client.Name}.");
        }

        var existingPending = await db.ClientManagerChangeRequests
            .Where(r => r.ClientId == clientId
                && r.ManagerRole == managerRole
                && r.DeletedAtUtc == null
                && UnresolvedStatuses.Contains(r.Status))
            .OrderByDescending(r => r.CreatedAtUtc)
            .FirstOrDefaultAsync(ct);

        if (existingPending is not null)
        {
            throw new ConflictException(
                $"A change request for {managerRole} (to {existingPending.NewManagerName}) is already pending HOD approval.");
        }

        var requestedEmployee = await ResolveManagerEmployeeAsync(
            request.RequestedManagerId,
            requestedName,
            managerRole,
            ct) ?? throw new NotFoundException($"Employee '{requestedName}' was not found.");
        var resolvedName = $"{requestedEmployee.FirstName} {requestedEmployee.LastName}".Trim();
        var resolvedId = requestedEmployee.Id;

        var requester = await FindCurrentEmployeeAsync(ct);
        var requesterName = requester is not null
            ? $"{requester.FirstName} {requester.LastName}".Trim()
            : (string.IsNullOrWhiteSpace(currentUser.Name) ? (currentUser.Email ?? "User") : currentUser.Name.Trim());

        var nowUtc = DateTime.UtcNow;
        var commentText = string.IsNullOrWhiteSpace(request.Comment) ? null : request.Comment.Trim();
        var comments = new List<object>();
        if (!string.IsNullOrWhiteSpace(commentText))
        {
            comments.Add(new
            {
                id = Guid.NewGuid().ToString("N"),
                authorId = requester?.Id.ToString() ?? "",
                authorName = requesterName,
                text = commentText,
                at = nowUtc.ToString("o")
            });
        }

        var detailsText = string.IsNullOrWhiteSpace(previousName)
            ? $"Requested assigning {resolvedName} as {managerRole} for customer {client.Name}."
            : $"Requested changing {managerRole} for customer {client.Name} from {previousName} to {resolvedName}.";

        var history = new[]
        {
            new
            {
                status = "Pending",
                at = nowUtc.ToString("o"),
                updatedBy = requesterName,
                comment = commentText ?? "",
                details = detailsText
            }
        };

        var entity = new ClientManagerChangeRequest
        {
            Id = Guid.NewGuid(),
            ClientId = client.Id,
            ClientName = client.Name,
            ClientCode = client.ClientCode,
            ManagerRole = managerRole,
            OldManagerEmployeeId = previousId,
            OldManagerName = string.IsNullOrWhiteSpace(previousName) ? null : previousName,
            NewManagerEmployeeId = resolvedId,
            NewManagerName = resolvedName,
            Status = "Pending",
            RequesterEmployeeId = requester?.Id,
            RequesterName = string.IsNullOrWhiteSpace(requesterName) ? "User" : requesterName,
            RequestComment = commentText is { Length: > 1000 } ? commentText[..1000] : commentText,
            CommentsJson = JsonSerializer.Serialize(comments, JsonOptions),
            HistoryJson = JsonSerializer.Serialize(history, JsonOptions),
            CreatedAtUtc = nowUtc
        };

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        db.ClientManagerChangeRequests.Add(entity);

        var requestCode = FormatRequestCode(entity.Id);
        var hods = await ResolveAllHodEmployeesAsync(ct);
        var title = $"Approval Required: Change {managerRole} for {client.Name} to {resolvedName}";

        foreach (var hod in hods)
        {
            db.ActionNotifications.Add(new ActionNotification
            {
                Id = Guid.NewGuid(),
                RecipientEmployeeId = hod.Id,
                ProjectName = client.Name,
                ProjectCode = client.ClientCode,
                Title = title,
                Type = "Manager Change Approval",
                Priority = "Medium",
                Status = "Pending",
                Unread = true,
                RaisedByEmployeeId = requester?.Id,
                RaisedByName = entity.RequesterName,
                RelatedTask = requestCode,
                CommentsJson = entity.CommentsJson,
                HistoryJson = JsonSerializer.Serialize(new[]
                {
                    new
                    {
                        status = "Pending",
                        action = detailsText,
                        at = nowUtc.ToString("o"),
                        by = entity.RequesterName,
                        details = detailsText
                    }
                }, JsonOptions),
                CreatedAtUtc = nowUtc
            });
        }

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        if (hods.Count == 0)
        {
            logger.LogWarning(
                "Created manager change request {RequestCode} for client {ClientId}, but no active HOD employees were found to notify.",
                requestCode, client.Id);
        }

        if (activityLogs is not null)
        {
            await activityLogs.LogAsync(
                AuditModuleNames.Customers,
                "Manager Change Request",
                client.Id.ToString(),
                client.Name,
                AuditActionNames.Created,
                $"Requested {managerRole} change to {resolvedName} ({requestCode}), awaiting HOD approval.",
                ct);
        }

        return MapToDto(entity);
    }

    public async Task<IReadOnlyList<ManagerChangeApprovalDto>> ListForClientAsync(
        Guid clientId,
        CancellationToken ct = default)
    {
        var items = await db.ClientManagerChangeRequests
            .AsNoTracking()
            .Where(r => r.ClientId == clientId && r.DeletedAtUtc == null)
            .OrderByDescending(r => r.CreatedAtUtc)
            .ToListAsync(ct);

        return items.Select(MapToDto).ToList();
    }

    public async Task<IReadOnlyList<ManagerChangeApprovalDto>> ListApprovalsForActionCentreAsync(
        CancellationToken ct = default)
    {
        var (_, isHodOrAdmin) = await ResolveApproverContextAsync(ct);
        if (!isHodOrAdmin)
            return [];

        var items = await db.ClientManagerChangeRequests
            .AsNoTracking()
            .Where(r => r.DeletedAtUtc == null)
            .OrderByDescending(r => r.CreatedAtUtc)
            .ToListAsync(ct);

        return items.Select(MapToDto).ToList();
    }

    public async Task<ManagerChangeApprovalDto> TakeApprovalActionAsync(
        string identifier,
        ManagerChangeActionRequest request,
        CancellationToken ct = default)
    {
        var (reviewer, isHodOrAdmin) = await ResolveApproverContextAsync(ct);
        if (!isHodOrAdmin)
        {
            throw new ForbiddenException(
                "Only a Head Of Department (HOD) or Admin can approve or reject customer manager change requests.");
        }

        var entity = await FindByIdentifierAsync(identifier, ct)
            ?? throw new NotFoundException($"Manager change request '{identifier}' was not found.");

        if (entity.Status is "Approved" or "Rejected" or "Cancelled")
        {
            throw new ConflictException($"This request has already been {entity.Status.ToLowerInvariant()}.");
        }

        var nextStatus = NormalizeActionStatus(request.Status);
        var comment = (request.Comment ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(comment))
            throw new ConflictException("Comments are mandatory for every approval action.");

        var client = await db.Clients.FirstOrDefaultAsync(c => c.Id == entity.ClientId && c.DeletedAtUtc == null, ct)
            ?? throw new NotFoundException($"Customer '{entity.ClientId}' was not found.");

        var reviewerName = reviewer is not null
            ? $"{reviewer.FirstName} {reviewer.LastName}".Trim()
            : (string.IsNullOrWhiteSpace(currentUser.Name) ? (currentUser.Email ?? "HOD") : currentUser.Name.Trim());
        var nowUtc = DateTime.UtcNow;

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        entity.Status = nextStatus;
        entity.ActionedByEmployeeId = reviewer?.Id;
        entity.ActionedByName = reviewerName;
        entity.ActionedAtUtc = nowUtc;
        entity.ActionComment = comment.Length > 1000 ? comment[..1000] : comment;
        entity.UpdatedAtUtc = nowUtc;
        entity.UpdatedBy = currentUser.UserId;

        var comments = DeserializeList(entity.CommentsJson);
        comments.Add(new Dictionary<string, object?>
        {
            ["id"] = Guid.NewGuid().ToString("N"),
            ["authorId"] = reviewer?.Id.ToString() ?? "",
            ["authorName"] = reviewerName,
            ["text"] = comment,
            ["at"] = nowUtc.ToString("o")
        });
        entity.CommentsJson = JsonSerializer.Serialize(comments, JsonOptions);

        var history = DeserializeList(entity.HistoryJson);
        history.Add(new Dictionary<string, object?>
        {
            ["status"] = nextStatus,
            ["at"] = nowUtc.ToString("o"),
            ["updatedBy"] = reviewerName,
            ["comment"] = comment,
            ["details"] = $"{entity.ManagerRole} change to {entity.NewManagerName} marked as {nextStatus} by {reviewerName}."
        });
        entity.HistoryJson = JsonSerializer.Serialize(history, JsonOptions);

        var requestCode = FormatRequestCode(entity.Id);

        // Sync existing HOD notifications for this request
        var hodNotifs = await db.ActionNotifications
            .Where(n => n.RelatedTask == requestCode
                && (n.Type == "Manager Change Approval" || n.Type == "Manager Change Reminder")
                && n.DeletedAtUtc == null)
            .ToListAsync(ct);

        foreach (var n in hodNotifs)
        {
            n.Status = nextStatus;
            n.Unread = false;
            n.UpdatedAtUtc = nowUtc;
            var nComments = DeserializeList(n.CommentsJson);
            nComments.Add(new Dictionary<string, object?>
            {
                ["id"] = Guid.NewGuid().ToString("N"),
                ["authorName"] = reviewerName,
                ["text"] = comment,
                ["at"] = nowUtc.ToString("o")
            });
            n.CommentsJson = JsonSerializer.Serialize(nComments, JsonOptions);

            var nHist = DeserializeList(n.HistoryJson);
            nHist.Add(new Dictionary<string, object?>
            {
                ["status"] = nextStatus,
                ["action"] = $"Marked {nextStatus} by {reviewerName}. Remarks: \"{comment}\"",
                ["at"] = nowUtc.ToString("o"),
                ["by"] = reviewerName,
                ["details"] = comment
            });
            n.HistoryJson = JsonSerializer.Serialize(nHist, JsonOptions);
        }

        if (nextStatus == "Approved")
        {
            var resolvedNewMgr = await ResolveManagerEmployeeAsync(
                entity.NewManagerEmployeeId,
                entity.NewManagerName,
                entity.ManagerRole,
                ct);
            var resolvedNewMgrId = resolvedNewMgr?.Id ?? entity.NewManagerEmployeeId;
            var resolvedNewMgrName = resolvedNewMgr is not null
                ? $"{resolvedNewMgr.FirstName} {resolvedNewMgr.LastName}".Trim()
                : entity.NewManagerName;

            if (entity.ManagerRole == "Engagement Manager")
            {
                client.EngagementManager = resolvedNewMgrName;
                client.EngagementManagerId = resolvedNewMgrId;
            }
            else
            {
                client.SalesManager = resolvedNewMgrName;
                client.SalesManagerId = resolvedNewMgrId;
            }
            client.UpdatedAtUtc = nowUtc;
            client.UpdatedBy = currentUser.UserId;

            var prevLabel = !string.IsNullOrWhiteSpace(entity.OldManagerName)
                ? entity.OldManagerName
                : entity.ManagerRole;
            var assignedTitle = $"{prevLabel} of the Customer ({client.Name}) changed to {resolvedNewMgrName}";

            // Notify the newly assigned Engagement Manager or Sales Manager
            db.ActionNotifications.Add(new ActionNotification
            {
                Id = Guid.NewGuid(),
                RecipientEmployeeId = resolvedNewMgrId,
                ProjectName = client.Name,
                ProjectCode = client.ClientCode,
                Title = assignedTitle,
                Type = $"{entity.ManagerRole} Changed",
                Priority = "Low",
                Status = "Approved",
                Unread = true,
                RaisedByEmployeeId = reviewer?.Id,
                RaisedByName = reviewerName,
                RelatedTask = client.ClientCode ?? client.Name,
                CommentsJson = JsonSerializer.Serialize(new[]
                {
                    new { id = Guid.NewGuid().ToString("N"), authorName = reviewerName, text = comment, at = nowUtc.ToString("o") }
                }, JsonOptions),
                HistoryJson = JsonSerializer.Serialize(new[]
                {
                    new
                    {
                        status = "Approved",
                        action = assignedTitle,
                        at = nowUtc.ToString("o"),
                        by = reviewerName,
                        details = $"Approved by {reviewerName} (originally requested by {entity.RequesterName})."
                    }
                }, JsonOptions),
                CreatedAtUtc = nowUtc
            });

            // Also inform the requester (when different from both the new manager and reviewer)
            if (entity.RequesterEmployeeId.HasValue &&
                entity.RequesterEmployeeId.Value != resolvedNewMgrId &&
                entity.RequesterEmployeeId.Value != reviewer?.Id)
            {
                db.ActionNotifications.Add(new ActionNotification
                {
                    Id = Guid.NewGuid(),
                    RecipientEmployeeId = entity.RequesterEmployeeId.Value,
                    ProjectName = client.Name,
                    ProjectCode = client.ClientCode,
                    Title = $"{entity.ManagerRole} change for {client.Name} to {resolvedNewMgrName} approved",
                    Type = "Manager Change Approved",
                    Priority = "Low",
                    Status = "Approved",
                    Unread = true,
                    RaisedByEmployeeId = reviewer?.Id,
                    RaisedByName = reviewerName,
                    RelatedTask = requestCode,
                    CommentsJson = JsonSerializer.Serialize(new[]
                    {
                        new { id = Guid.NewGuid().ToString("N"), authorName = reviewerName, text = comment, at = nowUtc.ToString("o") }
                    }, JsonOptions),
                    HistoryJson = JsonSerializer.Serialize(new[]
                    {
                        new
                        {
                            status = "Approved",
                            action = $"Approved by {reviewerName}",
                            at = nowUtc.ToString("o"),
                            by = reviewerName,
                            details = comment
                        }
                    }, JsonOptions),
                    CreatedAtUtc = nowUtc
                });
            }
        }
        else if (nextStatus == "Rejected")
        {
            if (entity.RequesterEmployeeId.HasValue &&
                entity.RequesterEmployeeId.Value != reviewer?.Id)
            {
                db.ActionNotifications.Add(new ActionNotification
                {
                    Id = Guid.NewGuid(),
                    RecipientEmployeeId = entity.RequesterEmployeeId.Value,
                    ProjectName = client.Name,
                    ProjectCode = client.ClientCode,
                    Title = $"{entity.ManagerRole} change for {client.Name} to {entity.NewManagerName} rejected",
                    Type = "Manager Change Rejected",
                    Priority = "Medium",
                    Status = "Rejected",
                    Unread = true,
                    RaisedByEmployeeId = reviewer?.Id,
                    RaisedByName = reviewerName,
                    RelatedTask = requestCode,
                    CommentsJson = JsonSerializer.Serialize(new[]
                    {
                        new { id = Guid.NewGuid().ToString("N"), authorName = reviewerName, text = comment, at = nowUtc.ToString("o") }
                    }, JsonOptions),
                    HistoryJson = JsonSerializer.Serialize(new[]
                    {
                        new
                        {
                            status = "Rejected",
                            action = $"Rejected by {reviewerName}",
                            at = nowUtc.ToString("o"),
                            by = reviewerName,
                            details = comment
                        }
                    }, JsonOptions),
                    CreatedAtUtc = nowUtc
                });
            }
        }

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        if (activityLogs is not null)
        {
            await activityLogs.LogAsync(
                AuditModuleNames.Customers,
                "Manager Change Request",
                client.Id.ToString(),
                client.Name,
                AuditActionNames.Updated,
                $"HOD ({reviewerName}) marked {entity.ManagerRole} change to {entity.NewManagerName} ({requestCode}) as {nextStatus}.",
                ct);
        }

        return MapToDto(entity);
    }

    public async Task<int> ProcessTwoDayEodRemindersAsync(
        DateTime? utcNowOverride = null,
        CancellationToken ct = default)
    {
        var nowUtc = utcNowOverride ?? DateTime.UtcNow;
        var cutoffUtc = nowUtc.AddDays(-2);
        var ist = ResolveIstTimeZone();
        var todayIst = TimeZoneInfo.ConvertTimeFromUtc(nowUtc, ist).Date;

        var overdue = await db.ClientManagerChangeRequests
            .Where(r => r.DeletedAtUtc == null
                && UnresolvedStatuses.Contains(r.Status)
                && r.CreatedAtUtc <= cutoffUtc)
            .OrderBy(r => r.CreatedAtUtc)
            .ToListAsync(ct);

        if (overdue.Count == 0)
            return 0;

        var hods = await ResolveAllHodEmployeesAsync(ct);
        if (hods.Count == 0)
        {
            logger.LogWarning("Skipping 2-day manager change EOD reminders: no active HOD employees found.");
            return 0;
        }

        var remindedCount = 0;

        foreach (var req in overdue)
        {
            if (req.LastEodReminderSentAtUtc.HasValue)
            {
                var lastSentIstDate = TimeZoneInfo.ConvertTimeFromUtc(req.LastEodReminderSentAtUtc.Value, ist).Date;
                if (lastSentIstDate >= todayIst)
                    continue;
            }

            var daysPending = Math.Max(2, (int)Math.Floor((nowUtc - req.CreatedAtUtc).TotalDays));
            var requestCode = FormatRequestCode(req.Id);
            var title = $"EOD Reminder: {req.ManagerRole} change approval pending for {req.ClientName} ({daysPending} days)";
            var details =
                $"Reminder: Approval request {requestCode} to change {req.ManagerRole} for customer '{req.ClientName}' " +
                $"to '{req.NewManagerName}' (requested by {req.RequesterName}) has been pending for {daysPending} days. " +
                "Please approve or reject it in Action Center -> Approvals.";

            foreach (var hod in hods)
            {
                db.ActionNotifications.Add(new ActionNotification
                {
                    Id = Guid.NewGuid(),
                    RecipientEmployeeId = hod.Id,
                    ProjectName = req.ClientName,
                    ProjectCode = req.ClientCode,
                    Title = title,
                    Type = "Manager Change Reminder",
                    Priority = "High",
                    Status = "Pending",
                    Unread = true,
                    RaisedByName = "System / EOD Reminder",
                    RelatedTask = requestCode,
                    HistoryJson = JsonSerializer.Serialize(new[]
                    {
                        new
                        {
                            status = "Pending",
                            action = details,
                            at = nowUtc.ToString("o"),
                            by = "System / EOD Reminder",
                            details = details
                        }
                    }, JsonOptions),
                    CreatedAtUtc = nowUtc
                });
            }

            req.LastEodReminderSentAtUtc = nowUtc;
            req.UpdatedAtUtc = nowUtc;
            var history = DeserializeList(req.HistoryJson);
            history.Add(new Dictionary<string, object?>
            {
                ["status"] = req.Status,
                ["at"] = nowUtc.ToString("o"),
                ["updatedBy"] = "System / EOD Reminder",
                ["details"] = $"Daily EOD reminder sent to {hods.Count} HOD(s) after {daysPending} days pending."
            });
            req.HistoryJson = JsonSerializer.Serialize(history, JsonOptions);

            remindedCount++;
        }

        if (remindedCount > 0)
        {
            await db.SaveChangesAsync(ct);
        }

        return remindedCount;
    }

    private async Task<ClientManagerChangeRequest?> FindByIdentifierAsync(string identifier, CancellationToken ct)
    {
        var clean = (identifier ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(clean)) return null;

        var raw = clean
            .Replace("APP-MGR-", "", StringComparison.OrdinalIgnoreCase)
            .Replace("MGR-", "", StringComparison.OrdinalIgnoreCase)
            .Trim();

        if (Guid.TryParse(raw, out var guid))
        {
            return await db.ClientManagerChangeRequests
                .FirstOrDefaultAsync(r => r.Id == guid && r.DeletedAtUtc == null, ct);
        }

        var prefix = raw.Replace("-", "").ToUpperInvariant();
        var candidates = await db.ClientManagerChangeRequests
            .Where(r => r.DeletedAtUtc == null)
            .OrderByDescending(r => r.CreatedAtUtc)
            .ToListAsync(ct);

        return candidates.FirstOrDefault(r =>
            r.Id.ToString("N").StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
    }

    private async Task<List<Employee>> ResolveAllHodEmployeesAsync(CancellationToken ct)
    {
        var hodRoleDesigIds = await db.OnFloorRoles
            .AsNoTracking()
            .Where(o => o.DeletedAtUtc == null && (
                o.Name.ToLower() == "head of department" ||
                o.Name.ToLower() == "hod" ||
                o.Name.ToLower().Contains("head of department")))
            .Select(o => o.DesignationId)
            .Distinct()
            .ToListAsync(ct);

        var hodDesigSet = hodRoleDesigIds.ToHashSet();

        var employees = await db.Employees
            .AsNoTracking()
            .Include(e => e.User)
                .ThenInclude(u => u!.Role)
            .Where(e => e.DeletedAtUtc == null &&
                        (e.Status == null || !e.Status.ToLower().StartsWith("inactive")))
            .ToListAsync(ct);

        var hods = new List<Employee>();
        foreach (var e in employees)
        {
            var empRole = (e.Role ?? string.Empty).Trim().ToLowerInvariant();
            var userRole = (e.User?.Role?.Name ?? string.Empty).Trim().ToLowerInvariant();
            if (empRole.Contains("team leader") || userRole.Contains("team leader"))
                continue;

            var byFloorRole = e.DesignationId.HasValue && hodDesigSet.Contains(e.DesignationId.Value);
            var byEmpRole = empRole == "head of department" || empRole.Contains("head of department") ||
                            empRole == "hod" || empRole.EndsWith("-hod");
            var byUserRole = userRole == "head of department" || userRole == "headofdepartment" ||
                             userRole == "hod" || userRole.Contains("head of department");

            if (byFloorRole || byEmpRole || byUserRole)
            {
                hods.Add(e);
            }
        }

        return hods;
    }

    private async Task<(Employee? Employee, bool IsHodOrAdmin)> ResolveApproverContextAsync(CancellationToken ct)
    {
        var currentEmp = await FindCurrentEmployeeAsync(ct);
        var role = (currentUser.Role ?? currentEmp?.Role ?? string.Empty).Trim();

        var isSuperAdmin = role.Equals("Admin", StringComparison.OrdinalIgnoreCase) ||
                           role.Equals("SuperAdmin", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(currentUser.Name, "Dhanshree", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(currentUser.Email, "admin@talakunchi.com", StringComparison.OrdinalIgnoreCase);

        if (isSuperAdmin)
            return (currentEmp, true);

        if (currentEmp is null)
            return (null, false);

        var hods = await ResolveAllHodEmployeesAsync(ct);
        var isHod = hods.Any(h => h.Id == currentEmp.Id);
        return (currentEmp, isHod);
    }

    private async Task<Employee?> FindCurrentEmployeeAsync(CancellationToken ct)
    {
        if (currentUser.UserId.HasValue)
        {
            var byUser = await db.Employees
                .AsNoTracking()
                .FirstOrDefaultAsync(e => e.UserId == currentUser.UserId.Value && e.DeletedAtUtc == null, ct);
            if (byUser is not null) return byUser;
        }

        if (!string.IsNullOrWhiteSpace(currentUser.Email))
        {
            var email = currentUser.Email.Trim().ToLowerInvariant();
            var byEmail = await db.Employees
                .AsNoTracking()
                .FirstOrDefaultAsync(e => e.WorkEmail.ToLower() == email && e.DeletedAtUtc == null, ct);
            if (byEmail is not null) return byEmail;
        }

        if (!string.IsNullOrWhiteSpace(currentUser.Name))
        {
            var name = currentUser.Name.Trim().ToLowerInvariant();
            return await db.Employees
                .AsNoTracking()
                .FirstOrDefaultAsync(e =>
                    (e.FirstName + " " + e.LastName).Trim().ToLower() == name &&
                    e.DeletedAtUtc == null, ct);
        }

        return null;
    }

    private async Task<Employee?> ResolveManagerEmployeeAsync(
        Guid? managerId,
        string managerName,
        string managerRole,
        CancellationToken ct)
    {
        if (managerId.HasValue && managerId.Value != Guid.Empty)
        {
            var byId = await db.Employees
                .AsNoTracking()
                .FirstOrDefaultAsync(e => e.Id == managerId.Value && e.DeletedAtUtc == null, ct);
            if (byId is not null) return byId;
        }

        var trimmed = managerName.Trim();
        if (string.IsNullOrWhiteSpace(trimmed)) return null;
        var needle = trimmed.ToLowerInvariant();

        var matches = await db.Employees
            .AsNoTracking()
            .Include(e => e.Designation)
            .Where(e => e.DeletedAtUtc == null &&
                        (e.FirstName + " " + e.LastName).Trim().ToLower() == needle)
            .ToListAsync(ct);

        if (matches.Count <= 1) return matches.FirstOrDefault();

        return managerRole == "Engagement Manager"
            ? matches.OrderByDescending(e =>
                e.Designation != null && (
                    e.Designation.Name.Contains("Delivery Account Manager") ||
                    e.Designation.Name == "Engagement Manager")).FirstOrDefault()
            : matches.OrderByDescending(e =>
                e.Designation != null && (
                    e.Designation.Name.Contains("Sales") ||
                    e.Designation.Name.Contains("Business Development") ||
                    e.Designation.Name.Contains("Customer Success"))).FirstOrDefault();
    }

    private static string NormalizeManagerRole(string rawRole)
    {
        var r = (rawRole ?? string.Empty).Trim();
        if (r.Equals("Engagement Manager", StringComparison.OrdinalIgnoreCase) ||
            r.Equals("EM", StringComparison.OrdinalIgnoreCase))
            return "Engagement Manager";

        if (r.Equals("Sales Manager", StringComparison.OrdinalIgnoreCase) ||
            r.Equals("SM", StringComparison.OrdinalIgnoreCase))
            return "Sales Manager";

        throw new ConflictException("ManagerRole must be 'Engagement Manager' or 'Sales Manager'.");
    }

    private static string NormalizeActionStatus(string rawStatus)
    {
        var s = (rawStatus ?? string.Empty).Trim().ToLowerInvariant();
        return s switch
        {
            "approve" or "approved" => "Approved",
            "reject" or "rejected" => "Rejected",
            "hold" => "Hold",
            "request changes" or "request_changes" or "changes" => "Request Changes",
            _ => throw new ConflictException($"Unsupported approval status '{rawStatus}'.")
        };
    }

    private static string FormatRequestCode(Guid id) =>
        $"MGR-{id.ToString("N")[..8].ToUpperInvariant()}";

    private static List<Dictionary<string, object?>> DeserializeList(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try
        {
            return JsonSerializer.Deserialize<List<Dictionary<string, object?>>>(json, JsonOptions) ?? [];
        }
        catch
        {
            return [];
        }
    }

    private static TimeZoneInfo ResolveIstTimeZone()
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById("India Standard Time");
        }
        catch (TimeZoneNotFoundException)
        {
            return TimeZoneInfo.FindSystemTimeZoneById("Asia/Kolkata");
        }
    }

    private static ManagerChangeApprovalDto MapToDto(ClientManagerChangeRequest r) => new(
        Id: r.Id,
        RequestCode: FormatRequestCode(r.Id),
        ClientId: r.ClientId,
        ClientName: r.ClientName,
        ClientCode: r.ClientCode,
        ManagerRole: r.ManagerRole,
        PreviousManagerName: r.OldManagerName,
        PreviousManagerId: r.OldManagerEmployeeId,
        RequestedManagerName: r.NewManagerName,
        RequestedManagerId: r.NewManagerEmployeeId,
        Status: r.Status,
        RequestedByEmployeeId: r.RequesterEmployeeId,
        RequestedByName: r.RequesterName,
        ReviewedByEmployeeId: r.ActionedByEmployeeId,
        ReviewedByName: r.ActionedByName,
        ReviewedAtUtc: r.ActionedAtUtc,
        ReviewComment: r.ActionComment,
        LastEodReminderSentAtUtc: r.LastEodReminderSentAtUtc,
        CommentsJson: r.CommentsJson,
        HistoryJson: r.HistoryJson,
        CreatedAtUtc: r.CreatedAtUtc);
}


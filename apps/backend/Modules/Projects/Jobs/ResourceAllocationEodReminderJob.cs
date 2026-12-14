using Hangfire;
using Microsoft.Extensions.Logging;
using PMS.API.Modules.Projects.Services;

namespace PMS.API.Modules.Projects.Jobs;

/// <summary>
/// Hangfire recurring job that runs daily at EOD (18:00 IST / 12:30 UTC) to send
/// reminder notifications to Reporting Managers for resource allocation requests
/// whose status has not changed from Pending by EOD.
/// </summary>
public sealed class ResourceAllocationEodReminderJob(
    IProjectTeamMemberService teamMemberService,
    ILogger<ResourceAllocationEodReminderJob> logger)
{
    [JobDisplayName("Projects | EOD Reminder | Reporting Manager Resource Allocation")]
    public async Task ExecuteAsync(CancellationToken ct = default)
    {
        logger.LogInformation("Starting Resource Allocation Reporting Manager EOD Reminder Job.");
        try
        {
            var count = await teamMemberService.ProcessPendingAllocationEodRemindersAsync(null, ct);
            logger.LogInformation(
                "Resource Allocation Reporting Manager EOD Reminder Job finished. Dispatched reminders for {Count} request(s).",
                count);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Error occurred during Resource Allocation Reporting Manager EOD Reminder Job.");
            throw;
        }
    }
}


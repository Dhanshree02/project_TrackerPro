using Hangfire;
using Microsoft.Extensions.Logging;
using PMS.API.Modules.Customers.Services;

namespace PMS.API.Modules.Customers.Jobs;

/// <summary>
/// Hangfire recurring job that runs daily at EOD (18:00 IST / 12:30 UTC) to send
/// reminder notifications to all HODs for customer EM/SM change approval requests
/// still pending after 2 days, repeating daily until approved or rejected.
/// </summary>
public sealed class ClientManagerChangeReminderJob(
    IClientManagerChangeService managerChangeService,
    ILogger<ClientManagerChangeReminderJob> logger)
{
    [JobDisplayName("Customers | 2-Day Daily EOD Reminder | HOD Manager Change Approval")]
    public async Task ExecuteAsync(CancellationToken ct = default)
    {
        logger.LogInformation("Starting Customer Manager Change 2-Day EOD Reminder Job.");
        try
        {
            var count = await managerChangeService.ProcessTwoDayEodRemindersAsync(null, ct);
            logger.LogInformation(
                "Customer Manager Change 2-Day EOD Reminder Job finished. Dispatched reminders for {Count} request(s).",
                count);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Error occurred during Customer Manager Change 2-Day EOD Reminder Job.");
            throw;
        }
    }
}


using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using PMS.API.Modules.Projects.Models;

namespace PMS.API.Infrastructure.Persistence.Seeding;

/// <summary>
/// Ensures <c>project.tbl_resource_allocation_requests.LastEodReminderSentAtUtc</c> exists at startup
/// in all environments (including UAT where <c>Database:AutoMigrate</c> is false).
/// </summary>
public sealed class ResourceAllocationInitializerHostedService(
    IServiceProvider services) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var tableName = db.TableName<ProjectResourceAllocationRequest>();

        await db.Database.ExecuteSqlRawAsync(
            $"""
            ALTER TABLE {tableName}
                ADD COLUMN IF NOT EXISTS "LastEodReminderSentAtUtc" timestamp with time zone;
            """,
            cancellationToken);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}


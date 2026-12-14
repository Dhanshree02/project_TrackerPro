using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using PMS.API.Modules.Audit.Models;

namespace PMS.API.Infrastructure.Persistence.Seeding;

/// <summary>
/// Ensures <c>auth.log_module_activity</c> exists at startup in all environments
/// (including UAT where <c>Database:AutoMigrate</c> is false).
/// </summary>
public sealed class ModuleActivityLogInitializerHostedService(
    IServiceProvider services) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var tableName = db.TableName<ModuleActivityLog>();

        await db.Database.ExecuteSqlRawAsync(
            $"""
            CREATE TABLE IF NOT EXISTS {tableName} (
                "Id" uuid NOT NULL PRIMARY KEY,
                "Module" character varying(50) NOT NULL,
                "EntityType" character varying(80) NOT NULL,
                "EntityId" character varying(120),
                "EntityName" character varying(255),
                "Action" character varying(50) NOT NULL,
                "PerformedByUserId" uuid,
                "PerformedByName" character varying(255) NOT NULL,
                "PerformedByEmail" character varying(255) NOT NULL,
                "Details" text,
                "CreatedAtUtc" timestamp with time zone NOT NULL DEFAULT now(),
                "UpdatedAtUtc" timestamp with time zone,
                "CreatedBy" uuid,
                "UpdatedBy" uuid,
                "DeletedAtUtc" timestamp with time zone
            );

            CREATE INDEX IF NOT EXISTS "IX_log_module_activity_Module_CreatedAtUtc"
                ON {tableName} ("Module", "CreatedAtUtc" DESC);

            CREATE INDEX IF NOT EXISTS "IX_log_module_activity_Module_EntityId_CreatedAtUtc"
                ON {tableName} ("Module", "EntityId", "CreatedAtUtc" DESC);
            """,
            cancellationToken);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}


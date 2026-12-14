using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using PMS.API.Modules.Customers.Models;

namespace PMS.API.Infrastructure.Persistence.Seeding;

/// <summary>
/// Ensures <c>customer.tbl_manager_change_requests</c> and its columns exist at startup
/// in all environments (including UAT where <c>Database:AutoMigrate</c> is false).
/// </summary>
public sealed class ClientManagerChangeInitializerHostedService(
    IServiceProvider services) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var tableName = db.TableName<ClientManagerChangeRequest>();
        var clientTable = db.TableName<Client>();

        await db.Database.ExecuteSqlRawAsync(
            $"""
            CREATE TABLE IF NOT EXISTS {tableName} (
                "Id" uuid NOT NULL PRIMARY KEY,
                "ClientId" uuid NOT NULL REFERENCES {clientTable}("Id") ON DELETE CASCADE,
                "ClientName" character varying(255) NOT NULL,
                "ClientCode" character varying(20),
                "ManagerRole" character varying(50) NOT NULL,
                "OldManagerEmployeeId" uuid,
                "OldManagerName" character varying(150),
                "NewManagerEmployeeId" uuid NOT NULL,
                "NewManagerName" character varying(150) NOT NULL,
                "RequesterEmployeeId" uuid,
                "RequesterName" character varying(150) NOT NULL,
                "ReportingManagerId" uuid,
                "ReportingManagerName" character varying(150),
                "ActionedByEmployeeId" uuid,
                "ActionedByName" character varying(150),
                "ActionedAtUtc" timestamp with time zone,
                "Status" character varying(30) NOT NULL DEFAULT 'Pending',
                "RequestComment" character varying(1000),
                "ActionComment" character varying(1000),
                "LastEodReminderSentAtUtc" timestamp with time zone,
                "HistoryJson" text NOT NULL DEFAULT '[]',
                "CommentsJson" text NOT NULL DEFAULT '[]',
                "CreatedAtUtc" timestamp with time zone NOT NULL DEFAULT now(),
                "UpdatedAtUtc" timestamp with time zone,
                "CreatedBy" uuid,
                "UpdatedBy" uuid,
                "DeletedAtUtc" timestamp with time zone
            );

            ALTER TABLE {tableName}
                ADD COLUMN IF NOT EXISTS "LastEodReminderSentAtUtc" timestamp with time zone;

            CREATE INDEX IF NOT EXISTS "IX_tbl_manager_change_requests_ClientId"
                ON {tableName} ("ClientId");

            CREATE INDEX IF NOT EXISTS "IX_tbl_manager_change_requests_Status_CreatedAtUtc"
                ON {tableName} ("Status", "CreatedAtUtc");
            """,
            cancellationToken);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

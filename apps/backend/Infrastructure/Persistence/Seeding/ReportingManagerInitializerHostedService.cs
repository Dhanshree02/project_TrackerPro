using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using PMS.API.Modules.Resources.Services;

namespace PMS.API.Infrastructure.Persistence.Seeding;

/// <summary>
/// Ensures <c>master.mst_reporting_managers</c> is populated at startup with every employee
/// assigned as a Reporting Manager so filter dropdowns always have authoritative options.
/// </summary>
public sealed class ReportingManagerInitializerHostedService(
    IServiceProvider services) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await ReportingManagerCatalogSync.SyncFromAssignedEmployeesAsync(db, cancellationToken);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}


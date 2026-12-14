using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PMS.API.Infrastructure.Authentication;
using PMS.API.Infrastructure.Authorization;
using PMS.API.Infrastructure.Hangfire;
using PMS.API.Infrastructure.Persistence;
using PMS.API.Infrastructure.Persistence.Seeding;
using PMS.API.Infrastructure.Storage;
using PMS.API.Modules.ActionCentre.Services;
using PMS.API.Modules.Audit.Services;
using PMS.API.Modules.Auth.Services;
using PMS.API.Modules.Catalogs.Services;
using PMS.API.Modules.Customers.Jobs;
using PMS.API.Modules.Customers.Services;
using PMS.API.Modules.Dashboard.Services;
using PMS.API.Modules.ActionCentre.Jobs;
using PMS.API.Modules.ActionCentre.Services;
using PMS.API.Modules.MyTeam.Jobs;
using PMS.API.Modules.MyTeam.Services;
using PMS.API.Modules.Timesheets.Jobs;
using PMS.API.Modules.Timesheets.Services;
using PMS.API.Modules.Projects.Jobs;
using PMS.API.Modules.Projects.Services;
using PMS.API.Modules.Repository.Services;
using PMS.API.Modules.Resources.Jobs;
using PMS.API.Modules.Resources.Services;
using PMS.API.Modules.Sla.Jobs;
using PMS.API.Modules.Sla.Services;
using PMS.API.Modules.Users.Services;

namespace PMS.API.Configuration;

/// <summary>
/// Central dependency-injection registrations for the whole application.
/// Called once from <c>Program.cs</c> via <c>builder.Services.AddApplicationServices()</c>.
/// </summary>
public static class DependencyInjectionExtensions
{
    public static IServiceCollection AddApplicationServices(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        // ---- Persistence (EF Core + Npgsql) ----
        services.AddDbContext<AppDbContext>(options =>
            options.UseNpgsql(configuration.GetConnectionString("DefaultConnection")));

        // ---- Storage (Local Modular File Storage) ----
        services.AddSingleton<IFileStorageService, FileStorageService>();

        // ---- Security / Authentication (M365 Transition) ----
        services.Configure<JwtOptions>(configuration.GetSection(JwtOptions.SectionName));
        services.Configure<AzureAdOptions>(configuration.GetSection(AzureAdOptions.SectionName));
        services.AddHttpClient("microsoft");
        services.AddScoped<MicrosoftSignInService>();
        services.AddSingleton<JwtTokenService>();
        services.AddScoped<IPasswordHasher, BCryptPasswordHasher>();

        // ---- Authorization ----
        services.AddMemoryCache();
        services.AddHttpContextAccessor();
        services.AddScoped<ICurrentUserService, CurrentUserService>();
        services.AddScoped<IPortfolioAccessService, PortfolioAccessService>();
        services.AddScoped<IRbacAuthorizationService, RbacAuthorizationService>();

        // ---- Features (modules) ----
        services.AddScoped<IModuleActivityLogService, ModuleActivityLogService>();
        services.AddHostedService<ModuleActivityLogInitializerHostedService>();
        services.AddScoped<IClientManagerChangeService, ClientManagerChangeService>();
        services.AddTransient<ClientManagerChangeReminderJob>();
        services.AddHostedService<ClientManagerChangeInitializerHostedService>();
        services.AddScoped<IClientService, ClientService>();
        services.AddScoped<IClientBulkImportService, ClientBulkImportService>();
        services.AddScoped<ICatalogService, CatalogService>();
        services.AddScoped<ILeaveCalendarService, LeaveCalendarService>();
        services.AddScoped<IProjectMastersService, ProjectMastersService>();
        services.AddScoped<IResourceMastersService, ResourceMastersService>();
        services.AddScoped<IEmployeeService, EmployeeService>();
        services.AddHostedService<ReportingManagerInitializerHostedService>();
        services.AddScoped<IOffboardingNotificationService, OffboardingNotificationService>();
        services.AddTransient<EmployeeOffboardingReminderJob>();
        services.AddScoped<IUserService, UserService>();
        services.AddScoped<IRepositoryService, RepositoryService>();
        services.AddScoped<IMyTeamService, MyTeamService>();
        services.AddScoped<ITeamAvailabilityNotificationService, TeamAvailabilityNotificationService>();
        services.AddTransient<TeamAvailabilityTwoHourReminderJob>();
        services.AddTransient<TeamAvailabilityLeadershipAlertJob>();
        services.AddTransient<TeamAvailabilitySpmAlertJob>();
        services.AddTransient<TeamAvailabilityHodEscalationJob>();
        services.AddScoped<ITimesheetNotificationService, TimesheetNotificationService>();
        services.AddTransient<TimesheetReminderJob>();
        services.AddTransient<BucketTaskAutoPauseJob>();
        services.AddScoped<ITimesheetService, TimesheetService>();
        services.AddScoped<IProjectAppService, ProjectAppService>();
        services.AddScoped<IProjectBulkImportService, ProjectBulkImportService>();
        services.AddScoped<IProjectDraftService, ProjectDraftService>();
        services.AddScoped<IProjectTeamMemberService, ProjectTeamMemberService>();
        services.AddTransient<ResourceAllocationEodReminderJob>();
        services.AddHostedService<ResourceAllocationInitializerHostedService>();
        services.AddScoped<IProjectInterviewService, ProjectInterviewService>();
        services.AddScoped<IProjectExtensionRequestService, ProjectExtensionRequestService>();
        services.AddScoped<IProjectServiceEscalationService, ProjectServiceEscalationService>();
        services.AddScoped<IProjectAppreciationService, ProjectAppreciationService>();
        services.AddScoped<IProjectFeedbackService, ProjectFeedbackService>();
        services.AddScoped<IProjectAdditionalRequirementService, ProjectAdditionalRequirementService>();
        services.AddScoped<IProjectIssueService, ProjectIssueService>();
        services.AddScoped<IProjectTaskService, ProjectTaskService>();
        services.AddHostedService<OrgRoleMatrixHostedService>();
        services.AddScoped<IDashboardService, DashboardService>();
        services.AddScoped<IBucketTaskService, BucketTaskService>();
        services.AddScoped<IActionNotificationService, ActionNotificationService>();

        // ---- Background Jobs & Automation (Hangfire Infrastructure) ----
        services.AddHangfireInfrastructure(configuration);

        // ---- Centralized SLA / TAT Management Services ----
        services.AddScoped<ISlaDeadlineCalculator, SlaDeadlineCalculator>();
        services.AddScoped<ISlaRecipientResolver, SlaRecipientResolver>();
        services.AddScoped<ISlaPolicyService, SlaPolicyService>();
        services.AddScoped<ISlaTrackingService, SlaTrackingService>();
        services.AddTransient<SlaBackgroundJobWorker>();

        // ---- FluentValidation validators (scanned from this assembly) ----
        services.AddValidatorsFromAssembly(typeof(DependencyInjectionExtensions).Assembly);

        // ---- Database bootstrap (Development only): apply migrations + seed demo data ----
        if (configuration.GetValue<bool>("Database:AutoMigrate"))
        {
            services.AddHostedService<DbInitializerHostedService>();
        }

        return services;
    }
}

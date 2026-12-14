using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using PMS.API.Infrastructure.Authorization;
using PMS.API.Infrastructure.Persistence;
using PMS.API.Modules.ActionCentre.Services;
using PMS.API.Modules.Audit.Services;
using PMS.API.Modules.Catalogs.Models;
using PMS.API.Modules.Customers.Models;
using PMS.API.Modules.Projects.DTOs;
using PMS.API.Modules.Projects.Models;
using PMS.API.Modules.Resources.Models;
using PMS.API.Shared.BulkImport;
using PMS.API.Shared.Exceptions;

namespace PMS.API.Modules.Projects.Services;

public sealed record ValidatedWbsServiceRowDto(
    Guid? ServiceCatalogId,
    string TaskId,
    string Department,
    string SubDepartment,
    string ServiceName,
    string? ServiceAbbreviation,
    int Qty,
    string? Description,
    string ResourceLevel,
    string Frequency,
    string ServiceModel,
    string DeliveryModel,
    string? DeliverySite,
    string FinalDeliveryFormat,
    string Tools,
    DateOnly StartDate,
    DateOnly EndDate,
    int DurationDays,
    int DurationHours,
    int TotalDays,
    int TotalHours,
    decimal UnitPrice,
    decimal Total);

public sealed record WbsBulkValidationResult(
    BulkUploadResult Summary,
    IReadOnlyList<ValidatedWbsServiceRowDto> Services);

public interface IProjectBulkImportService
{
    Task<byte[]> BuildProjectsSampleAsync(CancellationToken ct = default);
    Task<BulkUploadResult> ImportProjectsAsync(Stream stream, CancellationToken ct = default);

    Task<byte[]> BuildWbsSampleAsync(string? contractType, string? projectType, CancellationToken ct = default);
    Task<WbsBulkValidationResult> ValidateWbsRowsAsync(Stream stream, string? contractType, string? projectType, CancellationToken ct = default);
    Task<BulkUploadResult> ImportProjectWbsAsync(Guid projectId, Stream stream, CancellationToken ct = default);

    Task<byte[]> BuildTasksSampleAsync(Guid projectId, CancellationToken ct = default);
    Task<BulkUploadResult> ImportTasksAsync(Guid projectId, Stream stream, CancellationToken ct = default);
}

public sealed class ProjectBulkImportService(
    AppDbContext db,
    IProjectAppService projectAppService,
    ICurrentUserService currentUser,
    IActionNotificationService notificationService,
    IModuleActivityLogService? activityLogs = null) : IProjectBulkImportService
{
    // ───────────────────────────────────────────────────────────────────────────
    // 1. MAIN PAGE: PROJECTS BULK UPLOAD
    // ───────────────────────────────────────────────────────────────────────────

    private static readonly string[] ProjectHeaders =
    [
        "Customer Name",
        "Sub-Venture Name",
        "Contract Type",
        "Project Type",
        "Engagement Manager",
        "Sales Person",
        "Project Onboarding Date",
        "Currency",
        "Project Name",
        "Description",
        "Status",
        "Health",
        "Billing Model",
        "Payment Terms",
        "Project Manager",
        "Team Lead",
        "Start Date",
        "End Date",
        "PO Status",
        "PO Number",
        "PO Date",
        "Budget",
        "Tax Percent",
        "Section A Comments",
        "Section B Comments",
    ];

    private static readonly HashSet<string> ProjectMandatoryHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Customer Name",
        "Sub-Venture Name",
        "Contract Type",
        "Project Type",
        "Engagement Manager",
        "Sales Person",
        "Project Onboarding Date",
        "Currency",
    };

    public async Task<byte[]> BuildProjectsSampleAsync(CancellationToken ct = default)
    {
        var clients = await db.Clients.AsNoTracking()
            .Include(c => c.SubVentures)
            .OrderBy(c => c.Name)
            .ToListAsync(ct);

        var customerNames = clients.Select(c => c.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var subVentureNames = clients
            .SelectMany(c => c.SubVentures.Where(s => s.DeletedAtUtc == null).Select(s => s.Name))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(n => n)
            .ToList();

        var contractTypes = await db.ServiceGroups.AsNoTracking()
            .Where(g => g.IsActive)
            .OrderBy(g => g.SortOrder).ThenBy(g => g.Name)
            .Select(g => g.Name)
            .ToListAsync(ct);
        if (contractTypes.Count == 0)
            contractTypes = ["Scope", "Resource"];

        var projectTypes = await db.ScreenOptions.AsNoTracking()
            .Where(o => o.IsActive && o.Category == ScreenOptionCategory.WbsProjectType)
            .Select(o => o.Name)
            .Distinct()
            .ToListAsync(ct);
        if (projectTypes.Count == 0)
            projectTypes = ["Short term (Ad-hoc)", "Long Term"];

        var billingModels = await db.ScreenOptions.AsNoTracking()
            .Where(o => o.IsActive && o.Category == ScreenOptionCategory.BillingModel)
            .Select(o => o.Name)
            .Distinct()
            .ToListAsync(ct);
        if (billingModels.Count == 0)
            billingModels = ["100% Advance", "50% Advance + 50% on Delivery", "Monthly Arrears"];

        var employees = await db.Employees.AsNoTracking()
            .Where(e => e.DeletedAtUtc == null)
            .OrderBy(e => e.FirstName).ThenBy(e => e.LastName)
            .Select(e => (e.FirstName + " " + e.LastName).Trim())
            .Distinct()
            .ToListAsync(ct);

        var firstClient = clients.FirstOrDefault();
        var firstSv = firstClient?.SubVentures.FirstOrDefault(s => s.DeletedAtUtc == null);
        var todayStr = DateOnly.FromDateTime(DateTime.UtcNow).ToString("dd-MM-yyyy");

        var example = new[]
        {
            firstClient?.Name ?? "Acme Corp",
            firstSv?.Name ?? "Acme Division",
            contractTypes.FirstOrDefault() ?? "Scope",
            projectTypes.FirstOrDefault() ?? "Short term (Ad-hoc)",
            firstClient?.EngagementManager ?? employees.FirstOrDefault() ?? "John Doe",
            firstClient?.SalesManager ?? employees.FirstOrDefault() ?? "Jane Smith",
            todayStr,
            "INR",
            "",
            "Q4 security assessment engagement",
            "ongoing",
            "green",
            billingModels.FirstOrDefault() ?? "100% Advance",
            "100% Before Project Start",
            "",
            "",
            todayStr,
            "",
            "Pending",
            "",
            "",
            "150000",
            "18",
            "",
            "",
        };

        var dropdowns = new List<(string ColumnHeader, string LookupHeader, IReadOnlyList<string> Values)>
        {
            ("Customer Name", "Customers", customerNames),
            ("Sub-Venture Name", "SubVentures", subVentureNames),
            ("Contract Type", "ContractTypes", contractTypes),
            ("Project Type", "ProjectTypes", projectTypes),
            ("Engagement Manager", "EngagementManagers", employees),
            ("Sales Person", "SalesPersons", employees),
            ("Currency", "Currencies", ["INR", "USD", "EUR", "GBP", "AED", "SGD"]),
            ("Status", "Statuses", ["ongoing", "new", "on_hold", "completed"]),
            ("Health", "HealthOptions", ["green", "amber", "red"]),
            ("Billing Model", "BillingModels", billingModels),
        };

        var instructions = new List<(string Field, string Required, string Rule)>
        {
            ("Customer Name *", "Mandatory", "Must match an existing Customer Name."),
            ("Sub-Venture Name *", "Mandatory", "Must match an active Sub-Venture under that Customer."),
            ("Contract Type *", "Mandatory", "Scope or Resource (matches Settings -> Project Masters contract types)."),
            ("Project Type *", "Mandatory", "Short term (Ad-hoc) or Long Term."),
            ("Engagement Manager *", "Mandatory", "Full name (or Employee Code) of an active employee."),
            ("Sales Person *", "Mandatory", "Full name (or Employee Code) of an active employee."),
            ("Project Onboarding Date *", "Mandatory", "Format DD-MM-YYYY or YYYY-MM-DD."),
            ("Currency *", "Mandatory", "3-letter currency code such as INR, USD, EUR, GBP."),
            ("Project Name", "Optional", "Leave blank to auto-generate standard project name, or provide a unique custom name."),
            ("Status / Health", "Optional", "Status defaults to ongoing; Health defaults to green."),
            ("Start Date / End Date", "Optional", "Format DD-MM-YYYY or YYYY-MM-DD; End Date must be >= Start Date."),
            ("Budget / Tax Percent", "Optional", "Non-negative numbers. Tax Percent defaults to 18."),
        };

        return BulkExcelHelper.BuildTemplateWorkbook(
            "Projects",
            ProjectHeaders,
            ProjectMandatoryHeaders,
            example,
            dropdowns,
            instructions);
    }

    public async Task<BulkUploadResult> ImportProjectsAsync(Stream stream, CancellationToken ct = default)
    {
        using var workbook = new XLWorkbook(stream);
        var sheet = workbook.Worksheets.FirstOrDefault()
            ?? throw new BadRequestException("The Excel workbook does not contain any worksheet.");

        var headerMap = BulkExcelHelper.ReadHeaders(sheet);
        BulkExcelHelper.AddAliases(headerMap,
            ("Client Name", "Customer Name"),
            ("Customer", "Customer Name"),
            ("Sub Venture Name", "Sub-Venture Name"),
            ("End Customer Name", "Sub-Venture Name"),
            ("EM", "Engagement Manager"),
            ("Sales Manager", "Sales Person"),
            ("Onboarding Date", "Project Onboarding Date"),
            ("Project Issued Date", "Project Onboarding Date"));

        var missingColumns = ProjectMandatoryHeaders
            .Where(h => !headerMap.ContainsKey(BulkExcelHelper.NormalizeHeader(h)))
            .ToList();
        if (missingColumns.Count > 0)
            throw new BadRequestException($"Template mismatch: missing required column(s): {string.Join(", ", missingColumns)}.");

        var lastRow = sheet.LastRowUsed()?.RowNumber() ?? 1;
        var rawRows = new List<(int RowNumber, Dictionary<string, string> Cells)>();
        for (var r = 2; r <= lastRow; r++)
        {
            var cells = BulkExcelHelper.ReadRowByHeaders(sheet.Row(r), headerMap);
            if (BulkExcelHelper.IsRowEmpty(cells)) continue;
            rawRows.Add((r, cells));
        }

        if (rawRows.Count == 0)
            throw new BadRequestException("No project rows were found in the uploaded Excel file.");
        if (rawRows.Count > BulkExcelHelper.MaxRows)
            throw new BadRequestException($"Maximum {BulkExcelHelper.MaxRows} rows per upload (uploaded file has {rawRows.Count}).");

        var clients = await db.Clients.AsNoTracking()
            .Include(c => c.SubVentures)
            .ToListAsync(ct);

        var serviceGroups = await db.ServiceGroups.AsNoTracking()
            .Where(g => g.IsActive)
            .Select(g => g.Name)
            .ToListAsync(ct);

        var projectTypeOptions = await db.ScreenOptions.AsNoTracking()
            .Where(o => o.IsActive && o.Category == ScreenOptionCategory.WbsProjectType)
            .Select(o => o.Name)
            .Distinct()
            .ToListAsync(ct);
        if (projectTypeOptions.Count == 0)
            projectTypeOptions = ["Short term (Ad-hoc)", "Long Term"];

        var employees = await db.Employees.AsNoTracking()
            .Where(e => e.DeletedAtUtc == null)
            .ToListAsync(ct);

        var existingProjectNames = await db.Projects.AsNoTracking()
            .Select(p => p.Name.ToLower())
            .ToListAsync(ct);
        var usedProjectNames = new HashSet<string>(existingProjectNames, StringComparer.OrdinalIgnoreCase);

        var validated = new List<ValidatedProjectRow>();
        var errors = new List<BulkRowError>();

        foreach (var (rowNum, cells) in rawRows)
        {
            var customerRaw = BulkExcelHelper.Get(cells, "Customer Name");
            var svRaw = BulkExcelHelper.Get(cells, "Sub-Venture Name");
            var explicitName = BulkExcelHelper.Get(cells, "Project Name");
            var recordLabel = !string.IsNullOrWhiteSpace(explicitName)
                ? explicitName
                : !string.IsNullOrWhiteSpace(customerRaw) ? $"{customerRaw} ({svRaw})" : $"Row {rowNum}";

            void Err(string field, string msg) => errors.Add(new BulkRowError(rowNum, recordLabel, field, msg));

            var client = clients.FirstOrDefault(c => string.Equals(c.Name.Trim(), customerRaw, StringComparison.OrdinalIgnoreCase));
            if (string.IsNullOrWhiteSpace(customerRaw))
                Err("Customer Name", "Customer Name is required.");
            else if (client is null)
                Err("Customer Name", $"Customer '{customerRaw}' was not found.");

            SubVenture? sv = null;
            if (string.IsNullOrWhiteSpace(svRaw))
                Err("Sub-Venture Name", "Sub-Venture Name is required.");
            else if (client is not null)
            {
                sv = client.SubVentures.FirstOrDefault(s => s.DeletedAtUtc == null && string.Equals(s.Name.Trim(), svRaw, StringComparison.OrdinalIgnoreCase));
                if (sv is null)
                    Err("Sub-Venture Name", $"Sub-Venture '{svRaw}' was not found under customer '{client.Name}'.");
            }

            var contractRaw = BulkExcelHelper.Get(cells, "Contract Type");
            var matchedContract = serviceGroups.FirstOrDefault(g => string.Equals(g, contractRaw, StringComparison.OrdinalIgnoreCase))
                ?? (contractRaw.Equals("Scope", StringComparison.OrdinalIgnoreCase) || contractRaw.Equals("Resource", StringComparison.OrdinalIgnoreCase) ? contractRaw : null);
            if (string.IsNullOrWhiteSpace(contractRaw))
                Err("Contract Type", "Contract Type is required.");
            else if (matchedContract is null)
                Err("Contract Type", $"Invalid Contract Type '{contractRaw}'.");

            var projectTypeRaw = BulkExcelHelper.Get(cells, "Project Type");
            var matchedProjType = projectTypeOptions.FirstOrDefault(pt => string.Equals(pt, projectTypeRaw, StringComparison.OrdinalIgnoreCase));
            if (string.IsNullOrWhiteSpace(projectTypeRaw))
                Err("Project Type", "Project Type is required.");
            else if (matchedProjType is null)
                Err("Project Type", $"Invalid Project Type '{projectTypeRaw}'. Allowed: {string.Join(", ", projectTypeOptions)}.");

            var emRaw = BulkExcelHelper.Get(cells, "Engagement Manager");
            var em = FindEmployee(employees, emRaw);
            if (string.IsNullOrWhiteSpace(emRaw)) Err("Engagement Manager", "Engagement Manager is required.");
            else if (em is null) Err("Engagement Manager", $"Engagement Manager '{emRaw}' not found.");

            var salesRaw = BulkExcelHelper.Get(cells, "Sales Person");
            var salesEmp = FindEmployee(employees, salesRaw);
            if (string.IsNullOrWhiteSpace(salesRaw)) Err("Sales Person", "Sales Person is required.");
            else if (salesEmp is null) Err("Sales Person", $"Sales Person '{salesRaw}' not found.");

            var onboardingRaw = BulkExcelHelper.Get(cells, "Project Onboarding Date");
            var onboardingDate = BulkExcelHelper.ParseDate(onboardingRaw);
            if (string.IsNullOrWhiteSpace(onboardingRaw)) Err("Project Onboarding Date", "Project Onboarding Date is required.");
            else if (!onboardingDate.HasValue) Err("Project Onboarding Date", $"Invalid date '{onboardingRaw}'. Use DD-MM-YYYY or YYYY-MM-DD.");

            var currency = BulkExcelHelper.Get(cells, "Currency").ToUpperInvariant();
            if (string.IsNullOrWhiteSpace(currency)) Err("Currency", "Currency is required (e.g., INR, USD).");
            else if (currency.Length is < 2 or > 10) Err("Currency", $"Invalid currency '{currency}'.");

            if (!string.IsNullOrWhiteSpace(explicitName))
            {
                if (!usedProjectNames.Add(explicitName))
                    Err("Project Name", $"Project Name '{explicitName}' already exists or is duplicated in this file.");
            }

            var startRaw = BulkExcelHelper.Get(cells, "Start Date");
            var startDate = BulkExcelHelper.ParseDate(startRaw);
            if (!string.IsNullOrWhiteSpace(startRaw) && !startDate.HasValue)
                Err("Start Date", $"Invalid Start Date '{startRaw}'.");

            var endRaw = BulkExcelHelper.Get(cells, "End Date");
            var endDate = BulkExcelHelper.ParseDate(endRaw);
            if (!string.IsNullOrWhiteSpace(endRaw) && !endDate.HasValue)
                Err("End Date", $"Invalid End Date '{endRaw}'.");

            if (startDate.HasValue && endDate.HasValue && endDate.Value < startDate.Value)
                Err("End Date", "End Date cannot be earlier than Start Date.");

            var poDateRaw = BulkExcelHelper.Get(cells, "PO Date");
            var poDate = BulkExcelHelper.ParseDate(poDateRaw);
            if (!string.IsNullOrWhiteSpace(poDateRaw) && !poDate.HasValue)
                Err("PO Date", $"Invalid PO Date '{poDateRaw}'.");

            var budgetRaw = BulkExcelHelper.Get(cells, "Budget");
            var budget = BulkExcelHelper.ParseDecimal(budgetRaw);
            if (!string.IsNullOrWhiteSpace(budgetRaw) && (!budget.HasValue || budget.Value < 0))
                Err("Budget", "Budget must be a non-negative number.");

            var taxRaw = BulkExcelHelper.Get(cells, "Tax Percent");
            var tax = BulkExcelHelper.ParseDecimal(taxRaw);
            if (!string.IsNullOrWhiteSpace(taxRaw) && (!tax.HasValue || tax.Value < 0 || tax.Value > 100))
                Err("Tax Percent", "Tax Percent must be between 0 and 100.");

            var pmRaw = BulkExcelHelper.Get(cells, "Project Manager");
            var pmEmp = string.IsNullOrWhiteSpace(pmRaw) ? null : FindEmployee(employees, pmRaw);
            if (!string.IsNullOrWhiteSpace(pmRaw) && pmEmp is null)
                Err("Project Manager", $"Project Manager '{pmRaw}' was not found.");

            var tlRaw = BulkExcelHelper.Get(cells, "Team Lead");
            var tlEmp = string.IsNullOrWhiteSpace(tlRaw) ? null : FindEmployee(employees, tlRaw);
            if (!string.IsNullOrWhiteSpace(tlRaw) && tlEmp is null)
                Err("Team Lead", $"Team Lead '{tlRaw}' was not found.");

            var statusRaw = BulkExcelHelper.Get(cells, "Status").ToLowerInvariant();
            var status = string.IsNullOrWhiteSpace(statusRaw) ? "ongoing" : statusRaw;
            if (status is not ("ongoing" or "new" or "on_hold" or "completed" or "archived" or "draft"))
                Err("Status", $"Invalid status '{statusRaw}'. Allowed: ongoing, new, on_hold, completed.");

            var healthRaw = BulkExcelHelper.Get(cells, "Health").ToLowerInvariant();
            var health = string.IsNullOrWhiteSpace(healthRaw) ? "green" : healthRaw;
            if (health is not ("green" or "amber" or "red"))
                Err("Health", $"Invalid health '{healthRaw}'. Allowed: green, amber, red.");

            if (client is not null && sv is not null && onboardingDate.HasValue)
            {
                validated.Add(new ValidatedProjectRow(
                    RowNumber: rowNum,
                    Client: client,
                    SubVenture: sv,
                    ContractType: matchedContract ?? contractRaw,
                    ProjectType: matchedProjType ?? projectTypeRaw,
                    EngagementManager: em is not null ? $"{em.FirstName} {em.LastName}".Trim() : emRaw,
                    EngagementManagerId: em?.Id,
                    SalesPerson: salesEmp is not null ? $"{salesEmp.FirstName} {salesEmp.LastName}".Trim() : salesRaw,
                    SalesPersonId: salesEmp?.Id,
                    ProjectIssuedDate: onboardingDate.Value,
                    Currency: currency,
                    ExplicitName: string.IsNullOrWhiteSpace(explicitName) ? null : explicitName,
                    Description: NullIfEmpty(BulkExcelHelper.Get(cells, "Description")),
                    Status: status,
                    Health: health,
                    BillingModel: NullIfEmpty(BulkExcelHelper.Get(cells, "Billing Model")),
                    PaymentTerms: NullIfEmpty(BulkExcelHelper.Get(cells, "Payment Terms")),
                    ProjectManagerId: pmEmp?.Id,
                    TeamLeadId: tlEmp?.Id,
                    StartDate: startDate,
                    EndDate: endDate,
                    PoStatus: NullIfEmpty(BulkExcelHelper.Get(cells, "PO Status")),
                    PoNumber: NullIfEmpty(BulkExcelHelper.Get(cells, "PO Number")),
                    PoDate: poDate,
                    Budget: budget,
                    TaxPercent: tax ?? 18m,
                    SectionAComments: NullIfEmpty(BulkExcelHelper.Get(cells, "Section A Comments")),
                    SectionBComments: NullIfEmpty(BulkExcelHelper.Get(cells, "Section B Comments"))));
            }
        }

        if (errors.Count > 0)
        {
            var failedRows = errors.Select(e => e.Row).Distinct().Count();
            var report = BulkExcelHelper.BuildErrorReportBase64(errors, ProjectHeaders, rawRows);
            return new BulkUploadResult(0, failedRows, errors, report, "projects-bulk-error-report.xlsx");
        }

        var now = DateTime.UtcNow;
        var fyStartYear = now.Month >= 4 ? now.Year : now.Year - 1;
        var fyEndYear = (fyStartYear + 1) % 100;
        var fyStartDate = new DateTime(fyStartYear, 4, 1, 0, 0, 0, DateTimeKind.Utc);
        var fyEndDate = new DateTime(fyStartYear + 1, 4, 1, 0, 0, 0, DateTimeKind.Utc);
        var financialYear = $"{fyStartYear}-{fyEndYear:D2}";

        var createdProjects = new List<Project>();

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        var fyProjectCount = await db.Projects.IgnoreQueryFilters()
            .CountAsync(p => p.CreatedAtUtc >= fyStartDate && p.CreatedAtUtc < fyEndDate, ct);

        var clientProjCounts = new Dictionary<Guid, int>();

        foreach (var row in validated)
        {
            await db.Database.ExecuteSqlRawAsync(
                "SELECT pg_advisory_xact_lock(hashtext('project_seq_' || {0}));",
                row.Client.Id.ToString());

            fyProjectCount++;
            var projectSeqId = "P" + fyProjectCount.ToString("D3");
            var svCode = string.IsNullOrWhiteSpace(row.SubVenture.SubVentureCode)
                ? (row.Client.ClientCode ?? "C001") + "-01"
                : row.SubVenture.SubVentureCode.Trim();
            var wbsId = ProjectAppService.BuildWbsId(financialYear, svCode, projectSeqId);

            if (!clientProjCounts.TryGetValue(row.Client.Id, out var cCount))
            {
                cCount = await db.Projects.IgnoreQueryFilters().CountAsync(p => p.ClientId == row.Client.Id, ct);
            }
            cCount++;
            clientProjCounts[row.Client.Id] = cCount;

            var resolvedName = !string.IsNullOrWhiteSpace(row.ExplicitName)
                ? row.ExplicitName
                : ProjectAppService.BuildProjectName(row.Client.Name, row.SubVenture.Name, null, cCount);

            var project = new Project
            {
                ProjectCode = projectSeqId,
                WbsId = wbsId,
                Name = resolvedName,
                Description = row.Description,
                ClientId = row.Client.Id,
                SubVentureId = row.SubVenture.Id,
                Status = row.Status,
                Health = row.Health,
                ContractType = row.ContractType,
                ProjectType = row.ProjectType,
                Currency = row.Currency,
                TaxPercent = row.TaxPercent,
                StartDate = row.StartDate,
                EndDate = row.EndDate,
                Budget = row.Budget,
                Spent = 0m,
                ProjectManagerId = row.ProjectManagerId,
                TeamLeadId = row.TeamLeadId,
                EngagementManager = row.EngagementManager,
                EngagementManagerId = row.EngagementManagerId,
                SalesPerson = row.SalesPerson,
                SalesPersonId = row.SalesPersonId,
                ProjectIssuedDate = row.ProjectIssuedDate,
                SectionAComments = row.SectionAComments,
                SectionBComments = row.SectionBComments,
                WbsStatus = "draft",
                WbsSubStatus = "Draft",
                PoStatus = row.PoStatus,
                PoNumber = row.PoNumber,
                PoDate = row.PoDate,
                BillingModel = row.BillingModel,
                PaymentTerms = row.PaymentTerms,
            };

            db.Projects.Add(project);
            createdProjects.Add(project);
        }

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        foreach (var p in createdProjects)
        {
            await notificationService.NotifyWbsCreatedAsync(p.Id, p.Name, p.WbsId, p.ProjectCode, currentUser.Name, ct);
            if (activityLogs is not null)
            {
                await activityLogs.LogAsync(
                    AuditModuleNames.Projects,
                    "Project",
                    p.Id.ToString(),
                    p.Name,
                    AuditActionNames.Created,
                    $"Bulk imported project '{p.Name}' ({p.ProjectCode}).",
                    ct);
            }
        }

        return new BulkUploadResult(createdProjects.Count, 0, []);
    }

    // ───────────────────────────────────────────────────────────────────────────
    // 2. WBS UPLOAD (SECTION A SERVICES / DELIVERABLES)
    // ───────────────────────────────────────────────────────────────────────────

    private static readonly string[] WbsHeaders =
    [
        "Department",
        "Sub-Department",
        "Service ID",
        "Service Name",
        "Description",
        "Qty",
        "Resource Level",
        "Frequency",
        "Service Model",
        "Delivery Model",
        "Delivery Site",
        "Final Delivery Format",
        "Tools",
        "WBS Start Date",
        "WBS End Date",
        "Duration (Days)",
        "Billing Model",
        "Unit Price",
        "Service Abbreviation",
    ];

    private static readonly HashSet<string> WbsMandatoryHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Department",
        "Sub-Department",
        "Service Name",
        "Qty",
        "Resource Level",
        "Frequency",
        "Delivery Model",
        "Final Delivery Format",
        "Tools",
        "WBS Start Date",
        "Duration (Days)",
    };

    private static readonly string[] WbsFrequencies = ["Once", "Half yearly", "Yearly"];
    private static readonly string[] WbsServiceModels = ["Initial Test", "Initial + 1 Re-test", "Initial + 2 Re-test", "Initial + 3 Re-test"];
    private static readonly string[] WbsDeliveryModels = ["Offsite", "Onsite", "Hybrid"];
    private static readonly string[] WbsDeliveryFormats = ["PDF", "Excel", "Squad 1", "Other Toolbase"];
    private static readonly string[] WbsResourceLevels = ["L1", "L2", "Senior"];

    public async Task<byte[]> BuildWbsSampleAsync(string? contractType, string? projectType, CancellationToken ct = default)
    {
        var catalogs = await db.ServiceCatalogs.AsNoTracking()
            .Include(c => c.SubDepartment!)
                .ThenInclude(sd => sd.Department!)
                    .ThenInclude(d => d.Group)
            .Where(c => c.IsActive)
            .ToListAsync(ct);

        if (!string.IsNullOrWhiteSpace(contractType))
        {
            var filtered = catalogs
                .Where(c => string.Equals(c.SubDepartment?.Department?.Group?.Name, contractType.Trim(), StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (filtered.Count > 0) catalogs = filtered;
        }

        var departments = catalogs
            .Select(c => c.SubDepartment?.Department?.Name)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Cast<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(n => n)
            .ToList();

        var subDepts = catalogs
            .Select(c => c.SubDepartment?.Name)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Cast<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(n => n)
            .ToList();

        var serviceNames = catalogs
            .Select(c => c.Name)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(n => n)
            .ToList();

        var isResourceCt = IsResourceContract(contractType);
        var wbsMandatory = new HashSet<string>(WbsMandatoryHeaders, StringComparer.OrdinalIgnoreCase);
        if (!isResourceCt)
            wbsMandatory.Remove("Resource Level");

        var firstCat = catalogs.FirstOrDefault();
        var nextWeekday = SnapToNextWorkingDay(DateOnly.FromDateTime(DateTime.UtcNow));
        var sampleEnd = AddWorkingDays(nextWeekday, firstCat?.DefaultDurationDays ?? 5);

        var example = new[]
        {
            firstCat?.SubDepartment?.Department?.Name ?? "Services - Testing",
            firstCat?.SubDepartment?.Name ?? "Service - Testing - AppSec",
            firstCat?.Code ?? "",
            firstCat?.Name ?? "Web Application Penetration Testing",
            "Standard scope assessment",
            "1",
            isResourceCt ? "L1" : "",
            "Once",
            "Initial Test",
            "Offsite",
            "",
            "PDF",
            firstCat?.DefaultTools ?? "Burp Suite, OWASP ZAP",
            nextWeekday.ToString("dd-MM-yyyy"),
            sampleEnd.ToString("dd-MM-yyyy"),
            (firstCat?.DefaultDurationDays ?? 5).ToString(),
            "",
            (firstCat?.DefaultUnitPrice ?? 0m).ToString("0.##"),
            firstCat?.Abbreviation ?? "",
        };

        var dropdowns = new List<(string ColumnHeader, string LookupHeader, IReadOnlyList<string> Values)>
        {
            ("Department", "Departments", departments),
            ("Sub-Department", "SubDepartments", subDepts),
            ("Service Name", "Services", serviceNames),
            ("Resource Level", "ResourceLevels", WbsResourceLevels),
            ("Frequency", "Frequencies", WbsFrequencies),
            ("Service Model", "ServiceModels", WbsServiceModels),
            ("Delivery Model", "DeliveryModels", WbsDeliveryModels),
            ("Final Delivery Format", "DeliveryFormats", WbsDeliveryFormats),
        };

        var instructions = new List<(string Field, string Required, string Rule)>
        {
            ("Department *", "Mandatory", "Must match an active Department in Project Masters for the selected Contract Type."),
            ("Sub-Department *", "Mandatory", "Must match the Sub-Department under that Department."),
            ("Service ID", "Optional", "Catalog code (e.g., PT001). Helpful when multiple services have similar names."),
            ("Service Name *", "Mandatory", "Must match an active service in Settings -> Project Masters."),
            ("Qty *", "Mandatory", "Integer >= 1."),
            (isResourceCt ? "Resource Level *" : "Resource Level", isResourceCt ? "Mandatory" : "Optional (Scope Based)", "L1, L2, or Senior (for Qty > 1 you may also write distribution like 'L1=2, Senior=1' summing to Qty)."),
            ("Frequency *", "Mandatory", "Once, Half yearly, Yearly (or NA for Resource contract)."),
            ("Service Model", string.Equals(projectType, "Short term (Ad-hoc)", StringComparison.OrdinalIgnoreCase) ? "Mandatory (Ad-hoc Scope)" : "Optional", "Initial Test, Initial + 1 Re-test, Initial + 2 Re-test, Initial + 3 Re-test."),
            ("Delivery Model *", "Mandatory", "Offsite, Onsite, or Hybrid."),
            ("Delivery Site", "Mandatory when Onsite", "Required whenever Delivery Model is Onsite."),
            ("Final Delivery Format *", "Mandatory", "PDF, Excel, Squad 1, or Other Toolbase."),
            ("Tools *", "Mandatory", "Required tools list (e.g., Burp Suite, Nessus)."),
            ("WBS Start Date *", "Mandatory", "Must be a weekday (Mon-Fri) in DD-MM-YYYY or YYYY-MM-DD format."),
            ("WBS End Date", "Optional", "Must be a weekday >= Start Date. Leave blank to auto-calculate from Frequency / Duration (Days)."),
            ("Duration (Days) *", "Mandatory", "Positive integer > 0 working days."),
        };

        return BulkExcelHelper.BuildTemplateWorkbook(
            "WBS Services",
            WbsHeaders,
            wbsMandatory,
            example,
            dropdowns,
            instructions);
    }

    public async Task<WbsBulkValidationResult> ValidateWbsRowsAsync(
        Stream stream,
        string? contractType,
        string? projectType,
        CancellationToken ct = default)
    {
        using var workbook = new XLWorkbook(stream);
        var sheet = workbook.Worksheets.FirstOrDefault()
            ?? throw new BadRequestException("The Excel workbook does not contain any worksheet.");

        var headerMap = BulkExcelHelper.ReadHeaders(sheet);
        BulkExcelHelper.AddAliases(headerMap,
            ("Service Code", "Service ID"),
            ("Task ID", "Service ID"),
            ("Location", "Delivery Model"),
            ("Location Type", "Delivery Model"),
            ("Site", "Delivery Site"),
            ("Delivery Format", "Final Delivery Format"),
            ("Start Date", "WBS Start Date"),
            ("End Date", "WBS End Date"),
            ("Duration Days", "Duration (Days)"),
            ("Duration", "Duration (Days)"));

        var missingColumns = WbsMandatoryHeaders
            .Where(h => !headerMap.ContainsKey(BulkExcelHelper.NormalizeHeader(h)))
            .ToList();
        if (missingColumns.Count > 0)
            throw new BadRequestException($"Template mismatch: missing required column(s): {string.Join(", ", missingColumns)}.");

        var lastRow = sheet.LastRowUsed()?.RowNumber() ?? 1;
        var rawRows = new List<(int RowNumber, Dictionary<string, string> Cells)>();
        for (var r = 2; r <= lastRow; r++)
        {
            var cells = BulkExcelHelper.ReadRowByHeaders(sheet.Row(r), headerMap);
            if (BulkExcelHelper.IsRowEmpty(cells)) continue;
            rawRows.Add((r, cells));
        }

        if (rawRows.Count == 0)
            throw new BadRequestException("No service rows were found in the uploaded WBS Excel file.");
        if (rawRows.Count > BulkExcelHelper.MaxRows)
            throw new BadRequestException($"Maximum {BulkExcelHelper.MaxRows} rows per upload.");

        var catalogs = await db.ServiceCatalogs.AsNoTracking()
            .Include(c => c.SubDepartment!)
                .ThenInclude(sd => sd.Department!)
                    .ThenInclude(d => d.Group)
            .Where(c => c.IsActive)
            .ToListAsync(ct);

        var isResourceCt = IsResourceContract(contractType);
        var isAdHoc = string.Equals(projectType?.Trim(), "Short term (Ad-hoc)", StringComparison.OrdinalIgnoreCase);

        var validatedServices = new List<ValidatedWbsServiceRowDto>();
        var errors = new List<BulkRowError>();

        foreach (var (rowNum, cells) in rawRows)
        {
            var deptRaw = BulkExcelHelper.Get(cells, "Department");
            var subDeptRaw = BulkExcelHelper.Get(cells, "Sub-Department");
            var taskIdRaw = BulkExcelHelper.Get(cells, "Service ID");
            var serviceNameRaw = BulkExcelHelper.Get(cells, "Service Name");
            var recordLabel = !string.IsNullOrWhiteSpace(serviceNameRaw) ? serviceNameRaw : $"Row {rowNum}";

            void Err(string field, string msg) => errors.Add(new BulkRowError(rowNum, recordLabel, field, msg));

            if (string.IsNullOrWhiteSpace(deptRaw)) Err("Department", "Department is required.");
            if (string.IsNullOrWhiteSpace(subDeptRaw)) Err("Sub-Department", "Sub-Department is required.");
            if (string.IsNullOrWhiteSpace(serviceNameRaw) && string.IsNullOrWhiteSpace(taskIdRaw))
                Err("Service Name", "Service Name is required.");

            // Find matching catalog entry
            var catalogMatches = catalogs.AsEnumerable();
            if (!string.IsNullOrWhiteSpace(contractType))
            {
                var ctFiltered = catalogMatches.Where(c =>
                    string.Equals(c.SubDepartment?.Department?.Group?.Name, contractType.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
                if (ctFiltered.Count > 0) catalogMatches = ctFiltered;
            }
            if (!string.IsNullOrWhiteSpace(deptRaw))
            {
                catalogMatches = catalogMatches.Where(c =>
                    string.Equals(c.SubDepartment?.Department?.Name, deptRaw, StringComparison.OrdinalIgnoreCase));
            }
            if (!string.IsNullOrWhiteSpace(subDeptRaw))
            {
                catalogMatches = catalogMatches.Where(c =>
                    string.Equals(c.SubDepartment?.Name, subDeptRaw, StringComparison.OrdinalIgnoreCase));
            }

            var catalog = (!string.IsNullOrWhiteSpace(taskIdRaw)
                    ? catalogMatches.FirstOrDefault(c => string.Equals(c.Code, taskIdRaw, StringComparison.OrdinalIgnoreCase))
                    : null)
                ?? (!string.IsNullOrWhiteSpace(serviceNameRaw)
                    ? catalogMatches.FirstOrDefault(c => string.Equals(c.Name, serviceNameRaw, StringComparison.OrdinalIgnoreCase))
                    : null);

            if (catalog is null && (!string.IsNullOrWhiteSpace(deptRaw) || !string.IsNullOrWhiteSpace(serviceNameRaw)))
            {
                Err("Service Name", $"Service '{serviceNameRaw}' under '{deptRaw} -> {subDeptRaw}' was not found in Project Masters.");
            }

            var isResourceDeptRow = isResourceCt || IsResourceDept(deptRaw);

            var qtyRaw = BulkExcelHelper.Get(cells, "Qty");
            var qty = BulkExcelHelper.ParseInt(qtyRaw);
            if (string.IsNullOrWhiteSpace(qtyRaw) || !qty.HasValue || qty.Value < 1)
                Err("Qty", "Qty must be an integer >= 1.");

            var resourceLevelRaw = BulkExcelHelper.Get(cells, "Resource Level");
            var requireResourceLevel = !string.IsNullOrWhiteSpace(contractType) ? isResourceCt : isResourceDeptRow;
            var resolvedResourceLevel = ValidateResourceLevel(resourceLevelRaw, qty ?? 1, requireResourceLevel, out var rlError);
            if (rlError is not null) Err("Resource Level", rlError);

            var freqRaw = BulkExcelHelper.Get(cells, "Frequency");
            var matchedFreq = isResourceDeptRow && string.Equals(freqRaw, "NA", StringComparison.OrdinalIgnoreCase)
                ? "NA"
                : WbsFrequencies.FirstOrDefault(f => string.Equals(f, freqRaw, StringComparison.OrdinalIgnoreCase));
            if (string.IsNullOrWhiteSpace(freqRaw))
                Err("Frequency", "Frequency is required.");
            else if (matchedFreq is null)
                Err("Frequency", $"Invalid Frequency '{freqRaw}'. Allowed: {string.Join(", ", WbsFrequencies)}.");

            var deliveryModelRaw = BulkExcelHelper.Get(cells, "Delivery Model");
            var matchedDeliveryModel = WbsDeliveryModels.FirstOrDefault(m => string.Equals(m, deliveryModelRaw, StringComparison.OrdinalIgnoreCase));
            if (string.IsNullOrWhiteSpace(deliveryModelRaw))
                Err("Delivery Model", "Delivery Model is required.");
            else if (matchedDeliveryModel is null)
                Err("Delivery Model", $"Invalid Delivery Model '{deliveryModelRaw}'. Allowed: {string.Join(", ", WbsDeliveryModels)}.");

            var deliverySite = BulkExcelHelper.Get(cells, "Delivery Site");
            if (string.Equals(matchedDeliveryModel, "Onsite", StringComparison.OrdinalIgnoreCase) && string.IsNullOrWhiteSpace(deliverySite))
                Err("Delivery Site", "Delivery Site is required when Delivery Model is Onsite.");

            var serviceModelRaw = BulkExcelHelper.Get(cells, "Service Model");
            var matchedServiceModel = isResourceDeptRow
                ? "NA"
                : WbsServiceModels.FirstOrDefault(m => string.Equals(m, serviceModelRaw, StringComparison.OrdinalIgnoreCase));

            if (!isResourceDeptRow)
            {
                if (isAdHoc && string.IsNullOrWhiteSpace(serviceModelRaw))
                    Err("Service Model", "Service Model is required for Short term (Ad-hoc) projects.");
                else if (!string.IsNullOrWhiteSpace(serviceModelRaw) && matchedServiceModel is null)
                    Err("Service Model", $"Invalid Service Model '{serviceModelRaw}'. Allowed: {string.Join(", ", WbsServiceModels)}.");
            }

            var deliveryFormatRaw = BulkExcelHelper.Get(cells, "Final Delivery Format");
            var matchedFormat = WbsDeliveryFormats.FirstOrDefault(f => string.Equals(f, deliveryFormatRaw, StringComparison.OrdinalIgnoreCase));
            if (string.IsNullOrWhiteSpace(deliveryFormatRaw))
                Err("Final Delivery Format", "Final Delivery Format is required.");
            else if (matchedFormat is null)
                Err("Final Delivery Format", $"Invalid Final Delivery Format '{deliveryFormatRaw}'. Allowed: {string.Join(", ", WbsDeliveryFormats)}.");

            var tools = BulkExcelHelper.Get(cells, "Tools");
            if (string.IsNullOrWhiteSpace(tools))
                tools = catalog?.DefaultTools ?? string.Empty;
            if (string.IsNullOrWhiteSpace(tools))
                Err("Tools", "Tools is required.");

            var durationRaw = BulkExcelHelper.Get(cells, "Duration (Days)");
            var durationDays = BulkExcelHelper.ParseInt(durationRaw) ?? catalog?.DefaultDurationDays;
            if (!durationDays.HasValue || durationDays.Value <= 0)
                Err("Duration (Days)", "Duration (Days) must be an integer > 0.");

            var startRaw = BulkExcelHelper.Get(cells, "WBS Start Date");
            var startDate = BulkExcelHelper.ParseDate(startRaw);
            if (string.IsNullOrWhiteSpace(startRaw))
                Err("WBS Start Date", "WBS Start Date is required.");
            else if (!startDate.HasValue)
                Err("WBS Start Date", $"Invalid WBS Start Date '{startRaw}'. Use DD-MM-YYYY or YYYY-MM-DD.");
            else if (IsWeekend(startDate.Value))
                Err("WBS Start Date", "WBS Start Date cannot be on a Saturday or Sunday.");

            var endRaw = BulkExcelHelper.Get(cells, "WBS End Date");
            var endDate = BulkExcelHelper.ParseDate(endRaw);
            if (!string.IsNullOrWhiteSpace(endRaw))
            {
                if (!endDate.HasValue)
                    Err("WBS End Date", $"Invalid WBS End Date '{endRaw}'. Use DD-MM-YYYY or YYYY-MM-DD.");
                else if (IsWeekend(endDate.Value))
                    Err("WBS End Date", "WBS End Date cannot be on a Saturday or Sunday.");
                else if (startDate.HasValue && endDate.Value < startDate.Value)
                    Err("WBS End Date", "WBS End Date cannot be before WBS Start Date.");
            }
            else if (startDate.HasValue && durationDays.HasValue && durationDays.Value > 0)
            {
                endDate = matchedFreq switch
                {
                    "Half yearly" => AddCalendarMonthsWorking(startDate.Value, 6),
                    "Yearly" => AddCalendarMonthsWorking(startDate.Value, 12),
                    _ => AddWorkingDays(startDate.Value, durationDays.Value),
                };
            }

            var unitPriceRaw = BulkExcelHelper.Get(cells, "Unit Price");
            var unitPrice = !string.IsNullOrWhiteSpace(unitPriceRaw)
                ? BulkExcelHelper.ParseDecimal(unitPriceRaw)
                : (catalog?.DefaultUnitPrice ?? 0m);
            if (!unitPrice.HasValue || unitPrice.Value < 0)
                Err("Unit Price", "Unit Price must be a non-negative number.");

            if (catalog is not null && qty.HasValue && qty.Value >= 1 && durationDays.HasValue && durationDays.Value > 0 && startDate.HasValue && endDate.HasValue)
            {
                var qVal = qty.Value;
                var dDays = durationDays.Value;
                var dHrs = dDays * 8;
                var tDays = qVal * dDays;
                var tHrs = qVal * dHrs;
                var uPrice = unitPrice ?? 0m;

                validatedServices.Add(new ValidatedWbsServiceRowDto(
                    ServiceCatalogId: catalog.Id,
                    TaskId: !string.IsNullOrWhiteSpace(taskIdRaw) ? taskIdRaw : catalog.Code,
                    Department: catalog.SubDepartment?.Department?.Name ?? deptRaw,
                    SubDepartment: catalog.SubDepartment?.Name ?? subDeptRaw,
                    ServiceName: catalog.Name,
                    ServiceAbbreviation: NullIfEmpty(BulkExcelHelper.Get(cells, "Service Abbreviation")) ?? catalog.Abbreviation,
                    Qty: qVal,
                    Description: NullIfEmpty(BulkExcelHelper.Get(cells, "Description")) ?? catalog.Description,
                    ResourceLevel: resolvedResourceLevel,
                    Frequency: matchedFreq ?? "Once",
                    ServiceModel: matchedServiceModel ?? (isResourceDeptRow ? "NA" : ""),
                    DeliveryModel: matchedDeliveryModel ?? "Offsite",
                    DeliverySite: string.Equals(matchedDeliveryModel, "Onsite", StringComparison.OrdinalIgnoreCase) ? deliverySite : null,
                    FinalDeliveryFormat: matchedFormat ?? "PDF",
                    Tools: tools,
                    StartDate: startDate.Value,
                    EndDate: endDate.Value,
                    DurationDays: dDays,
                    DurationHours: dHrs,
                    TotalDays: tDays,
                    TotalHours: tHrs,
                    UnitPrice: uPrice,
                    Total: qVal * uPrice));
            }
        }

        if (errors.Count > 0)
        {
            var failedRows = errors.Select(e => e.Row).Distinct().Count();
            var report = BulkExcelHelper.BuildErrorReportBase64(errors, WbsHeaders, rawRows);
            return new WbsBulkValidationResult(
                new BulkUploadResult(0, failedRows, errors, report, "wbs-bulk-error-report.xlsx"),
                []);
        }

        return new WbsBulkValidationResult(
            new BulkUploadResult(validatedServices.Count, 0, []),
            validatedServices);
    }

    public async Task<BulkUploadResult> ImportProjectWbsAsync(Guid projectId, Stream stream, CancellationToken ct = default)
    {
        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == projectId, ct)
            ?? throw new NotFoundException($"Project with ID '{projectId}' was not found.");

        var validation = await ValidateWbsRowsAsync(stream, project.ContractType, project.ProjectType, ct);
        if (validation.Summary.Errors.Count > 0)
            return validation.Summary;

        var existingMaxSort = await db.ProjectServices
            .Where(s => s.ProjectId == projectId)
            .MaxAsync(s => (int?)s.SortOrder, ct) ?? 0;

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        var sort = existingMaxSort;
        foreach (var row in validation.Services)
        {
            sort += 10;
            await projectAppService.AddProjectServiceAsync(
                projectId,
                new CreateProjectServiceRequest(
                    ServiceCatalogId: row.ServiceCatalogId,
                    TaskId: row.TaskId,
                    Department: row.Department,
                    SubDepartment: row.SubDepartment,
                    ServiceName: row.ServiceName,
                    Qty: row.Qty,
                    Description: row.Description,
                    ResourceLevel: row.ResourceLevel,
                    Frequency: row.Frequency,
                    Location: row.DeliveryModel,
                    LocationText: row.DeliverySite,
                    ServiceModel: row.ServiceModel,
                    DeliveryModel: "Agile",
                    FinalDeliveryFormat: row.FinalDeliveryFormat,
                    BillingModel: NullIfEmpty(project.BillingModel),
                    Tools: row.Tools,
                    StartDate: row.StartDate,
                    EndDate: row.EndDate,
                    DurationDays: row.DurationDays,
                    UnitPrice: row.UnitPrice,
                    SortOrder: sort,
                    GenerateInvoices: true,
                    ServiceAbbreviation: row.ServiceAbbreviation),
                ct);
        }

        await tx.CommitAsync(ct);

        return new BulkUploadResult(validation.Services.Count, 0, []);
    }

    // ───────────────────────────────────────────────────────────────────────────
    // 3. PROJECT TASKS BULK UPLOAD
    // ───────────────────────────────────────────────────────────────────────────

    private static readonly string[] TaskHeaders =
    [
        "Service Name",
        "Task Title",
        "Task Type",
        "Description",
        "Period",
        "Phase",
        "Stage",
        "Priority",
        "Planned Start Date",
        "Planned End Date",
        "Estimated Hours",
    ];

    private static readonly HashSet<string> TaskMandatoryHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Service Name",
        "Task Title",
    };

    private static readonly string[] TaskTypes = ["Managerial Task", "Training/Learning"];
    private static readonly string[] TaskStages = ["Not Started", "Ready to Start", "Ongoing", "In Progress", "On Hold", "Completed"];
    private static readonly string[] TaskPriorities = ["low", "medium", "high", "critical"];

    public async Task<byte[]> BuildTasksSampleAsync(Guid projectId, CancellationToken ct = default)
    {
        var project = await db.Projects.AsNoTracking().FirstOrDefaultAsync(p => p.Id == projectId, ct)
            ?? throw new NotFoundException($"Project with ID '{projectId}' was not found.");

        var services = await db.ProjectServices.AsNoTracking()
            .Where(s => s.ProjectId == projectId && s.DeletedAtUtc == null && s.IsReady)
            .OrderBy(s => s.SortOrder).ThenBy(s => s.ServiceName)
            .Select(s => s.ServiceName)
            .Distinct()
            .ToListAsync(ct);

        var startStr = (project.StartDate ?? DateOnly.FromDateTime(DateTime.UtcNow)).ToString("dd-MM-yyyy");
        var endStr = (project.EndDate ?? DateOnly.FromDateTime(DateTime.UtcNow).AddDays(5)).ToString("dd-MM-yyyy");

        var example = new[]
        {
            services.FirstOrDefault() ?? "Service Name from Project WBS",
            "Kick-off and scoping walkthrough",
            "Managerial Task",
            "Conduct initial alignment meeting and finalize test checklist",
            "",
            "Planning",
            "Ready to Start",
            "medium",
            startStr,
            endStr,
            "8",
        };

        var dropdowns = new List<(string ColumnHeader, string LookupHeader, IReadOnlyList<string> Values)>
        {
            ("Service Name", "ReadyServices", services),
            ("Task Type", "TaskTypes", TaskTypes),
            ("Stage", "Stages", TaskStages),
            ("Priority", "Priorities", TaskPriorities),
        };

        var instructions = new List<(string Field, string Required, string Rule)>
        {
            ("Service Name *", "Mandatory", "Must match an active Service on this project whose WBS prerequisites are marked Ready."),
            ("Task Title *", "Mandatory", "Non-empty task title."),
            ("Task Type", "Optional", "Managerial Task or Training/Learning."),
            ("Description", "Optional", "Detailed description of task scope."),
            ("Period", "Optional", "e.g., Q1, Q2, Month 1 (leave blank if not applicable)."),
            ("Phase", "Optional", "e.g., Planning, Execution, Reporting (defaults to Execution)."),
            ("Stage", "Optional", "Not Started (default), Ready to Start, Ongoing, On Hold, or Completed."),
            ("Priority", "Optional", "low, medium (default), high, or critical."),
            ("Planned Start Date / End Date", "Optional", "DD-MM-YYYY or YYYY-MM-DD; End Date must be >= Start Date."),
            ("Estimated Hours", "Optional", "Non-negative numeric hours."),
        };

        return BulkExcelHelper.BuildTemplateWorkbook(
            "Tasks",
            TaskHeaders,
            TaskMandatoryHeaders,
            example,
            dropdowns,
            instructions);
    }

    public async Task<BulkUploadResult> ImportTasksAsync(Guid projectId, Stream stream, CancellationToken ct = default)
    {
        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == projectId, ct)
            ?? throw new NotFoundException($"Project with ID '{projectId}' was not found.");

        using var workbook = new XLWorkbook(stream);
        var sheet = workbook.Worksheets.FirstOrDefault()
            ?? throw new BadRequestException("The Excel workbook does not contain any worksheet.");

        var headerMap = BulkExcelHelper.ReadHeaders(sheet);
        BulkExcelHelper.AddAliases(headerMap,
            ("Service", "Service Name"),
            ("Title", "Task Title"),
            ("Name", "Task Title"),
            ("Start Date", "Planned Start Date"),
            ("End Date", "Planned End Date"),
            ("Est Hours", "Estimated Hours"));

        var missingColumns = TaskMandatoryHeaders
            .Where(h => !headerMap.ContainsKey(BulkExcelHelper.NormalizeHeader(h)))
            .ToList();
        if (missingColumns.Count > 0)
            throw new BadRequestException($"Template mismatch: missing required column(s): {string.Join(", ", missingColumns)}.");

        var lastRow = sheet.LastRowUsed()?.RowNumber() ?? 1;
        var rawRows = new List<(int RowNumber, Dictionary<string, string> Cells)>();
        for (var r = 2; r <= lastRow; r++)
        {
            var cells = BulkExcelHelper.ReadRowByHeaders(sheet.Row(r), headerMap);
            if (BulkExcelHelper.IsRowEmpty(cells)) continue;
            rawRows.Add((r, cells));
        }

        if (rawRows.Count == 0)
            throw new BadRequestException("No task rows were found in the uploaded Excel file.");
        if (rawRows.Count > BulkExcelHelper.MaxRows)
            throw new BadRequestException($"Maximum {BulkExcelHelper.MaxRows} rows per upload.");

        var projectServices = await db.ProjectServices
            .Where(s => s.ProjectId == projectId && s.DeletedAtUtc == null)
            .ToListAsync(ct);

        var pendingKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var requests = new List<CreateProjectTaskRequest>();
        var errors = new List<BulkRowError>();

        foreach (var (rowNum, cells) in rawRows)
        {
            var serviceNameRaw = BulkExcelHelper.Get(cells, "Service Name");
            var title = BulkExcelHelper.Get(cells, "Task Title");
            var recordLabel = !string.IsNullOrWhiteSpace(title) ? title : $"Row {rowNum}";

            void Err(string field, string msg) => errors.Add(new BulkRowError(rowNum, recordLabel, field, msg));

            ProjectServiceEntity? matchedService = null;
            if (string.IsNullOrWhiteSpace(serviceNameRaw))
            {
                Err("Service Name", "Service Name is required.");
            }
            else
            {
                matchedService = projectServices.FirstOrDefault(s =>
                    string.Equals(s.ServiceName.Trim(), serviceNameRaw, StringComparison.OrdinalIgnoreCase));
                if (matchedService is null)
                    Err("Service Name", $"Service '{serviceNameRaw}' does not exist on this project.");
                else if (!matchedService.IsReady)
                    Err("Service Name", $"Service '{matchedService.ServiceName}' is not Ready to Start yet.");
            }

            if (string.IsNullOrWhiteSpace(title))
                Err("Task Title", "Task Title is required.");

            var taskTypeRaw = BulkExcelHelper.Get(cells, "Task Type");
            var matchedTaskType = string.IsNullOrWhiteSpace(taskTypeRaw)
                ? null
                : TaskTypes.FirstOrDefault(t => string.Equals(t, taskTypeRaw, StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrWhiteSpace(taskTypeRaw) && matchedTaskType is null)
                Err("Task Type", $"Invalid Task Type '{taskTypeRaw}'. Allowed: Managerial Task, Training/Learning.");

            var stageRaw = BulkExcelHelper.Get(cells, "Stage");
            var matchedStage = string.IsNullOrWhiteSpace(stageRaw)
                ? "Not Started"
                : TaskStages.FirstOrDefault(s => string.Equals(s, stageRaw, StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrWhiteSpace(stageRaw) && matchedStage is null)
                Err("Stage", $"Invalid Stage '{stageRaw}'. Allowed: {string.Join(", ", TaskStages)}.");

            var priorityRaw = BulkExcelHelper.Get(cells, "Priority");
            var matchedPriority = string.IsNullOrWhiteSpace(priorityRaw)
                ? "medium"
                : TaskPriorities.FirstOrDefault(p => string.Equals(p, priorityRaw, StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrWhiteSpace(priorityRaw) && matchedPriority is null)
                Err("Priority", "Invalid Priority. Allowed: low, medium, high, critical.");

            var pStartRaw = BulkExcelHelper.Get(cells, "Planned Start Date");
            var pStart = BulkExcelHelper.ParseDate(pStartRaw);
            if (!string.IsNullOrWhiteSpace(pStartRaw) && !pStart.HasValue)
                Err("Planned Start Date", $"Invalid date '{pStartRaw}'. Use DD-MM-YYYY or YYYY-MM-DD.");

            var pEndRaw = BulkExcelHelper.Get(cells, "Planned End Date");
            var pEnd = BulkExcelHelper.ParseDate(pEndRaw);
            if (!string.IsNullOrWhiteSpace(pEndRaw) && !pEnd.HasValue)
                Err("Planned End Date", $"Invalid date '{pEndRaw}'. Use DD-MM-YYYY or YYYY-MM-DD.");

            if (pStart.HasValue && pEnd.HasValue && pEnd.Value < pStart.Value)
                Err("Planned End Date", "Planned End Date cannot be earlier than Planned Start Date.");

            var estRaw = BulkExcelHelper.Get(cells, "Estimated Hours");
            var estHours = BulkExcelHelper.ParseDecimal(estRaw);
            if (!string.IsNullOrWhiteSpace(estRaw) && (!estHours.HasValue || estHours.Value < 0))
                Err("Estimated Hours", "Estimated Hours must be a non-negative number.");

            var period = BulkExcelHelper.Get(cells, "Period");
            var phase = BulkExcelHelper.Get(cells, "Phase");
            if (matchedService is not null && !string.IsNullOrWhiteSpace(title))
            {
                var dupKey = $"{matchedService.Id}||{period}||{phase}||{title}";
                if (!pendingKeys.Add(dupKey))
                    Err("Task Title", $"Duplicate task '{title}' under service '{matchedService.ServiceName}' in this file.");
            }

            if (matchedService is not null && !string.IsNullOrWhiteSpace(title))
            {
                requests.Add(new CreateProjectTaskRequest(
                    Title: title,
                    ProjectServiceId: matchedService.Id,
                    Description: NullIfEmpty(BulkExcelHelper.Get(cells, "Description")),
                    Period: period,
                    Phase: string.IsNullOrWhiteSpace(phase) ? "Execution" : phase,
                    Stage: matchedStage ?? "Not Started",
                    Priority: matchedPriority ?? "medium",
                    PlannedStartDate: pStart,
                    PlannedEndDate: pEnd,
                    EstimatedHours: estHours,
                    TaskType: matchedTaskType));
            }
        }

        if (errors.Count > 0)
        {
            var failedRows = errors.Select(e => e.Row).Distinct().Count();
            var report = BulkExcelHelper.BuildErrorReportBase64(errors, TaskHeaders, rawRows);
            return new BulkUploadResult(0, failedRows, errors, report, "tasks-bulk-error-report.xlsx");
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        foreach (var req in requests)
        {
            await projectAppService.CreateProjectTaskAsync(projectId, req, ct);
        }
        await tx.CommitAsync(ct);

        return new BulkUploadResult(requests.Count, 0, []);
    }

    // ───────────────────────────────────────────────────────────────────────────
    // Shared Helpers
    // ───────────────────────────────────────────────────────────────────────────

    internal static string ValidateResourceLevel(string raw, int qty, bool required, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(raw))
        {
            if (required)
                error = "Resource Level is required.";
            return "";
        }

        var trimmed = raw.Trim();
        var single = WbsResourceLevels.FirstOrDefault(l => string.Equals(l, trimmed, StringComparison.OrdinalIgnoreCase));
        if (single is not null)
            return qty <= 1 ? single : $"{single}={qty}";

        // Support compact distribution strings like "L1=2, Senior=1"
        var parts = trimmed.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var sum = 0;
        var normalized = new List<string>();
        foreach (var part in parts)
        {
            var eq = part.Split('=', 2, StringSplitOptions.TrimEntries);
            if (eq.Length != 2 || !int.TryParse(eq[1], out var count) || count < 0)
            {
                error = $"Invalid Resource Level '{trimmed}'. Use L1, L2, Senior, or 'L1=2, Senior=1'.";
                return "";
            }
            var lvl = WbsResourceLevels.FirstOrDefault(l => string.Equals(l, eq[0], StringComparison.OrdinalIgnoreCase));
            if (lvl is null)
            {
                error = $"Unknown Resource Level '{eq[0]}'. Allowed: L1, L2, Senior.";
                return "";
            }
            if (count > 0)
            {
                sum += count;
                normalized.Add($"{lvl}={count}");
            }
        }

        if (sum != qty)
        {
            error = $"Resource Level distribution must equal Qty ({sum}/{qty}).";
            return "";
        }

        return string.Join(", ", normalized);
    }

    private static bool IsResourceContract(string? ct) =>
        !string.IsNullOrWhiteSpace(ct) && ct.Trim().StartsWith("resource", StringComparison.OrdinalIgnoreCase);

    private static bool IsResourceDept(string? dept) =>
        !string.IsNullOrWhiteSpace(dept) && dept.Trim().Equals("Resource", StringComparison.OrdinalIgnoreCase);

    private static bool IsWeekend(DateOnly d) =>
        d.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;

    private static DateOnly SnapToNextWorkingDay(DateOnly d)
    {
        while (IsWeekend(d)) d = d.AddDays(1);
        return d;
    }

    private static DateOnly SnapToPrevWorkingDay(DateOnly d)
    {
        while (IsWeekend(d)) d = d.AddDays(-1);
        return d;
    }

    private static DateOnly AddWorkingDays(DateOnly start, int days)
    {
        var current = SnapToNextWorkingDay(start);
        var remaining = Math.Max(1, days);
        while (remaining > 1)
        {
            current = current.AddDays(1);
            if (!IsWeekend(current)) remaining--;
        }
        return current;
    }

    private static DateOnly AddCalendarMonthsWorking(DateOnly start, int months)
    {
        var next = start.AddMonths(months);
        return IsWeekend(next) ? SnapToPrevWorkingDay(next) : next;
    }

    private static Employee? FindEmployee(IReadOnlyList<Employee> employees, string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var needle = raw.Trim();
        return employees.FirstOrDefault(e => string.Equals(e.EmployeeCode, needle, StringComparison.OrdinalIgnoreCase))
            ?? employees.FirstOrDefault(e => string.Equals($"{e.FirstName} {e.LastName}".Trim(), needle, StringComparison.OrdinalIgnoreCase));
    }

    private static string? NullIfEmpty(string? s) =>
        string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private sealed record ValidatedProjectRow(
        int RowNumber,
        Customers.Models.Client Client,
        Customers.Models.SubVenture SubVenture,
        string ContractType,
        string ProjectType,
        string EngagementManager,
        Guid? EngagementManagerId,
        string SalesPerson,
        Guid? SalesPersonId,
        DateOnly ProjectIssuedDate,
        string Currency,
        string? ExplicitName,
        string? Description,
        string Status,
        string Health,
        string? BillingModel,
        string? PaymentTerms,
        Guid? ProjectManagerId,
        Guid? TeamLeadId,
        DateOnly? StartDate,
        DateOnly? EndDate,
        string? PoStatus,
        string? PoNumber,
        DateOnly? PoDate,
        decimal? Budget,
        decimal TaxPercent,
        string? SectionAComments,
        string? SectionBComments);
}

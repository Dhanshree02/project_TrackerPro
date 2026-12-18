using System.Globalization;
using System.Text.RegularExpressions;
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

    Task<byte[]> BuildWbsSampleAsync(string? contractType, string? projectType, Guid? projectId = null, CancellationToken ct = default);
    Task<WbsBulkValidationResult> ValidateWbsRowsAsync(Stream stream, string? contractType, string? projectType, IReadOnlyCollection<string>? existingTaskIds = null, CancellationToken ct = default);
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
        "Subventure Name",
        "Contract Type",
        "Project Type",
        "Project Manager",
        "Senior Project Manager",
        "Engagement Manager",
        "Sales Person",
        "Project Onboarding Date",
        "Comment",
        "Currency",
        "Project Name",
        "Description",
        "Status",
        "Health",
        "Billing Model",
        "Payment Terms",
        "Team Lead",
        "Start Date",
        "End Date",
        "PO Status",
        "PO Number",
        "PO Date",
        "Budget",
        "Tax Percent",
        "Section B Comments",
    ];

    private static readonly HashSet<string> ProjectMandatoryHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Customer Name",
        "Subventure Name",
        "Contract Type",
        "Project Type",
        "Engagement Manager",
        "Sales Person",
        "Project Onboarding Date",
    };

    public async Task<byte[]> BuildProjectsSampleAsync(CancellationToken ct = default)
    {
        var clients = await db.Clients.AsNoTracking()
            .Include(c => c.SubVentures)
            .OrderBy(c => c.Name)
            .ToListAsync(ct);

        var customerNames = clients
            .Where(c => !string.IsNullOrWhiteSpace(c.Name))
            .Select(c => c.Name.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var subVentureGroups = BuildSubVentureCascadeGroups(clients);
        var subVentureNames = subVentureGroups
            .SelectMany(g => g.ChildValues)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var contractTypes = await db.ServiceGroups.AsNoTracking()
            .Where(g => g.IsActive)
            .OrderBy(g => g.SortOrder).ThenBy(g => g.Name)
            .Select(g => g.Name)
            .ToListAsync(ct);
        if (contractTypes.Count == 0)
            contractTypes = ["Scope", "Resource"];

        var projectTypeScreenOpts = await db.ScreenOptions.AsNoTracking()
            .Where(o => o.IsActive && o.Category == ScreenOptionCategory.WbsProjectType)
            .OrderBy(o => o.SortOrder).ThenBy(o => o.Name)
            .ToListAsync(ct);

        var projectTypeGroups = BuildProjectTypeCascadeGroups(contractTypes, projectTypeScreenOpts);
        var allProjectTypes = projectTypeGroups
            .SelectMany(g => g.ChildValues)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var billingModels = await db.ScreenOptions.AsNoTracking()
            .Where(o => o.IsActive && o.Category == ScreenOptionCategory.BillingModel)
            .Select(o => o.Name)
            .Distinct()
            .ToListAsync(ct);
        if (billingModels.Count == 0)
            billingModels = ["100% Advance", "50% Advance + 50% on Delivery", "Monthly Arrears"];

        var activeEmployees = await LoadActiveEmployeesWithRolesAsync(ct);
        var rbacByDesignation = await LoadRbacRolesByDesignationAsync(ct);
        var floorByDesignation = await LoadOnFloorRolesByDesignationAsync(ct);

        var allEmployeeNames = activeEmployees
            .Select(FormatEmployeeName)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var pmNames = activeEmployees
            .Where(e => IsProjectManager(e, floorByDesignation))
            .Select(FormatEmployeeName)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (pmNames.Count == 0) pmNames = allEmployeeNames;

        var spmNames = activeEmployees
            .Where(e => IsSeniorProjectManager(e, floorByDesignation))
            .Select(FormatEmployeeName)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (spmNames.Count == 0) spmNames = allEmployeeNames;

        var emNames = activeEmployees
            .Where(e => IsEngagementManager(e, rbacByDesignation))
            .Select(FormatEmployeeName)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (emNames.Count == 0) emNames = allEmployeeNames;

        var salesNames = activeEmployees
            .Where(e => IsSalesPerson(e, rbacByDesignation))
            .Select(FormatEmployeeName)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (salesNames.Count == 0) salesNames = allEmployeeNames;

        var firstClient = clients.FirstOrDefault(c => c.SubVentures.Any(s => s.DeletedAtUtc == null))
            ?? clients.FirstOrDefault();
        var firstSv = firstClient?.SubVentures
            .Where(s => s.DeletedAtUtc == null)
            .OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();
        var defaultContract = contractTypes.FirstOrDefault() ?? "Scope";
        var defaultProjectType = projectTypeGroups
            .FirstOrDefault(g => string.Equals(g.ParentValue, defaultContract, StringComparison.OrdinalIgnoreCase))
            .ChildValues?.FirstOrDefault()
            ?? allProjectTypes.FirstOrDefault()
            ?? "Short term (Ad-hoc)";
        var todayStr = DateOnly.FromDateTime(DateTime.UtcNow).ToString("dd-MM-yyyy");

        var example = new[]
        {
            firstClient?.Name ?? "Acme Corp",
            firstSv?.Name ?? "Acme Division",
            defaultContract,
            defaultProjectType,
            pmNames.FirstOrDefault() ?? "",
            spmNames.FirstOrDefault() ?? "",
            firstClient?.EngagementManager ?? emNames.FirstOrDefault() ?? "",
            firstClient?.SalesManager ?? salesNames.FirstOrDefault() ?? "",
            todayStr,
            "Initial project onboarding scope",
            "INR",
            "",
            "Security assessment engagement",
            "ongoing",
            "green",
            billingModels.FirstOrDefault() ?? "100% Advance",
            "100% Before Project Start",
            "",
            "",
            "",
            "Pending",
            "",
            "",
            "",
            "18",
            "",
        };

        var dropdowns = new List<(string ColumnHeader, string LookupHeader, IReadOnlyList<string> Values)>
        {
            ("Customer Name", "Customers", customerNames),
            ("Subventure Name", "Subventures", subVentureNames),
            ("Contract Type", "ContractTypes", contractTypes),
            ("Project Type", "ProjectTypes", allProjectTypes),
            ("Project Manager", "ProjectManagers", pmNames),
            ("Senior Project Manager", "SeniorProjectManagers", spmNames),
            ("Engagement Manager", "EngagementManagers", emNames),
            ("Sales Person", "SalesPersons", salesNames),
            ("Currency", "Currencies", ["INR", "USD", "EUR", "GBP", "AED", "SGD"]),
            ("Status", "Statuses", ["ongoing", "new", "on_hold", "completed"]),
            ("Health", "HealthOptions", ["green", "amber", "red"]),
            ("Billing Model", "BillingModels", billingModels),
        };

        var cascadingDropdowns = BuildProjectTemplateCascadingDropdowns(subVentureGroups, projectTypeGroups);

        var instructions = new List<(string Field, string Required, string Rule)>
        {
            ("Customer Name *", "Mandatory", "Must match an existing Customer Name."),
            ("Subventure Name *", "Mandatory", "Dependent on Customer Name. Select Customer Name first to see only active Sub-Ventures under that Customer."),
            ("Contract Type *", "Mandatory", "Scope or Resource (matches Settings -> Project Masters contract types)."),
            ("Project Type *", "Mandatory", "Dependent on Contract Type (e.g., Resource -> Long Term; Scope -> Short term (Ad-hoc) or Long Term)."),
            ("Project Manager", "Optional", "Full name (or Employee Code) of an active Project Manager (On-Floor Role: Manager / Project Manager)."),
            ("Senior Project Manager", "Optional", "Full name (or Employee Code) of an active Senior Project Manager (On-Floor Role: Sr. Manager)."),
            ("Engagement Manager *", "Mandatory", "Full name (or Employee Code) of an active Engagement Manager."),
            ("Sales Person *", "Mandatory", "Full name (or Employee Code) of an active Sales Manager / Sales Person."),
            ("Project Onboarding Date *", "Mandatory", "Format DD-MM-YYYY or YYYY-MM-DD."),
            ("Comment", "Optional", "Project onboarding notes / Section A comments."),
            ("Currency", "Optional", "3-letter currency code such as INR, USD, EUR, GBP (defaults to INR)."),
            ("Project Name", "Optional", "Leave blank to auto-generate standard project name, or provide a unique custom name."),
            ("Status / Health", "Optional", "Status defaults to ongoing; Health defaults to green."),
            ("Start Date / End Date", "Optional", "Leave blank to derive automatically from WBS Services after WBS Bulk Upload."),
            ("Budget / Tax Percent", "Optional", "Non-negative numbers. Tax Percent defaults to 18."),
        };

        return BulkExcelHelper.BuildTemplateWorkbook(
            "Projects",
            ProjectHeaders,
            ProjectMandatoryHeaders,
            example,
            dropdowns,
            instructions,
            cascadingDropdowns);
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
            ("Sub-Venture Name", "Subventure Name"),
            ("Sub Venture Name", "Subventure Name"),
            ("End Customer Name", "Subventure Name"),
            ("SPM", "Senior Project Manager"),
            ("Senior PM", "Senior Project Manager"),
            ("EM", "Engagement Manager"),
            ("Sales Manager", "Sales Person"),
            ("Onboarding Date", "Project Onboarding Date"),
            ("Project Issued Date", "Project Onboarding Date"),
            ("Comments", "Comment"),
            ("Section A Comments", "Comment"));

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
            .OrderBy(g => g.SortOrder).ThenBy(g => g.Name)
            .Select(g => g.Name)
            .ToListAsync(ct);
        if (serviceGroups.Count == 0)
            serviceGroups = ["Scope", "Resource"];

        var projectTypeScreenOpts = await db.ScreenOptions.AsNoTracking()
            .Where(o => o.IsActive && o.Category == ScreenOptionCategory.WbsProjectType)
            .OrderBy(o => o.SortOrder).ThenBy(o => o.Name)
            .ToListAsync(ct);

        var projectTypeGroups = BuildProjectTypeCascadeGroups(serviceGroups, projectTypeScreenOpts);

        var employees = await LoadActiveEmployeesWithRolesAsync(ct);
        var rbacByDesignation = await LoadRbacRolesByDesignationAsync(ct);
        var floorByDesignation = await LoadOnFloorRolesByDesignationAsync(ct);
        var emEmployees = employees.Where(e => IsEngagementManager(e, rbacByDesignation)).ToList();
        var salesEmployees = employees.Where(e => IsSalesPerson(e, rbacByDesignation)).ToList();
        var pmEmployees = employees.Where(e => IsProjectManager(e, floorByDesignation)).ToList();
        var spmEmployees = employees.Where(e => IsSeniorProjectManager(e, floorByDesignation)).ToList();

        var existingProjectNames = await db.Projects.AsNoTracking()
            .Select(p => p.Name.ToLower())
            .ToListAsync(ct);
        var usedProjectNames = new HashSet<string>(existingProjectNames, StringComparer.OrdinalIgnoreCase);

        var validated = new List<ValidatedProjectRow>();
        var errors = new List<BulkRowError>();

        foreach (var (rowNum, cells) in rawRows)
        {
            var customerRaw = BulkExcelHelper.Get(cells, "Customer Name");
            var svRaw = BulkExcelHelper.Get(cells, "Subventure Name");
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
                Err("Subventure Name", "Subventure Name is required.");
            else if (client is not null)
            {
                sv = client.SubVentures.FirstOrDefault(s => s.DeletedAtUtc == null && string.Equals(s.Name.Trim(), svRaw, StringComparison.OrdinalIgnoreCase));
                if (sv is null)
                    Err("Subventure Name", $"Subventure '{svRaw}' was not found under customer '{client.Name}'.");
            }

            var contractRaw = BulkExcelHelper.Get(cells, "Contract Type");
            var matchedContract = serviceGroups.FirstOrDefault(g => string.Equals(g, contractRaw, StringComparison.OrdinalIgnoreCase))
                ?? (contractRaw.Equals("Scope", StringComparison.OrdinalIgnoreCase) || contractRaw.Equals("Resource", StringComparison.OrdinalIgnoreCase) ? contractRaw : null);
            if (string.IsNullOrWhiteSpace(contractRaw))
                Err("Contract Type", "Contract Type is required.");
            else if (matchedContract is null)
                Err("Contract Type", $"Invalid Contract Type '{contractRaw}'.");

            var allowedProjectTypes = GetAllowedProjectTypesForContract(matchedContract ?? contractRaw, projectTypeGroups);
            var projectTypeRaw = BulkExcelHelper.Get(cells, "Project Type");
            var matchedProjType = allowedProjectTypes.FirstOrDefault(pt => string.Equals(pt, projectTypeRaw, StringComparison.OrdinalIgnoreCase));
            if (string.IsNullOrWhiteSpace(projectTypeRaw))
                Err("Project Type", "Project Type is required.");
            else if (matchedProjType is null)
                Err("Project Type", $"Invalid Project Type '{projectTypeRaw}' for Contract Type '{matchedContract ?? contractRaw}'. Allowed: {string.Join(", ", allowedProjectTypes)}.");

            var emRaw = BulkExcelHelper.Get(cells, "Engagement Manager");
            var em = FindEmployee(emEmployees.Count > 0 ? emEmployees : employees, emRaw);
            if (string.IsNullOrWhiteSpace(emRaw))
            {
                Err("Engagement Manager", "Engagement Manager is required.");
            }
            else if (em is null)
            {
                var wrongRole = FindEmployee(employees, emRaw);
                Err("Engagement Manager", wrongRole is not null
                    ? $"Employee '{emRaw}' is not assigned an Engagement Manager designation."
                    : $"Engagement Manager '{emRaw}' not found.");
            }

            var salesRaw = BulkExcelHelper.Get(cells, "Sales Person");
            var salesEmp = FindEmployee(salesEmployees.Count > 0 ? salesEmployees : employees, salesRaw);
            if (string.IsNullOrWhiteSpace(salesRaw))
            {
                Err("Sales Person", "Sales Person is required.");
            }
            else if (salesEmp is null)
            {
                var wrongRole = FindEmployee(employees, salesRaw);
                Err("Sales Person", wrongRole is not null
                    ? $"Employee '{salesRaw}' is not assigned a Sales Manager / Sales designation."
                    : $"Sales Person '{salesRaw}' not found.");
            }

            var onboardingRaw = BulkExcelHelper.Get(cells, "Project Onboarding Date");
            var onboardingDate = BulkExcelHelper.ParseDate(onboardingRaw);
            if (string.IsNullOrWhiteSpace(onboardingRaw)) Err("Project Onboarding Date", "Project Onboarding Date is required.");
            else if (!onboardingDate.HasValue) Err("Project Onboarding Date", $"Invalid date '{onboardingRaw}'. Use DD-MM-YYYY or YYYY-MM-DD.");

            var currencyRaw = BulkExcelHelper.Get(cells, "Currency");
            var currency = string.IsNullOrWhiteSpace(currencyRaw) ? "INR" : currencyRaw.ToUpperInvariant();
            if (currency.Length is < 2 or > 10) Err("Currency", $"Invalid currency '{currency}'.");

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
            var pmEmp = string.IsNullOrWhiteSpace(pmRaw) ? null : FindEmployee(pmEmployees.Count > 0 ? pmEmployees : employees, pmRaw);
            if (!string.IsNullOrWhiteSpace(pmRaw) && pmEmp is null)
            {
                var wrongRole = FindEmployee(employees, pmRaw);
                Err("Project Manager", wrongRole is not null
                    ? $"Employee '{pmRaw}' is not assigned a Project Manager on-floor role."
                    : $"Project Manager '{pmRaw}' was not found.");
            }

            var spmRaw = BulkExcelHelper.Get(cells, "Senior Project Manager");
            var spmEmp = string.IsNullOrWhiteSpace(spmRaw) ? null : FindEmployee(spmEmployees.Count > 0 ? spmEmployees : employees, spmRaw);
            if (!string.IsNullOrWhiteSpace(spmRaw) && spmEmp is null)
            {
                var wrongRole = FindEmployee(employees, spmRaw);
                Err("Senior Project Manager", wrongRole is not null
                    ? $"Employee '{spmRaw}' is not assigned a Senior Project Manager (Sr. Manager) on-floor role."
                    : $"Senior Project Manager '{spmRaw}' was not found.");
            }

            if (pmEmp is not null && spmEmp is not null && pmEmp.Id == spmEmp.Id)
                Err("Senior Project Manager", "Senior Project Manager and Project Manager cannot be the same employee.");

            var tlRaw = BulkExcelHelper.Get(cells, "Team Lead");
            var tlEmp = string.IsNullOrWhiteSpace(tlRaw) ? null : FindEmployee(employees, tlRaw);
            if (!string.IsNullOrWhiteSpace(tlRaw) && tlEmp is null)
                Err("Team Lead", $"Team Lead '{tlRaw}' was not found.");

            var commentVal = NullIfEmpty(BulkExcelHelper.Get(cells, "Comment"));
            var explicitDescription = NullIfEmpty(BulkExcelHelper.Get(cells, "Description"));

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
                    Description: explicitDescription ?? commentVal,
                    Status: status,
                    Health: health,
                    BillingModel: NullIfEmpty(BulkExcelHelper.Get(cells, "Billing Model")),
                    PaymentTerms: NullIfEmpty(BulkExcelHelper.Get(cells, "Payment Terms")),
                    ProjectManager: pmEmp,
                    SeniorProjectManager: spmEmp,
                    TeamLeadId: tlEmp?.Id,
                    StartDate: startDate,
                    EndDate: endDate,
                    PoStatus: NullIfEmpty(BulkExcelHelper.Get(cells, "PO Status")),
                    PoNumber: NullIfEmpty(BulkExcelHelper.Get(cells, "PO Number")),
                    PoDate: poDate,
                    Budget: budget,
                    TaxPercent: tax ?? 18m,
                    SectionAComments: commentVal,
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

        var createdProjects = new List<(Project Project, ValidatedProjectRow Row)>();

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
                ProjectManagerId = row.ProjectManager?.Id,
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
            createdProjects.Add((project, row));
        }

        await db.SaveChangesAsync(ct);

        var teamAdded = false;
        foreach (var (project, row) in createdProjects)
        {
            var allocStart = project.StartDate ?? project.ProjectIssuedDate ?? DateOnly.FromDateTime(DateTime.UtcNow);
            var allocEnd = project.EndDate ?? allocStart;
            if (allocEnd < allocStart) allocEnd = allocStart;

            if (row.ProjectManager is not null)
            {
                db.ProjectTeamMembers.Add(new ProjectTeamMember
                {
                    ProjectId = project.Id,
                    EmployeeId = row.ProjectManager.Id,
                    DepartmentId = row.ProjectManager.DepartmentId,
                    SubDepartment = NullIfEmpty(row.ProjectManager.SubDepartment),
                    AllocationStartDate = allocStart,
                    AllocationEndDate = allocEnd,
                    Billability = "Billable",
                    IsTeamLead = false,
                    ResourceType = "Dedicated",
                    IsShadowTeam = false,
                    MemberRole = ProjectMemberRoles.ProjectManager,
                });
                teamAdded = true;
            }

            if (row.SeniorProjectManager is not null)
            {
                db.ProjectTeamMembers.Add(new ProjectTeamMember
                {
                    ProjectId = project.Id,
                    EmployeeId = row.SeniorProjectManager.Id,
                    DepartmentId = row.SeniorProjectManager.DepartmentId,
                    SubDepartment = NullIfEmpty(row.SeniorProjectManager.SubDepartment),
                    AllocationStartDate = allocStart,
                    AllocationEndDate = allocEnd,
                    Billability = "Billable",
                    IsTeamLead = false,
                    ResourceType = "Dedicated",
                    IsShadowTeam = false,
                    MemberRole = ProjectMemberRoles.SeniorProjectManager,
                });
                teamAdded = true;
            }
        }

        if (teamAdded)
            await db.SaveChangesAsync(ct);

        await tx.CommitAsync(ct);

        foreach (var (p, _) in createdProjects)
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
        "Subdepartment",
        "Service ID",
        "Service Name",
        "Description",
        "Quantity (Qnt)",
        "Resource Level",
        "Frequency",
        "Delivery Model",
        "Delivery Site",
        "Service Model",
        "Final Delivery Format",
        "Duration (Hours)",
        "Total Days",
        "Total Hours",
        "Tools",
        "WBS Start Date",
        "WBS End Date",
    ];

    private static readonly HashSet<string> WbsMandatoryHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Department",
        "Subdepartment",
        "Service Name",
        "Quantity (Qnt)",
        "Frequency",
        "Delivery Model",
        "Final Delivery Format",
    };

    private static readonly string[] WbsFrequencies = ["Once", "Half yearly", "Yearly"];
    private static readonly string[] WbsServiceModels = ["Initial Test", "Initial + 1 Re-Test", "Initial + 2 Re-Tests", "Initial + 3 Re-Tests"];
    private static readonly string[] WbsDeliveryModels = ["Offsite", "Onsite", "Hybrid"];
    private static readonly string[] WbsDeliveryFormats = ["PDF", "Excel", "Squad 1", "Other Toolbase"];
    private static readonly string[] WbsResourceLevels = ["L1", "L2", "Senior"];

    public async Task<byte[]> BuildWbsSampleAsync(string? contractType, string? projectType, Guid? projectId = null, CancellationToken ct = default)
    {
        if (projectId.HasValue && (string.IsNullOrWhiteSpace(contractType) || string.IsNullOrWhiteSpace(projectType)))
        {
            var projInfo = await db.Projects.AsNoTracking()
                .Where(p => p.Id == projectId.Value)
                .Select(p => new { p.ContractType, p.ProjectType })
                .FirstOrDefaultAsync(ct);
            if (projInfo is not null)
            {
                contractType = string.IsNullOrWhiteSpace(contractType) ? projInfo.ContractType : contractType;
                projectType = string.IsNullOrWhiteSpace(projectType) ? projInfo.ProjectType : projectType;
            }
        }

        var existingTaskIds = projectId.HasValue
            ? await db.ProjectServices.AsNoTracking()
                .Where(s => s.ProjectId == projectId.Value && s.DeletedAtUtc == null && s.ChangeStatus != "Deleted" && s.TaskId != null)
                .Select(s => s.TaskId!)
                .ToListAsync(ct)
            : [];
        var existingWbsOffset = GetMaxWbsSequenceNumber(existingTaskIds);

        var catalogs = await db.ServiceCatalogs.AsNoTracking()
            .Include(c => c.SubDepartment!)
                .ThenInclude(sd => sd.Department!)
                    .ThenInclude(d => d.Group)
            .Where(c => c.IsActive && c.SubDepartment != null && c.SubDepartment.IsActive && c.SubDepartment.Department != null && c.SubDepartment.Department.IsActive)
            .OrderBy(c => c.SubDepartment!.Department!.SortOrder).ThenBy(c => c.SubDepartment!.Department!.Name)
            .ThenBy(c => c.SubDepartment!.SortOrder).ThenBy(c => c.SubDepartment!.Name)
            .ThenBy(c => c.SortOrder).ThenBy(c => c.Name)
            .ToListAsync(ct);

        if (!string.IsNullOrWhiteSpace(contractType))
        {
            catalogs = catalogs
                .Where(c => MatchesContractGroup(c.SubDepartment?.Department?.Group, contractType))
                .ToList();
        }

        var departments = catalogs
            .Select(c => c.SubDepartment!.Department!.Name)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(n => n)
            .ToList();

        var subDeptsByDept = catalogs
            .GroupBy(c => c.SubDepartment!.Department!.Name, StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g.Key)
            .Select(g => (
                ParentValue: g.First().SubDepartment!.Department!.Name,
                ChildValues: (IReadOnlyList<string>)g.Select(c => c.SubDepartment!.Name)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(n => n)
                    .ToList()))
            .ToList();

        var servicesBySubDept = catalogs
            .GroupBy(c => c.SubDepartment!.Name, StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g.Key)
            .Select(g => (
                ParentValue: g.First().SubDepartment!.Name,
                ChildValues: (IReadOnlyList<string>)g.Select(c => c.Name)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(n => n)
                    .ToList()))
            .ToList();

        var workLocationSites = await db.WorkLocations.AsNoTracking()
            .Where(w => w.IsActive && w.DeletedAtUtc == null)
            .OrderBy(w => w.SortOrder).ThenBy(w => w.Name)
            .Select(w => w.Name)
            .ToListAsync(ct);
        var onsiteSites = workLocationSites
            .Where(n => !string.Equals(n, "Onsite", StringComparison.OrdinalIgnoreCase))
            .Prepend("Client Site")
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var deliverySiteCascades = new List<(string ParentValue, IReadOnlyList<string> ChildValues)>
        {
            ("Offsite", ["NA"]),
            ("Hybrid", ["NA"]),
            ("Onsite", onsiteSites),
        };

        var isResourceCt = IsResourceContract(contractType);
        var isAdHoc = string.Equals(projectType?.Trim(), "Short term (Ad-hoc)", StringComparison.OrdinalIgnoreCase);

        var frequencyOptions = isAdHoc
            ? (IReadOnlyList<string>)["Once"]
            : isResourceCt
                ? ["Once", "Half yearly", "Yearly", "NA"]
                : WbsFrequencies;

        var serviceModelOptions = isResourceCt
            ? (IReadOnlyList<string>)["NA"]
            : WbsServiceModels;

        var wbsMandatory = new HashSet<string>(WbsMandatoryHeaders, StringComparer.OrdinalIgnoreCase);
        if (isResourceCt)
            wbsMandatory.Add("Resource Level");

        var firstCat = catalogs.FirstOrDefault();
        var defaultDurationDays = Math.Max(1, firstCat?.DefaultDurationDays ?? 5);
        var defaultDurationHours = defaultDurationDays * 8;
        var nextWeekday = SnapToNextWorkingDay(DateOnly.FromDateTime(DateTime.UtcNow));
        var sampleEnd = AddWorkingDays(nextWeekday, defaultDurationDays);
        var firstServiceId = $"WBS-{(existingWbsOffset + 1):D2}";

        var example = new[]
        {
            firstCat?.SubDepartment?.Department?.Name ?? "",
            firstCat?.SubDepartment?.Name ?? "",
            firstServiceId,
            firstCat?.Name ?? "",
            "Standard engagement scope",
            "1",
            isResourceCt ? "L1" : "",
            "Once",
            "Offsite",
            "NA",
            isResourceCt ? "NA" : "Initial Test",
            "PDF",
            defaultDurationHours.ToString(),
            defaultDurationDays.ToString(),
            defaultDurationHours.ToString(),
            firstCat?.DefaultTools ?? "",
            nextWeekday.ToString("dd-MM-yyyy"),
            sampleEnd.ToString("dd-MM-yyyy"),
        };

        var dropdowns = new List<(string ColumnHeader, string LookupHeader, IReadOnlyList<string> Values)>
        {
            ("Department", "Departments", departments),
            ("Resource Level", "ResourceLevels", WbsResourceLevels),
            ("Frequency", "Frequencies", frequencyOptions),
            ("Delivery Model", "DeliveryModels", WbsDeliveryModels),
            ("Service Model", "ServiceModels", serviceModelOptions),
            ("Final Delivery Format", "DeliveryFormats", WbsDeliveryFormats),
        };

        var cascadingDropdowns = new List<CascadingDropdown>();
        if (subDeptsByDept.Count > 0)
        {
            cascadingDropdowns.Add(new CascadingDropdown(
                ParentColumnHeader: "Department",
                ChildColumnHeader: "Subdepartment",
                LookupPrefix: "SubDept_",
                Groups: subDeptsByDept,
                ErrorTitle: "Invalid Subdepartment",
                ErrorMessage: "Select a Department first. Subdepartment must belong to that Department.",
                InputMessage: "Choose Department first. Only Subdepartments for that Department appear here."));
        }
        if (servicesBySubDept.Count > 0)
        {
            cascadingDropdowns.Add(new CascadingDropdown(
                ParentColumnHeader: "Subdepartment",
                ChildColumnHeader: "Service Name",
                LookupPrefix: "Svc_",
                Groups: servicesBySubDept,
                ErrorTitle: "Invalid Service Name",
                ErrorMessage: "Select a Subdepartment first. Service Name must belong to that Subdepartment.",
                InputMessage: "Choose Subdepartment first. Only Services for that Subdepartment appear here."));
        }
        cascadingDropdowns.Add(new CascadingDropdown(
            ParentColumnHeader: "Delivery Model",
            ChildColumnHeader: "Delivery Site",
            LookupPrefix: "DelSite_",
            Groups: deliverySiteCascades,
            ErrorTitle: "Delivery Site",
            ErrorMessage: "For Offsite or Hybrid select NA; for Onsite select or enter the client site.",
            InputMessage: "Offsite/Hybrid -> NA; Onsite -> select a location or enter Client Site.",
            AllowCustomValue: true));

        var distinctCatalogDefaults = catalogs
            .GroupBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .ToList();

        var instructions = new List<(string Field, string Required, string Rule)>
        {
            ("Department *", "Mandatory", $"Must belong to the {(string.IsNullOrWhiteSpace(contractType) ? "selected Contract Type" : contractType)} service group."),
            ("Subdepartment *", "Mandatory", "Dependent on Department (and Contract Type group)."),
            ("Service ID", "Auto-Generated", "Auto-generated in WBS-01, WBS-02 format following existing project sequence."),
            ("Service Name *", "Mandatory", "Dependent on Subdepartment under Project Masters."),
            ("Description", "Optional", "Optional service deliverables description."),
            ("Quantity (Qnt) *", "Mandatory", "Integer >= 1."),
            ("Resource Level", isResourceCt ? "Mandatory (Resource)" : "Optional (Scope)", "Allowed values ONLY: L1, L2, or Senior. For Qty > 1, enter distribution like 'L1=2, Senior=1' summing to Qty (or pick a single level to apply to Qty)."),
            ("Frequency *", "Mandatory", isAdHoc ? "Once (Short term Ad-hoc)." : "Once, Half yearly, Yearly (or NA for Resource)."),
            ("Delivery Model *", "Mandatory", "Offsite, Onsite, or Hybrid."),
            ("Delivery Site", "Dependent on Delivery Model", "Required client/office site when Delivery Model is Onsite; NA (or blank) when Offsite or Hybrid."),
            ("Service Model", isResourceCt ? "Auto: NA" : "Scope Models", isResourceCt ? "Locked to NA for Resource Contract Type." : "Scope only: Initial Test, Initial + 1 Re-Test, Initial + 2 Re-Tests, Initial + 3 Re-Tests."),
            ("Final Delivery Format *", "Mandatory", "PDF, Excel, Squad 1, or Other Toolbase."),
            ("Duration (Hours)", "Auto / Editable", "Working hours for 1 unit (auto-filled as Catalog Default Days x 8)."),
            ("Total Days / Total Hours", "Auto-Calculated", "Total Days = Qty x (Duration Hours / 8); Total Hours = Qty x Duration Hours."),
            ("Tools", "Auto / Editable", "Required tools (auto-filled from Service Catalog defaults if blank)."),
            ("WBS Start Date", "Auto-Filled", "Auto-filled to next working day (Mon-Fri) if blank; weekends are not allowed."),
            ("WBS End Date", "Auto-Filled", "Auto-filled from Start Date, Frequency & Duration Hours if blank; must be weekday >= Start Date."),
        };

        return BulkExcelHelper.BuildTemplateWorkbook(
            "WBS Services",
            WbsHeaders,
            wbsMandatory,
            example,
            dropdowns,
            instructions,
            cascadingDropdowns,
            configureWorkbook: (sheet, lookups, startLookupCol) =>
            {
                var svcNameCol = startLookupCol;
                var svcHoursCol = startLookupCol + 1;
                var svcToolsCol = startLookupCol + 2;
                var defaultDateCol = startLookupCol + 3;

                lookups.Cell(1, svcNameCol).Value = "DefaultSvcName";
                lookups.Cell(1, svcHoursCol).Value = "DefaultDurationHours";
                lookups.Cell(1, svcToolsCol).Value = "DefaultTools";
                lookups.Cell(1, defaultDateCol).Value = "DefaultWbsStartDate";

                for (var i = 0; i < distinctCatalogDefaults.Count; i++)
                {
                    var cat = distinctCatalogDefaults[i];
                    var lr = i + 2;
                    lookups.Cell(lr, svcNameCol).Value = cat.Name;
                    lookups.Cell(lr, svcHoursCol).Value = Math.Max(1, cat.DefaultDurationDays ?? 5) * 8;
                    lookups.Cell(lr, svcToolsCol).Value = cat.DefaultTools ?? string.Empty;
                }

                var startDateCell = lookups.Cell(2, defaultDateCol);
                startDateCell.Value = nextWeekday.ToDateTime(TimeOnly.MinValue);
                startDateCell.Style.DateFormat.Format = "dd-mm-yyyy";

                var svcNameLetter = XLHelper.GetColumnLetterFromNumber(svcNameCol);
                var svcToolsLetter = XLHelper.GetColumnLetterFromNumber(svcToolsCol);
                var defaultDateLetter = XLHelper.GetColumnLetterFromNumber(defaultDateCol);
                var lastMetaRow = Math.Max(2, distinctCatalogDefaults.Count + 1);
                var metaRange = $"Lookups!${svcNameLetter}$2:${svcToolsLetter}${lastMetaRow}";

                // Columns: 3=Service ID, 4=Service Name, 6=Qty, 8=Frequency, 11=Service Model,
                // 13=Duration(Hours), 14=Total Days, 15=Total Hours, 16=Tools, 17=WBS Start Date, 18=WBS End Date
                sheet.Column(17).Style.DateFormat.Format = "dd-mm-yyyy";
                sheet.Column(18).Style.DateFormat.Format = "dd-mm-yyyy";

                for (var r = 2; r <= BulkExcelHelper.MaxRows + 1; r++)
                {
                    sheet.Cell(r, 3).FormulaA1 = $"IF(D{r}=\"\",\"\",\"WBS-\"&TEXT(ROW()-1+{existingWbsOffset},\"00\"))";
                    if (isResourceCt)
                    {
                        sheet.Cell(r, 11).FormulaA1 = $"IF(D{r}=\"\",\"\",\"NA\")";
                    }
                    sheet.Cell(r, 13).FormulaA1 = $"IF(D{r}=\"\",\"\",IFERROR(VLOOKUP(D{r},{metaRange},2,FALSE),40))";
                    sheet.Cell(r, 14).FormulaA1 = $"IF(OR(D{r}=\"\",F{r}=\"\",M{r}=\"\"),\"\",F{r}*ROUNDUP(M{r}/8,0))";
                    sheet.Cell(r, 15).FormulaA1 = $"IF(OR(D{r}=\"\",F{r}=\"\",M{r}=\"\"),\"\",F{r}*M{r})";
                    sheet.Cell(r, 16).FormulaA1 = $"IF(D{r}=\"\",\"\",IFERROR(VLOOKUP(D{r},{metaRange},3,FALSE),\"\"))";
                    sheet.Cell(r, 17).FormulaA1 = $"IF(D{r}=\"\",\"\",Lookups!${defaultDateLetter}$2)";
                    sheet.Cell(r, 18).FormulaA1 =
                        $"IF(OR(D{r}=\"\",Q{r}=\"\",M{r}=\"\"),\"\"," +
                        $"IF(H{r}=\"Half yearly\",IF(WEEKDAY(EDATE(Q{r},6),2)>5,EDATE(Q{r},6)-(WEEKDAY(EDATE(Q{r},6),2)-5),EDATE(Q{r},6))," +
                        $"IF(H{r}=\"Yearly\",IF(WEEKDAY(EDATE(Q{r},12),2)>5,EDATE(Q{r},12)-(WEEKDAY(EDATE(Q{r},12),2)-5),EDATE(Q{r},12))," +
                        $"WORKDAY(Q{r},MAX(0,ROUNDUP(M{r}/8,0)-1)))))";
                }
            });
    }

    public async Task<WbsBulkValidationResult> ValidateWbsRowsAsync(
        Stream stream,
        string? contractType,
        string? projectType,
        IReadOnlyCollection<string>? existingTaskIds = null,
        CancellationToken ct = default)
    {
        using var workbook = new XLWorkbook(stream);
        var sheet = workbook.Worksheets.FirstOrDefault()
            ?? throw new BadRequestException("The Excel workbook does not contain any worksheet.");

        var headerMap = BulkExcelHelper.ReadHeaders(sheet);
        BulkExcelHelper.AddAliases(headerMap,
            ("Sub-Department", "Subdepartment"),
            ("Sub Department", "Subdepartment"),
            ("Service Code", "Service ID"),
            ("Task ID", "Service ID"),
            ("Qty", "Quantity (Qnt)"),
            ("Quantity", "Quantity (Qnt)"),
            ("Qnt", "Quantity (Qnt)"),
            ("Location", "Delivery Model"),
            ("Location Type", "Delivery Model"),
            ("Site", "Delivery Site"),
            ("Delivery Format", "Final Delivery Format"),
            ("Duration (Hrs)", "Duration (Hours)"),
            ("Duration Hours", "Duration (Hours)"),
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

        var departmentsAll = await db.ServiceDepartments.AsNoTracking()
            .Include(d => d.Group)
            .Where(d => d.IsActive)
            .ToListAsync(ct);

        var isResourceCt = IsResourceContract(contractType);
        var isScopeCt = IsScopeContract(contractType);
        var isAdHoc = string.Equals(projectType?.Trim(), "Short term (Ad-hoc)", StringComparison.OrdinalIgnoreCase);

        var takenTaskIds = new HashSet<string>(
            (existingTaskIds ?? []).Where(id => !string.IsNullOrWhiteSpace(id)).Select(id => id.Trim()),
            StringComparer.OrdinalIgnoreCase);
        var nextWbsSeq = GetMaxWbsSequenceNumber(takenTaskIds) + 1;

        var validatedServices = new List<ValidatedWbsServiceRowDto>();
        var errors = new List<BulkRowError>();
        var defaultWorkingStart = SnapToNextWorkingDay(DateOnly.FromDateTime(DateTime.UtcNow));

        foreach (var (rowNum, cells) in rawRows)
        {
            var deptRaw = BulkExcelHelper.Get(cells, "Department");
            var subDeptRaw = BulkExcelHelper.Get(cells, "Subdepartment");
            var taskIdRaw = BulkExcelHelper.Get(cells, "Service ID");
            var serviceNameRaw = BulkExcelHelper.Get(cells, "Service Name");
            var recordLabel = !string.IsNullOrWhiteSpace(serviceNameRaw) ? serviceNameRaw : $"Row {rowNum}";

            void Err(string field, string msg) => errors.Add(new BulkRowError(rowNum, recordLabel, field, msg));

            if (string.IsNullOrWhiteSpace(deptRaw)) Err("Department", "Department is required.");
            if (string.IsNullOrWhiteSpace(subDeptRaw)) Err("Subdepartment", "Subdepartment is required.");
            if (string.IsNullOrWhiteSpace(serviceNameRaw) && string.IsNullOrWhiteSpace(taskIdRaw))
                Err("Service Name", "Service Name is required.");

            // Strictly enforce Contract Type -> Department -> Subdepartment -> Service Name hierarchy
            var catalogMatches = catalogs.AsEnumerable();
            if (!string.IsNullOrWhiteSpace(contractType))
            {
                catalogMatches = catalogMatches.Where(c => MatchesContractGroup(c.SubDepartment?.Department?.Group, contractType));
                if (!string.IsNullOrWhiteSpace(deptRaw))
                {
                    var matchingDept = departmentsAll.FirstOrDefault(d => string.Equals(d.Name, deptRaw, StringComparison.OrdinalIgnoreCase));
                    if (matchingDept is not null && !MatchesContractGroup(matchingDept.Group, contractType))
                    {
                        Err("Department", $"Department '{deptRaw}' belongs to '{matchingDept.Group?.Name}', not '{contractType}'.");
                    }
                }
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

            var matchedList = catalogMatches.ToList();
            var catalog = (!string.IsNullOrWhiteSpace(serviceNameRaw)
                    ? matchedList.FirstOrDefault(c => string.Equals(c.Name, serviceNameRaw, StringComparison.OrdinalIgnoreCase))
                    : null)
                ?? (!string.IsNullOrWhiteSpace(taskIdRaw) && !taskIdRaw.StartsWith("WBS-", StringComparison.OrdinalIgnoreCase)
                    ? matchedList.FirstOrDefault(c => string.Equals(c.Code, taskIdRaw, StringComparison.OrdinalIgnoreCase))
                    : null);

            if (catalog is null && (!string.IsNullOrWhiteSpace(deptRaw) || !string.IsNullOrWhiteSpace(serviceNameRaw)))
            {
                Err("Service Name", $"Service '{serviceNameRaw}' under '{deptRaw} -> {subDeptRaw}' was not found in Project Masters{(string.IsNullOrWhiteSpace(contractType) ? "" : $" for Contract Type '{contractType}'")}.");
            }

            var isResourceDeptRow = isResourceCt
                || (!isScopeCt && (MatchesContractGroup(catalog?.SubDepartment?.Department?.Group, "Resource") || IsResourceDept(deptRaw)));

            var qtyRaw = BulkExcelHelper.Get(cells, "Quantity (Qnt)");
            var qty = BulkExcelHelper.ParseInt(qtyRaw);
            if (string.IsNullOrWhiteSpace(qtyRaw) || !qty.HasValue || qty.Value < 1)
                Err("Quantity (Qnt)", "Quantity (Qnt) must be an integer >= 1.");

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
            else if (isAdHoc && !string.Equals(matchedFreq, "Once", StringComparison.OrdinalIgnoreCase))
                Err("Frequency", "Frequency must be 'Once' for Short term (Ad-hoc) projects.");

            var deliveryModelRaw = BulkExcelHelper.Get(cells, "Delivery Model");
            var matchedDeliveryModel = WbsDeliveryModels.FirstOrDefault(m => string.Equals(m, deliveryModelRaw, StringComparison.OrdinalIgnoreCase));
            if (string.IsNullOrWhiteSpace(deliveryModelRaw))
                Err("Delivery Model", "Delivery Model is required.");
            else if (matchedDeliveryModel is null)
                Err("Delivery Model", $"Invalid Delivery Model '{deliveryModelRaw}'. Allowed: {string.Join(", ", WbsDeliveryModels)}.");

            var deliverySiteRaw = BulkExcelHelper.Get(cells, "Delivery Site");
            var isDeliverySiteNa = string.IsNullOrWhiteSpace(deliverySiteRaw)
                || string.Equals(deliverySiteRaw, "NA", StringComparison.OrdinalIgnoreCase)
                || deliverySiteRaw is "-" or "—";
            if (string.Equals(matchedDeliveryModel, "Onsite", StringComparison.OrdinalIgnoreCase))
            {
                if (isDeliverySiteNa)
                    Err("Delivery Site", "Delivery Site is required when Delivery Model is Onsite.");
            }
            else if (matchedDeliveryModel is not null && !isDeliverySiteNa)
            {
                Err("Delivery Site", $"Delivery Site must be blank or 'NA' when Delivery Model is {matchedDeliveryModel}.");
            }

            var serviceModelRaw = BulkExcelHelper.Get(cells, "Service Model");
            string? matchedServiceModel;
            if (isResourceDeptRow)
            {
                if (!string.IsNullOrWhiteSpace(serviceModelRaw) && !string.Equals(serviceModelRaw, "NA", StringComparison.OrdinalIgnoreCase))
                    Err("Service Model", "Service Model must be 'NA' for Resource Contract Type.");
                matchedServiceModel = "NA";
            }
            else
            {
                matchedServiceModel = NormalizeScopeServiceModel(serviceModelRaw);
                if (string.Equals(serviceModelRaw, "NA", StringComparison.OrdinalIgnoreCase))
                    Err("Service Model", $"Service Model cannot be 'NA' for Scope Contract Type. Allowed: {string.Join(", ", WbsServiceModels)}.");
                else if (isAdHoc && string.IsNullOrWhiteSpace(serviceModelRaw))
                    Err("Service Model", "Service Model is required for Short term (Ad-hoc) Scope projects.");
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

            // Dates & Duration resolution (auto-fills Start/End/DurationHours when omitted)
            var startRaw = BulkExcelHelper.Get(cells, "WBS Start Date");
            var startDate = BulkExcelHelper.ParseDate(startRaw);
            if (!string.IsNullOrWhiteSpace(startRaw))
            {
                if (!startDate.HasValue)
                    Err("WBS Start Date", $"Invalid WBS Start Date '{startRaw}'. Use DD-MM-YYYY or YYYY-MM-DD.");
                else if (IsWeekend(startDate.Value))
                    Err("WBS Start Date", "WBS Start Date cannot be on a Saturday or Sunday.");
            }
            else
            {
                startDate = defaultWorkingStart;
            }

            var durationHoursRaw = BulkExcelHelper.Get(cells, "Duration (Hours)");
            var durationDaysRaw = BulkExcelHelper.Get(cells, "Duration (Days)");
            int? parsedDurationHours = null;
            int? parsedDurationDays = null;

            if (!string.IsNullOrWhiteSpace(durationHoursRaw))
            {
                var h = BulkExcelHelper.ParseInt(durationHoursRaw);
                if (!h.HasValue || h.Value <= 0)
                    Err("Duration (Hours)", "Duration (Hours) must be a positive integer > 0.");
                else
                {
                    parsedDurationHours = h.Value;
                    parsedDurationDays = Math.Max(1, (int)Math.Ceiling(h.Value / 8.0m));
                }
            }
            else if (!string.IsNullOrWhiteSpace(durationDaysRaw))
            {
                var d = BulkExcelHelper.ParseInt(durationDaysRaw);
                if (!d.HasValue || d.Value <= 0)
                    Err("Duration (Days)", "Duration (Days) must be a positive integer > 0.");
                else
                {
                    parsedDurationDays = d.Value;
                    parsedDurationHours = d.Value * 8;
                }
            }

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

            var durationDays = parsedDurationDays
                ?? (startDate.HasValue && endDate.HasValue && endDate.Value >= startDate.Value
                    ? CountWorkingDays(startDate.Value, endDate.Value)
                    : catalog?.DefaultDurationDays ?? 5);
            if (durationDays <= 0) durationDays = Math.Max(1, catalog?.DefaultDurationDays ?? 5);

            var durationHours = parsedDurationHours ?? (durationDays * 8);

            if (string.IsNullOrWhiteSpace(endRaw) && startDate.HasValue)
            {
                endDate = matchedFreq switch
                {
                    "Half yearly" => AddCalendarMonthsWorking(startDate.Value, 6),
                    "Yearly" => AddCalendarMonthsWorking(startDate.Value, 12),
                    _ => AddWorkingDays(startDate.Value, durationDays),
                };
            }

            var unitPriceRaw = BulkExcelHelper.Get(cells, "Unit Price");
            var unitPrice = !string.IsNullOrWhiteSpace(unitPriceRaw)
                ? BulkExcelHelper.ParseDecimal(unitPriceRaw)
                : (catalog?.DefaultUnitPrice ?? 0m);
            if (!unitPrice.HasValue || unitPrice.Value < 0)
                Err("Unit Price", "Unit Price must be a non-negative number.");

            if (catalog is not null && qty.HasValue && qty.Value >= 1 && startDate.HasValue && endDate.HasValue)
            {
                while (takenTaskIds.Contains($"WBS-{nextWbsSeq:D2}"))
                    nextWbsSeq++;
                var generatedWbsTaskId = $"WBS-{nextWbsSeq:D2}";
                takenTaskIds.Add(generatedWbsTaskId);
                nextWbsSeq++;

                var qVal = qty.Value;
                var tDays = qVal * durationDays;
                var tHrs = qVal * durationHours;
                var uPrice = unitPrice ?? 0m;

                validatedServices.Add(new ValidatedWbsServiceRowDto(
                    ServiceCatalogId: catalog.Id,
                    TaskId: generatedWbsTaskId,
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
                    DeliverySite: string.Equals(matchedDeliveryModel, "Onsite", StringComparison.OrdinalIgnoreCase) ? deliverySiteRaw : null,
                    FinalDeliveryFormat: matchedFormat ?? "PDF",
                    Tools: tools,
                    StartDate: startDate.Value,
                    EndDate: endDate.Value,
                    DurationDays: durationDays,
                    DurationHours: durationHours,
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

        var existingTaskIds = await db.ProjectServices.AsNoTracking()
            .Where(s => s.ProjectId == projectId && s.DeletedAtUtc == null && s.ChangeStatus != "Deleted" && s.TaskId != null)
            .Select(s => s.TaskId!)
            .ToListAsync(ct);

        var validation = await ValidateWbsRowsAsync(stream, project.ContractType, project.ProjectType, existingTaskIds, ct);
        if (validation.Summary.Errors.Count > 0)
            return validation.Summary;

        var existingMaxSort = await db.ProjectServices
            .Where(s => s.ProjectId == projectId)
            .MaxAsync(s => (int?)s.SortOrder, ct) ?? 0;

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        if (string.Equals(project.WbsStatus, "draft", StringComparison.OrdinalIgnoreCase))
        {
            project.WbsStatus = "assigned";
            project.WbsSubStatus = "WBS Assigned";
            await db.SaveChangesAsync(ct);
        }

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
                    ServiceAbbreviation: row.ServiceAbbreviation,
                    DurationHours: row.DurationHours),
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

    private static bool IsScopeContract(string? ct) =>
        !string.IsNullOrWhiteSpace(ct) && ct.Trim().StartsWith("scope", StringComparison.OrdinalIgnoreCase);

    private static bool MatchesContractGroup(MstServiceGroup? group, string? contractType)
    {
        if (group is null || string.IsNullOrWhiteSpace(contractType)) return true;
        if (IsResourceContract(contractType))
            return string.Equals(group.Code, "RESOURCE", StringComparison.OrdinalIgnoreCase) || IsResourceContract(group.Name);
        if (IsScopeContract(contractType))
            return string.Equals(group.Code, "SCOPE", StringComparison.OrdinalIgnoreCase) || IsScopeContract(group.Name);
        return string.Equals(group.Name, contractType.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    internal static string? NormalizeScopeServiceModel(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var direct = WbsServiceModels.FirstOrDefault(m => string.Equals(m, raw.Trim(), StringComparison.OrdinalIgnoreCase));
        if (direct is not null) return direct;
        return raw.Trim().ToLowerInvariant() switch
        {
            "initial + 1 re-tests" => "Initial + 1 Re-Test",
            "initial + 2 re-test" => "Initial + 2 Re-Tests",
            "initial + 3 re-test" => "Initial + 3 Re-Tests",
            _ => null,
        };
    }

    internal static int GetMaxWbsSequenceNumber(IEnumerable<string> taskIds)
    {
        var max = 0;
        foreach (var id in taskIds)
        {
            var match = Regex.Match(id ?? string.Empty, @"^WBS-(\d+)$", RegexOptions.IgnoreCase);
            if (match.Success && int.TryParse(match.Groups[1].Value, out var n) && n > max)
                max = n;
        }
        return max;
    }

    private static int CountWorkingDays(DateOnly start, DateOnly end)
    {
        if (end < start) return 0;
        var count = 0;
        var d = start;
        while (d <= end)
        {
            if (!IsWeekend(d)) count++;
            d = d.AddDays(1);
        }
        return count;
    }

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

    private async Task<List<Employee>> LoadActiveEmployeesWithRolesAsync(CancellationToken ct) =>
        await db.Employees.AsNoTracking()
            .Include(e => e.Designation)
                .ThenInclude(d => d!.DefaultRole)
            .Where(e => e.DeletedAtUtc == null && (e.Status == null || e.Status == "Active"))
            .OrderBy(e => e.FirstName).ThenBy(e => e.LastName)
            .ToListAsync(ct);

    private async Task<Dictionary<Guid, string>> LoadRbacRolesByDesignationAsync(CancellationToken ct)
    {
        var maps = await db.OrgRoleMaps.AsNoTracking()
            .Include(m => m.RbacRole)
            .Where(m => m.DeletedAtUtc == null && m.RbacRole != null)
            .Select(m => new { m.DesignationId, RoleName = m.RbacRole!.Name })
            .ToListAsync(ct);

        var dict = new Dictionary<Guid, string>();
        foreach (var item in maps)
            dict.TryAdd(item.DesignationId, item.RoleName);
        return dict;
    }

    private async Task<Dictionary<Guid, string>> LoadOnFloorRolesByDesignationAsync(CancellationToken ct)
    {
        var floors = await db.OnFloorRoles.AsNoTracking()
            .Where(r => r.DeletedAtUtc == null)
            .OrderBy(r => r.CreatedAtUtc)
            .Select(r => new { r.DesignationId, r.Name })
            .ToListAsync(ct);

        var dict = new Dictionary<Guid, string>();
        foreach (var item in floors)
            dict.TryAdd(item.DesignationId, item.Name);
        return dict;
    }

    private static string FormatEmployeeName(Employee e) => $"{e.FirstName} {e.LastName}".Trim();

    private static string NormalizeDesignation(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        var collapsed = Regex.Replace(value.Trim(), @"\s+", " ");
        return Regex.Replace(collapsed, @"\s*-\s*", " - ").ToLowerInvariant();
    }

    private static string NormalizeOnFloorRoleName(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        var collapsed = Regex.Replace(value.Trim(), @"\s+", " ");
        return Regex.Replace(collapsed, @"\s+\([^)]+\)\s*$", "").Trim().ToLowerInvariant();
    }

    private static bool IsEngagementManager(Employee employee, IReadOnlyDictionary<Guid, string> rbacByDesignation)
    {
        if (employee.Designation is null) return false;
        var normalized = NormalizeDesignation(employee.Designation.Name);
        if (normalized is
            "delivery account manager - i" or
            "delivery account manager - ii" or
            "senior delivery account manager - i" or
            "senior delivery account manager - ii" or
            "engagement manager")
        {
            return true;
        }

        var roleName = rbacByDesignation.TryGetValue(employee.Designation.Id, out var mapped)
            ? mapped
            : employee.Designation.DefaultRole?.Name;
        return string.Equals(roleName?.Trim(), "EngagementManager", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsSalesPerson(Employee employee, IReadOnlyDictionary<Guid, string> rbacByDesignation)
    {
        if (employee.Designation is null) return false;
        var normalized = NormalizeDesignation(employee.Designation.Name);
        if (normalized is
            "business development associate - i" or
            "customer success representative - ii" or
            "sales manager")
        {
            return true;
        }

        var roleName = rbacByDesignation.TryGetValue(employee.Designation.Id, out var mapped)
            ? mapped
            : employee.Designation.DefaultRole?.Name;
        return string.Equals(roleName?.Trim(), "Sales Manager", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsProjectManager(Employee employee, IReadOnlyDictionary<Guid, string> floorByDesignation)
    {
        if (!employee.DesignationId.HasValue) return false;
        if (!floorByDesignation.TryGetValue(employee.DesignationId.Value, out var floorName)) return false;
        var normalized = NormalizeOnFloorRoleName(floorName);
        return normalized is "manager" or "project manager";
    }

    private static bool IsSeniorProjectManager(Employee employee, IReadOnlyDictionary<Guid, string> floorByDesignation)
    {
        if (!employee.DesignationId.HasValue) return false;
        if (!floorByDesignation.TryGetValue(employee.DesignationId.Value, out var floorName)) return false;
        var normalized = NormalizeOnFloorRoleName(floorName);
        return normalized is "sr. manager" or "senior manager" or "senior project manager";
    }

    internal static IReadOnlyList<(string ParentValue, IReadOnlyList<string> ChildValues)> BuildSubVentureCascadeGroups(
        IReadOnlyList<Client> clients)
    {
        var result = new List<(string ParentValue, IReadOnlyList<string> ChildValues)>();
        foreach (var group in clients
            .Where(c => !string.IsNullOrWhiteSpace(c.Name))
            .GroupBy(c => c.Name.Trim(), StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
        {
            var subVentures = group
                .SelectMany(c => c.SubVentures.Where(s => s.DeletedAtUtc == null))
                .Select(s => s.Name.Trim())
                .Where(n => n.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (subVentures.Count > 0)
                result.Add((group.Key, subVentures));
        }

        return result;
    }

    internal static IReadOnlyList<CascadingDropdown>? BuildProjectTemplateCascadingDropdowns(
        IReadOnlyList<(string ParentValue, IReadOnlyList<string> ChildValues)> subVentureGroups,
        IReadOnlyList<(string ParentValue, IReadOnlyList<string> ChildValues)> projectTypeGroups)
    {
        var list = new List<CascadingDropdown>();
        if (subVentureGroups.Count > 0)
        {
            list.Add(new CascadingDropdown(
                ParentColumnHeader: "Customer Name",
                ChildColumnHeader: "Subventure Name",
                LookupPrefix: "SubVent_",
                Groups: subVentureGroups,
                ErrorTitle: "Invalid Subventure Name",
                ErrorMessage: "Select Customer Name first. Subventure Name must belong to the chosen Customer.",
                InputMessage: "Choose Customer Name in this row first. Only sub-ventures under that Customer appear in this list."));
        }

        if (projectTypeGroups.Count > 0)
        {
            list.Add(new CascadingDropdown(
                ParentColumnHeader: "Contract Type",
                ChildColumnHeader: "Project Type",
                LookupPrefix: "ProjType_",
                Groups: projectTypeGroups,
                ErrorTitle: "Invalid Project Type",
                ErrorMessage: "Select Contract Type first. Project Type must belong to the chosen Contract Type.",
                InputMessage: "Choose Contract Type in this row first. Allowed Project Types depend on Contract Type."));
        }

        return list.Count > 0 ? list : null;
    }

    internal static IReadOnlyList<(string ParentValue, IReadOnlyList<string> ChildValues)> BuildProjectTypeCascadeGroups(
        IReadOnlyList<string> contractTypes,
        IReadOnlyList<Catalogs.Models.MstScreenOption> screenOptions)
    {
        var result = new List<(string ParentValue, IReadOnlyList<string> ChildValues)>();
        foreach (var ctName in contractTypes)
        {
            var matched = screenOptions
                .Where(o =>
                    !string.IsNullOrWhiteSpace(o.ParentName) &&
                    (string.Equals(o.ParentName, ctName, StringComparison.OrdinalIgnoreCase) ||
                     (IsResourceContract(ctName) && IsResourceContract(o.ParentName)) ||
                     (IsScopeContract(ctName) && IsScopeContract(o.ParentName))))
                .Select(o => o.Name.Trim())
                .Where(n => n.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (matched.Count == 0)
            {
                matched = IsResourceContract(ctName)
                    ? ["Long Term"]
                    : ["Short term (Ad-hoc)", "Long Term"];
            }

            result.Add((ctName, matched));
        }

        return result;
    }

    internal static IReadOnlyList<string> GetAllowedProjectTypesForContract(
        string contractType,
        IReadOnlyList<(string ParentValue, IReadOnlyList<string> ChildValues)> groups)
    {
        var match = groups.FirstOrDefault(g =>
            string.Equals(g.ParentValue, contractType?.Trim(), StringComparison.OrdinalIgnoreCase) ||
            (IsResourceContract(contractType) && IsResourceContract(g.ParentValue)) ||
            (IsScopeContract(contractType) && IsScopeContract(g.ParentValue)));
        if (match.ChildValues is { Count: > 0 })
            return match.ChildValues;

        return IsResourceContract(contractType)
            ? ["Long Term"]
            : ["Short term (Ad-hoc)", "Long Term"];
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
        Employee? ProjectManager,
        Employee? SeniorProjectManager,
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

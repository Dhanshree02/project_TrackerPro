using System.Text.RegularExpressions;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using PMS.API.Infrastructure.Authorization;
using PMS.API.Infrastructure.Persistence;
using PMS.API.Modules.ActionCentre.Services;
using PMS.API.Modules.Audit.Services;
using PMS.API.Modules.Catalogs.Models;
using PMS.API.Modules.Customers.Models;
using PMS.API.Modules.Resources.Models;
using PMS.API.Shared.BulkImport;
using PMS.API.Shared.Exceptions;
using PMS.API.Shared.Validation;

namespace PMS.API.Modules.Customers.Services;

public interface IClientBulkImportService
{
    Task<byte[]> BuildSampleAsync(CancellationToken ct = default);
    Task<BulkUploadResult> ImportAsync(Stream stream, CancellationToken ct = default);
}

public sealed class ClientBulkImportService(
    AppDbContext db,
    ICurrentUserService currentUser,
    IActionNotificationService notificationService,
    IModuleActivityLogService? activityLogs = null) : IClientBulkImportService
{
    private static readonly string[] Headers =
    [
        "TK Customer / Partner Name",
        "End Customer / Sub-Venture Name",
        "Engagement Manager",
        "Sales Manager",
        "Billing Medium",
        "Country",
        "City",
        "Group SPOC Name",
        "Group SPOC Contact",
        "Industry",
        "Business Type",
        "Client Type",
        "SPOC Contact Name",
        "SPOC Contact Type",
        "SPOC Country",
        "SPOC Phone",
        "SPOC Email",
        "SPOC Designation",
        "Notes",
    ];

    private static readonly HashSet<string> MandatoryHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "TK Customer / Partner Name",
        "End Customer / Sub-Venture Name",
        "Engagement Manager",
        "Sales Manager",
        "Billing Medium",
        "Country",
        "City",
        "Group SPOC Name",
        "Group SPOC Contact",
        "Industry",
        "SPOC Contact Name",
        "SPOC Contact Type",
        "SPOC Country",
        "SPOC Phone",
        "SPOC Email",
        "SPOC Designation",
    };

    public async Task<byte[]> BuildSampleAsync(CancellationToken ct = default)
    {
        var countryRows = await db.Countries.AsNoTracking()
            .Where(c => c.IsActive)
            .OrderBy(c => c.Name)
            .ToListAsync(ct);
        var countries = countryRows.Select(c => c.Name).ToList();

        var cityRows = await db.Cities.AsNoTracking()
            .Where(c => c.IsActive)
            .OrderBy(c => c.Name)
            .ToListAsync(ct);
        var cities = cityRows.Select(c => c.Name).ToList();

        var countryById = countryRows.ToDictionary(c => c.Id);
        var citiesByCountry = cityRows
            .GroupBy(c => c.CountryId)
            .ToDictionary(
                g => g.Key,
                g => g.Select(x => x.Name).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n).ToList());

        var cascadingCityGroups = countryRows
            .Where(c => citiesByCountry.ContainsKey(c.Id) && citiesByCountry[c.Id].Count > 0)
            .Select(c => (c.Name, (IReadOnlyList<string>)citiesByCountry[c.Id]))
            .ToList();

        // Pick a coherent sample Country -> City pair (prefer India + Mumbai if seeded)
        var sampleCountry = countryRows.FirstOrDefault(c =>
                string.Equals(c.Name, "India", StringComparison.OrdinalIgnoreCase) &&
                citiesByCountry.TryGetValue(c.Id, out var list) && list.Count > 0)
            ?? countryRows.FirstOrDefault(c =>
                citiesByCountry.TryGetValue(c.Id, out var list) && list.Count > 0)
            ?? countryRows.FirstOrDefault();

        var sampleCountryCities = sampleCountry is not null && citiesByCountry.TryGetValue(sampleCountry.Id, out var sCities)
            ? sCities
            : cities;
        var sampleCityName = sampleCountryCities.FirstOrDefault(n =>
                string.Equals(n, "Mumbai", StringComparison.OrdinalIgnoreCase))
            ?? sampleCountryCities.FirstOrDefault()
            ?? "Mumbai";

        var industries = await db.Industries.AsNoTracking()
            .Where(i => i.IsActive)
            .OrderBy(i => i.Name)
            .Select(i => i.Name)
            .ToListAsync(ct);

        var contactTypes = await db.ContactTypes.AsNoTracking()
            .Where(t => t.IsActive)
            .OrderBy(t => t.SortOrder).ThenBy(t => t.Name)
            .Select(t => t.Name)
            .ToListAsync(ct);

        var contactDesignations = await db.ContactDesignations.AsNoTracking()
            .Where(d => d.IsActive)
            .OrderBy(d => d.SortOrder).ThenBy(d => d.Name)
            .Select(d => d.Name)
            .ToListAsync(ct);

        var billingMediums = await db.ScreenOptions.AsNoTracking()
            .Where(o => o.IsActive && o.Category == ScreenOptionCategory.BillingMedium)
            .OrderBy(o => o.SortOrder).ThenBy(o => o.Name)
            .Select(o => o.Name)
            .ToListAsync(ct);
        if (billingMediums.Count == 0)
            billingMediums = ["Portal Based", "Manual Based"];

        var employees = await LoadActiveEmployeesWithDesignationsAsync(ct);
        var rbacByDesignation = await LoadRbacRolesByDesignationAsync(ct);

        var emList = employees
            .Where(e => IsEngagementManager(e, rbacByDesignation))
            .Select(FormatEmployeeName)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var smList = employees
            .Where(e => IsSalesManager(e, rbacByDesignation))
            .Select(FormatEmployeeName)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var sampleCountryName = sampleCountry?.Name ?? "India";
        var sampleGroupPhone = BuildSamplePhone(sampleCountry, variant: 0);
        var sampleSpocPhone = BuildSamplePhone(sampleCountry, variant: 1);

        var example = new[]
        {
            "Acme Corp",
            "Acme FinTech Division",
            emList.FirstOrDefault() ?? string.Empty,
            smList.FirstOrDefault() ?? string.Empty,
            billingMediums.FirstOrDefault() ?? "Portal Based",
            sampleCountryName,
            sampleCityName,
            "Rajesh Sharma",
            sampleGroupPhone,
            industries.FirstOrDefault() ?? "BFSI",
            "Enterprise",
            "NEW",
            "Priya Nair",
            contactTypes.FirstOrDefault() ?? "Primary",
            sampleCountryName,
            sampleSpocPhone,
            "priya.nair@acme.example.com",
            contactDesignations.FirstOrDefault() ?? "CISO",
            "Initial enterprise onboarding",
        };

        var dropdowns = new List<(string ColumnHeader, string LookupHeader, IReadOnlyList<string> Values)>
        {
            ("Engagement Manager", "EngagementManagers", emList),
            ("Sales Manager", "SalesManagers", smList),
            ("Billing Medium", "BillingMediums", billingMediums),
            ("Country", "Countries", countries),
            ("City", "Cities", cities),
            ("Industry", "Industries", industries),
            ("Client Type", "ClientTypes", ["NEW", "OLD"]),
            ("SPOC Contact Type", "ContactTypes", contactTypes),
            ("SPOC Country", "SpocCountries", countries),
            ("SPOC Designation", "ContactDesignations", contactDesignations),
        };

        var cascadingDropdowns = cascadingCityGroups.Count > 0
            ? new List<CascadingDropdown>
            {
                new(
                    ParentColumnHeader: "Country",
                    ChildColumnHeader: "City",
                    LookupPrefix: "City_",
                    Groups: cascadingCityGroups,
                    ErrorTitle: "Invalid City",
                    ErrorMessage: "Select a Country first. City only lists cities mapped to that Country.",
                    InputMessage: "Choose Country in this row first. Only cities under that Country appear in this list."),
            }
            : null;

        var countryPhoneNotes = string.Join(
            ", ",
            countryRows
                .Take(10)
                .Select(c => $"{c.Name} ({(c.PhoneDigits > 0 ? c.PhoneDigits : 10)} digits)"));

        var instructions = new List<(string Field, string Required, string Rule)>
        {
            ("TK Customer / Partner Name *", "Mandatory", "Parent customer name. Existing customers attach the row's Sub-Venture instead of creating a duplicate customer."),
            ("End Customer / Sub-Venture Name *", "Mandatory", "Unique sub-venture / division name under the TK Customer."),
            ("Engagement Manager *", "Mandatory", "Full name (or Employee Code) of an active Engagement Manager."),
            ("Sales Manager *", "Mandatory", "Full name (or Employee Code) of an active Sales Manager."),
            ("Billing Medium *", "Mandatory", "Portal Based or Manual Based (must match Settings catalog)."),
            ("Country *", "Mandatory for new Customer", "Must exist in Settings -> Customer Masters -> Countries. Selecting Country filters the City dropdown."),
            ("City *", "Mandatory for new Customer", "Select Country first; dropdown shows only cities under the selected Country."),
            ("Group SPOC Name *", "Mandatory for new Customer", "Name of the customer's group-level SPOC."),
            ("Group SPOC Contact *", "Mandatory for new Customer", $"Numeric national phone matching Country digit length (without +code). Examples: {countryPhoneNotes}"),
            ("Industry *", "Mandatory for new Customer", "Must exist in Settings -> Customer Masters -> Industries."),
            ("Business Type", "Optional", "e.g., Enterprise, Mid-Market, SMB, Startup."),
            ("Client Type", "Optional", "NEW (default) or OLD."),
            ("SPOC Contact Name *", "Mandatory", "Sub-venture SPOC full name."),
            ("SPOC Contact Type *", "Mandatory", "Must exist in Settings -> Contact Types (e.g., Primary, Technical, Billing)."),
            ("SPOC Country *", "Mandatory", "Must exist in Settings -> Countries."),
            ("SPOC Phone *", "Mandatory", "Numeric national phone matching SPOC Country digit length (without +code; +91 starts with 6-9)."),
            ("SPOC Email *", "Mandatory", "Valid email address (e.g., name@company.com)."),
            ("SPOC Designation *", "Mandatory", "Must exist in Settings -> Contact Designations."),
            ("Notes", "Optional", "Sub-venture onboarding notes."),
        };

        return BulkExcelHelper.BuildTemplateWorkbook(
            "Customers",
            Headers,
            MandatoryHeaders,
            example,
            dropdowns,
            instructions,
            cascadingDropdowns,
            textColumnHeaders: new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "Group SPOC Contact",
                "SPOC Phone",
            });
    }

    private static string BuildSamplePhone(MstCountry? country, int variant)
    {
        var digits = country is { PhoneDigits: > 0 } ? country.PhoneDigits : 10;
        const string poolA = "987654321098765";
        const string poolB = "982001234567890";
        var source = variant == 0 ? poolA : poolB;
        if (digits <= source.Length) return source[..digits];
        return (source + new string('1', digits - source.Length))[..digits];
    }

    public async Task<BulkUploadResult> ImportAsync(Stream stream, CancellationToken ct = default)
    {
        using var workbook = new XLWorkbook(stream);
        var sheet = workbook.Worksheets.FirstOrDefault()
            ?? throw new BadRequestException("The Excel workbook does not contain any worksheet.");

        var headerMap = BulkExcelHelper.ReadHeaders(sheet);
        BulkExcelHelper.AddAliases(headerMap,
            ("Customer Name", "TK Customer / Partner Name"),
            ("Client Name", "TK Customer / Partner Name"),
            ("Sub-Venture Name", "End Customer / Sub-Venture Name"),
            ("Sub Venture Name", "End Customer / Sub-Venture Name"),
            ("End Customer Name", "End Customer / Sub-Venture Name"),
            ("EM", "Engagement Manager"),
            ("SM", "Sales Manager"),
            ("Contact Name", "SPOC Contact Name"),
            ("Contact Type", "SPOC Contact Type"),
            ("Contact Country", "SPOC Country"),
            ("Contact Phone", "SPOC Phone"),
            ("Contact Email", "SPOC Email"),
            ("Contact Designation", "SPOC Designation"));

        var missingColumns = new[]
        {
            "TK Customer / Partner Name",
            "End Customer / Sub-Venture Name",
            "Engagement Manager",
            "Sales Manager",
            "Billing Medium",
            "SPOC Contact Name",
            "SPOC Contact Type",
            "SPOC Country",
            "SPOC Phone",
            "SPOC Email",
            "SPOC Designation",
        }.Where(h => !headerMap.ContainsKey(BulkExcelHelper.NormalizeHeader(h))).ToList();

        if (missingColumns.Count > 0)
        {
            throw new BadRequestException($"Template mismatch: missing required column(s): {string.Join(", ", missingColumns)}. Download the latest template first.");
        }

        var lastRow = sheet.LastRowUsed()?.RowNumber() ?? 1;
        var rawRows = new List<(int RowNumber, Dictionary<string, string> Cells)>();
        for (var r = 2; r <= lastRow; r++)
        {
            var cells = BulkExcelHelper.ReadRowByHeaders(sheet.Row(r), headerMap);
            if (BulkExcelHelper.IsRowEmpty(cells)) continue;
            rawRows.Add((r, cells));
        }

        if (rawRows.Count == 0)
            throw new BadRequestException("No customer rows were found in the uploaded Excel file.");

        if (rawRows.Count > BulkExcelHelper.MaxRows)
            throw new BadRequestException($"Maximum {BulkExcelHelper.MaxRows} rows per upload (uploaded file has {rawRows.Count}).");

        // Load live reference catalogs & existing clients
        var countries = await db.Countries.AsNoTracking().Where(c => c.IsActive).ToListAsync(ct);
        var cities = await db.Cities.AsNoTracking().Where(c => c.IsActive).ToListAsync(ct);
        var industries = await db.Industries.AsNoTracking().Where(i => i.IsActive).ToListAsync(ct);
        var contactTypes = await db.ContactTypes.AsNoTracking().Where(t => t.IsActive).ToListAsync(ct);
        var contactDesigs = await db.ContactDesignations.AsNoTracking().Where(d => d.IsActive).ToListAsync(ct);
        var billingMediumOptions = await db.ScreenOptions.AsNoTracking()
            .Where(o => o.IsActive && o.Category == ScreenOptionCategory.BillingMedium)
            .Select(o => o.Name)
            .ToListAsync(ct);
        if (billingMediumOptions.Count == 0)
            billingMediumOptions = ["Portal Based", "Manual Based"];

        var employees = await LoadActiveEmployeesWithDesignationsAsync(ct);
        var rbacByDesignation = await LoadRbacRolesByDesignationAsync(ct);
        var emEmployees = employees.Where(e => IsEngagementManager(e, rbacByDesignation)).ToList();
        var smEmployees = employees.Where(e => IsSalesManager(e, rbacByDesignation)).ToList();

        var existingClients = await db.Clients
            .Include(c => c.SubVentures)
            .ToListAsync(ct);

        var existingClientByName = new Dictionary<string, Client>(StringComparer.OrdinalIgnoreCase);
        var existingPairs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var client in existingClients)
        {
            var key = client.Name.Trim();
            existingClientByName.TryAdd(key, client);
            foreach (var sv in client.SubVentures.Where(s => s.DeletedAtUtc == null))
            {
                existingPairs.Add($"{key}||{sv.Name.Trim()}");
            }
        }

        var pendingPairs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var plannedNewClients = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var validatedRows = new List<ValidatedCustomerRow>();
        var errors = new List<BulkRowError>();

        foreach (var (rowNum, cells) in rawRows)
        {
            var clientName = BulkExcelHelper.Get(cells, "TK Customer / Partner Name");
            var svName = BulkExcelHelper.Get(cells, "End Customer / Sub-Venture Name");
            var recordLabel = string.IsNullOrWhiteSpace(clientName)
                ? (string.IsNullOrWhiteSpace(svName) ? $"Row {rowNum}" : svName)
                : string.IsNullOrWhiteSpace(svName) ? clientName : $"{clientName} — {svName}";

            void Err(string field, string message) => errors.Add(new BulkRowError(rowNum, recordLabel, field, message));

            if (string.IsNullOrWhiteSpace(clientName)) Err("TK Customer / Partner Name", "TK Customer / Partner Name is required.");
            if (string.IsNullOrWhiteSpace(svName)) Err("End Customer / Sub-Venture Name", "End Customer / Sub-Venture Name is required.");

            var isExistingClient = !string.IsNullOrWhiteSpace(clientName) &&
                (existingClientByName.ContainsKey(clientName) || plannedNewClients.Contains(clientName));

            if (!string.IsNullOrWhiteSpace(clientName) && !string.IsNullOrWhiteSpace(svName))
            {
                var pairKey = $"{clientName}||{svName}";
                if (existingPairs.Contains(pairKey))
                    Err("End Customer / Sub-Venture Name", $"Sub-venture '{svName}' already exists under '{clientName}'.");
                else if (pendingPairs.Contains(pairKey))
                    Err("End Customer / Sub-Venture Name", $"Duplicate customer + sub-venture '{clientName} — {svName}' in uploaded file.");
                pendingPairs.Add(pairKey);
            }

            var emRaw = BulkExcelHelper.Get(cells, "Engagement Manager");
            var emEmployee = FindEmployee(emEmployees, emRaw);
            if (string.IsNullOrWhiteSpace(emRaw))
                Err("Engagement Manager", "Engagement Manager is required.");
            else if (emEmployee is null)
            {
                var otherEm = FindEmployee(employees, emRaw);
                Err("Engagement Manager", otherEm is not null
                    ? $"'{emRaw}' does not hold an Engagement Manager designation."
                    : $"Engagement Manager '{emRaw}' does not match an active Engagement Manager.");
            }

            var smRaw = BulkExcelHelper.Get(cells, "Sales Manager");
            var smEmployee = FindEmployee(smEmployees, smRaw);
            if (string.IsNullOrWhiteSpace(smRaw))
                Err("Sales Manager", "Sales Manager is required.");
            else if (smEmployee is null)
            {
                var otherSm = FindEmployee(employees, smRaw);
                Err("Sales Manager", otherSm is not null
                    ? $"'{smRaw}' does not hold a Sales Manager designation."
                    : $"Sales Manager '{smRaw}' does not match an active Sales Manager.");
            }

            var billingMediumRaw = BulkExcelHelper.Get(cells, "Billing Medium");
            var billingMedium = billingMediumOptions.FirstOrDefault(b => string.Equals(b, billingMediumRaw, StringComparison.OrdinalIgnoreCase));
            if (string.IsNullOrWhiteSpace(billingMediumRaw))
                Err("Billing Medium", "Billing Medium is required.");
            else if (billingMedium is null)
                Err("Billing Medium", $"Invalid Billing Medium '{billingMediumRaw}'. Allowed: {string.Join(", ", billingMediumOptions)}.");

            var countryRaw = BulkExcelHelper.Get(cells, "Country");
            var country = countries.FirstOrDefault(c =>
                string.Equals(c.Name, countryRaw, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(c.Code, countryRaw, StringComparison.OrdinalIgnoreCase));

            var cityRaw = BulkExcelHelper.Get(cells, "City");
            var city = country is null
                ? cities.FirstOrDefault(c => string.Equals(c.Name, cityRaw, StringComparison.OrdinalIgnoreCase))
                : cities.FirstOrDefault(c => c.CountryId == country.Id && string.Equals(c.Name, cityRaw, StringComparison.OrdinalIgnoreCase));

            var industryRaw = BulkExcelHelper.Get(cells, "Industry");
            var industry = industries.FirstOrDefault(i => string.Equals(i.Name, industryRaw, StringComparison.OrdinalIgnoreCase));

            var groupSpocName = BulkExcelHelper.Get(cells, "Group SPOC Name");
            var groupSpocPhoneRaw = BulkExcelHelper.Get(cells, "Group SPOC Contact");

            if (!isExistingClient)
            {
                if (string.IsNullOrWhiteSpace(countryRaw)) Err("Country", "Country is required for a new TK Customer.");
                else if (country is null) Err("Country", $"Country '{countryRaw}' was not found in Customer Masters.");

                if (string.IsNullOrWhiteSpace(cityRaw)) Err("City", "City is required for a new TK Customer.");
                else if (city is null) Err("City", country is null ? $"City '{cityRaw}' was not found." : $"City '{cityRaw}' does not belong to '{country.Name}'.");

                if (string.IsNullOrWhiteSpace(groupSpocName)) Err("Group SPOC Name", "Group SPOC Name is required for a new TK Customer.");

                var groupPhoneDigits = ExtractDigits(groupSpocPhoneRaw);
                if (string.IsNullOrWhiteSpace(groupSpocPhoneRaw))
                    Err("Group SPOC Contact", "Group SPOC Contact is required for a new TK Customer.");
                else if (country is not null && groupPhoneDigits.Length != (country.PhoneDigits > 0 ? country.PhoneDigits : 10))
                    Err("Group SPOC Contact", $"Group SPOC Contact must be {(country.PhoneDigits > 0 ? country.PhoneDigits : 10)} digits for {country.Name}.");
                else if (country is not null && string.Equals(country.PhoneCode, "+91", StringComparison.Ordinal) && !PhoneRules.IsValid(groupPhoneDigits))
                    Err("Group SPOC Contact", PhoneRules.InvalidMessage);

                if (string.IsNullOrWhiteSpace(industryRaw)) Err("Industry", "Industry is required for a new TK Customer.");
                else if (industry is null) Err("Industry", $"Industry '{industryRaw}' was not found in Customer Masters.");
            }

            var spocName = BulkExcelHelper.Get(cells, "SPOC Contact Name");
            if (string.IsNullOrWhiteSpace(spocName)) Err("SPOC Contact Name", "SPOC Contact Name is required.");

            var spocTypeRaw = BulkExcelHelper.Get(cells, "SPOC Contact Type");
            var spocType = contactTypes.FirstOrDefault(t => string.Equals(t.Name, spocTypeRaw, StringComparison.OrdinalIgnoreCase));
            if (string.IsNullOrWhiteSpace(spocTypeRaw)) Err("SPOC Contact Type", "SPOC Contact Type is required.");
            else if (spocType is null) Err("SPOC Contact Type", $"Contact Type '{spocTypeRaw}' was not found in Customer Masters.");

            var spocCountryRaw = BulkExcelHelper.Get(cells, "SPOC Country");
            var spocCountry = countries.FirstOrDefault(c =>
                string.Equals(c.Name, spocCountryRaw, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(c.Code, spocCountryRaw, StringComparison.OrdinalIgnoreCase));
            if (string.IsNullOrWhiteSpace(spocCountryRaw)) Err("SPOC Country", "SPOC Country is required.");
            else if (spocCountry is null) Err("SPOC Country", $"SPOC Country '{spocCountryRaw}' was not found in Customer Masters.");

            var spocPhoneRaw = BulkExcelHelper.Get(cells, "SPOC Phone");
            var spocPhoneDigits = ExtractDigits(spocPhoneRaw);
            if (string.IsNullOrWhiteSpace(spocPhoneRaw))
                Err("SPOC Phone", "SPOC Phone is required.");
            else if (spocCountry is not null && spocPhoneDigits.Length != (spocCountry.PhoneDigits > 0 ? spocCountry.PhoneDigits : 10))
                Err("SPOC Phone", $"SPOC Phone must be {(spocCountry.PhoneDigits > 0 ? spocCountry.PhoneDigits : 10)} digits for {spocCountry.Name}.");
            else if (spocCountry is not null && string.Equals(spocCountry.PhoneCode, "+91", StringComparison.Ordinal) && !PhoneRules.IsValid(spocPhoneDigits))
                Err("SPOC Phone", PhoneRules.InvalidMessage);

            var spocEmail = BulkExcelHelper.Get(cells, "SPOC Email");
            if (string.IsNullOrWhiteSpace(spocEmail)) Err("SPOC Email", "SPOC Email is required.");
            else if (!EmailRules.IsValid(spocEmail)) Err("SPOC Email", EmailRules.InvalidMessage);

            var spocDesigRaw = BulkExcelHelper.Get(cells, "SPOC Designation");
            var spocDesig = contactDesigs.FirstOrDefault(d => string.Equals(d.Name, spocDesigRaw, StringComparison.OrdinalIgnoreCase));
            if (string.IsNullOrWhiteSpace(spocDesigRaw)) Err("SPOC Designation", "SPOC Designation is required.");
            else if (spocDesig is null) Err("SPOC Designation", $"Contact Designation '{spocDesigRaw}' was not found in Customer Masters.");

            var clientTypeRaw = BulkExcelHelper.Get(cells, "Client Type");
            var clientType = string.Equals(clientTypeRaw, "OLD", StringComparison.OrdinalIgnoreCase)
                ? ClientType.Old
                : ClientType.New;

            if (!string.IsNullOrWhiteSpace(clientName) && !existingClientByName.ContainsKey(clientName))
                plannedNewClients.Add(clientName);

            validatedRows.Add(new ValidatedCustomerRow(
                RowNumber: rowNum,
                ClientName: clientName,
                SubVentureName: svName,
                EngagementManagerName: emEmployee is not null ? $"{emEmployee.FirstName} {emEmployee.LastName}".Trim() : emRaw,
                EngagementManagerId: emEmployee?.Id,
                SalesManagerName: smEmployee is not null ? $"{smEmployee.FirstName} {smEmployee.LastName}".Trim() : smRaw,
                SalesManagerId: smEmployee?.Id,
                BillingMedium: billingMedium ?? billingMediumRaw,
                Country: country,
                City: city,
                Industry: industry,
                GroupSpocName: groupSpocName,
                GroupSpocPhone: ExtractDigits(groupSpocPhoneRaw),
                BusinessType: string.IsNullOrWhiteSpace(BulkExcelHelper.Get(cells, "Business Type")) ? null : BulkExcelHelper.Get(cells, "Business Type"),
                ClientType: clientType,
                SpocName: spocName,
                SpocContactType: spocType?.Name ?? spocTypeRaw,
                SpocCountry: spocCountry,
                SpocPhone: spocPhoneDigits,
                SpocEmail: EmailRules.Normalize(spocEmail),
                SpocDesignation: spocDesig?.Name ?? spocDesigRaw,
                Notes: string.IsNullOrWhiteSpace(BulkExcelHelper.Get(cells, "Notes")) ? null : BulkExcelHelper.Get(cells, "Notes")));
        }

        if (errors.Count > 0)
        {
            var failedRows = errors.Select(e => e.Row).Distinct().Count();
            var errorReport = BulkExcelHelper.BuildErrorReportBase64(errors, Headers, rawRows);
            return new BulkUploadResult(0, failedRows, errors, errorReport, "customers-bulk-error-report.xlsx");
        }

        var createdClients = new List<(Client Client, bool IsBrandNewClient)>();
        var actorName = string.IsNullOrWhiteSpace(currentUser.Name) ? "System" : currentUser.Name.Trim();

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(hashtext('client_code_seq'));", ct);

        var clientLookup = existingClientByName.ToDictionary(k => k.Key, v => v.Value, StringComparer.OrdinalIgnoreCase);
        var plannedNewKeys = validatedRows
            .Select(r => r.ClientName.Trim())
            .Where(name => !string.IsNullOrWhiteSpace(name) && !clientLookup.ContainsKey(name))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(name => name.ToLowerInvariant(), StringComparer.Ordinal)
            .ToList();

        foreach (var newName in plannedNewKeys)
        {
            var normalized = newName.ToLowerInvariant();
            if (db.Database.IsNpgsql())
            {
                await db.Database.ExecuteSqlRawAsync(
                    "SELECT pg_advisory_xact_lock(hashtext('client_name_' || {0}));",
                    [normalized],
                    ct);
            }

            var concurrentClient = await db.Clients
                .Include(c => c.SubVentures)
                .FirstOrDefaultAsync(c => c.Name.Trim().ToLower() == normalized, ct);
            if (concurrentClient is null) continue;

            var existingSvNames = new HashSet<string>(
                concurrentClient.SubVentures
                    .Where(s => s.DeletedAtUtc == null)
                    .Select(s => s.Name.Trim()),
                StringComparer.OrdinalIgnoreCase);

            foreach (var row in validatedRows.Where(r => string.Equals(r.ClientName.Trim(), newName, StringComparison.OrdinalIgnoreCase)))
            {
                if (existingSvNames.Contains(row.SubVentureName.Trim()))
                    throw new ConflictException($"Sub-venture '{row.SubVentureName.Trim()}' already exists under '{concurrentClient.Name}'.");
            }

            clientLookup[newName] = concurrentClient;
        }

        var existingCodes = await db.Clients.IgnoreQueryFilters()
            .Where(c => c.ClientCode != null && c.ClientCode != "")
            .Select(c => c.ClientCode!)
            .ToListAsync(ct);
        var maxCodeNum = 0;
        foreach (var code in existingCodes)
        {
            var digits = new string(code.Where(char.IsDigit).ToArray());
            if (int.TryParse(digits, out var n) && n > maxCodeNum) maxCodeNum = n;
        }

        foreach (var row in validatedRows)
        {
            var isBrandNew = !clientLookup.TryGetValue(row.ClientName, out var targetClient);
            if (isBrandNew)
            {
                maxCodeNum++;
                var nextCode = "C" + maxCodeNum.ToString("D3");
                targetClient = new Client
                {
                    Name = row.ClientName,
                    Industry = row.Industry!.Name,
                    IndustryId = row.Industry.Id,
                    Logo = Client.LogoFromName(row.ClientName),
                    ClientType = row.ClientType,
                    Status = ClientStatus.Active,
                    EngagementManager = row.EngagementManagerName,
                    EngagementManagerId = row.EngagementManagerId,
                    SalesManager = row.SalesManagerName,
                    SalesManagerId = row.SalesManagerId,
                    ContactName = row.GroupSpocName,
                    ContactPhone = row.GroupSpocPhone,
                    GroupSpocName = row.GroupSpocName,
                    GroupSpocContact = row.GroupSpocPhone,
                    GroupSpocPhoneCode = row.Country?.PhoneCode,
                    Country = row.Country!.Name,
                    CountryId = row.Country.Id,
                    City = row.City!.Name,
                    CityId = row.City.Id,
                    BusinessType = row.BusinessType,
                    BillingMedium = row.BillingMedium,
                    ClientCode = nextCode,
                    CreatedByName = actorName,
                    CustomerSince = DateOnly.FromDateTime(DateTime.UtcNow),
                };
                db.Clients.Add(targetClient);
                clientLookup[row.ClientName] = targetClient;
                createdClients.Add((targetClient, true));
            }

            var existingSvMax = await db.SubVentures.IgnoreQueryFilters()
                .Where(s => s.ClientId == targetClient!.Id && s.SubVentureCode != null && s.SubVentureCode != "")
                .Select(s => s.SubVentureCode!)
                .ToListAsync(ct);

            var prefix = targetClient!.ClientCode ?? "C001";
            var svMax = 0;
            foreach (var code in existingSvMax.Concat(targetClient.SubVentures.Select(s => s.SubVentureCode)))
            {
                if (!string.IsNullOrWhiteSpace(code) && string.Equals(SubVentureCodes.PrefixOf(code), prefix, StringComparison.OrdinalIgnoreCase))
                {
                    var n = SubVentureCodes.ReadSequence(code);
                    if (n > svMax) svMax = n;
                }
            }

            var svCode = SubVentureCodes.Format(prefix, svMax + 1);
            var sv = new SubVenture
            {
                ClientId = targetClient.Id,
                Name = row.SubVentureName,
                SubVentureCode = svCode,
                Notes = row.Notes,
            };
            targetClient.SubVentures.Add(sv);
            db.SubVentures.Add(sv);

            var contact = new ClientContactEntity
            {
                ClientId = null,
                SubVentureId = sv.Id,
                Name = row.SpocName,
                Email = row.SpocEmail,
                Phone = row.SpocPhone,
                Country = row.SpocCountry?.Name,
                PhoneCode = row.SpocCountry?.PhoneCode,
                Designation = row.SpocDesignation,
                ContactType = row.SpocContactType,
                IsPrimary = true,
            };
            db.ClientContacts.Add(contact);

            if (!isBrandNew && createdClients.All(x => x.Client.Id != targetClient.Id))
                createdClients.Add((targetClient, false));
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (
            ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pg &&
            string.Equals(pg.ConstraintName, "IX_tbl_clients_Name_UniqueActive", StringComparison.OrdinalIgnoreCase))
        {
            throw new ConflictException("One or more customers in this upload already exist.");
        }
        await tx.CommitAsync(ct);

        foreach (var (c, isBrandNew) in createdClients)
        {
            if (isBrandNew)
            {
                await notificationService.NotifyCustomerOnboardedAsync(
                    c.Id, c.Name, c.ClientCode, c.CreatedByName,
                    c.EngagementManagerId, c.EngagementManager, c.SalesManagerId, c.SalesManager, ct);
            }

            if (activityLogs is not null)
            {
                await activityLogs.LogAsync(
                    AuditModuleNames.Customers,
                    "Customer",
                    c.Id.ToString(),
                    c.Name,
                    isBrandNew ? AuditActionNames.Created : AuditActionNames.Updated,
                    isBrandNew
                        ? $"Bulk imported customer '{c.Name}' with {c.SubVentures.Count} sub-venture(s)."
                        : $"Bulk imported new sub-venture(s) under existing customer '{c.Name}'.",
                    ct);
            }
        }

        return new BulkUploadResult(validatedRows.Count, 0, []);
    }

    private async Task<List<Employee>> LoadActiveEmployeesWithDesignationsAsync(CancellationToken ct) =>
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

    private static string FormatEmployeeName(Employee e) => $"{e.FirstName} {e.LastName}".Trim();

    private static string NormalizeDesignation(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        var collapsed = Regex.Replace(value.Trim(), @"\s+", " ");
        return Regex.Replace(collapsed, @"\s*-\s*", " - ").ToLowerInvariant();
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

    private static bool IsSalesManager(Employee employee, IReadOnlyDictionary<Guid, string> rbacByDesignation)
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

    private static Employee? FindEmployee(IReadOnlyList<Employee> employees, string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var needle = raw.Trim();
        return employees.FirstOrDefault(e =>
                   string.Equals(e.EmployeeCode, needle, StringComparison.OrdinalIgnoreCase))
               ?? employees.FirstOrDefault(e =>
                   string.Equals($"{e.FirstName} {e.LastName}".Trim(), needle, StringComparison.OrdinalIgnoreCase));
    }

    private static string ExtractDigits(string raw) =>
        new((raw ?? string.Empty).Where(char.IsAsciiDigit).ToArray());

    private sealed record ValidatedCustomerRow(
        int RowNumber,
        string ClientName,
        string SubVentureName,
        string EngagementManagerName,
        Guid? EngagementManagerId,
        string SalesManagerName,
        Guid? SalesManagerId,
        string BillingMedium,
        MstCountry? Country,
        MstCity? City,
        MstIndustry? Industry,
        string GroupSpocName,
        string GroupSpocPhone,
        string? BusinessType,
        ClientType ClientType,
        string SpocName,
        string SpocContactType,
        MstCountry? SpocCountry,
        string SpocPhone,
        string SpocEmail,
        string SpocDesignation,
        string? Notes);
}


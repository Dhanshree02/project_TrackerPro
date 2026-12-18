using ClosedXML.Excel;
using PMS.API.Modules.Customers.Models;
using PMS.API.Modules.Projects.Services;
using PMS.API.Modules.Resources.Services;
using PMS.API.Shared.BulkImport;

namespace PMS.UnitTests;

public class BulkUploadTemplateTests
{
    [Fact]
    public void CustomersTemplate_HasCascadingCityDropdownAndValidPhoneTextColumns()
    {
        var headers = new[]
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
            "Business Type",
            "Client Type",
            "SPOC Contact Name",
            "SPOC Contact Type",
            "SPOC Country",
            "SPOC Phone",
            "SPOC Email",
            "SPOC Designation",
            "Notes",
        };

        var mandatory = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "TK Customer / Partner Name",
            "End Customer / Sub-Venture Name",
            "Country",
            "City",
            "Group SPOC Contact",
            "SPOC Country",
            "SPOC Phone",
        };

        var example = new[]
        {
            "Acme Corp",
            "Acme Div",
            "John Doe",
            "Jane Smith",
            "Portal Based",
            "India",
            "Mumbai",
            "Rajesh",
            "9876543210",
            "BFSI",
            "Enterprise",
            "NEW",
            "Priya",
            "Primary",
            "India",
            "9820012345",
            "priya@acme.com",
            "CISO",
            "Notes",
        };

        var cascading = new List<CascadingDropdown>
        {
            new(
                ParentColumnHeader: "Country",
                ChildColumnHeader: "City",
                LookupPrefix: "City_",
                Groups:
                [
                    ("India", ["Mumbai", "Pune"]),
                    ("United States", ["New York", "Austin"]),
                ],
                ErrorTitle: "Invalid City",
                ErrorMessage: "Pick a Country first",
                InputMessage: "Only cities in selected Country"),
        };

        var bytes = BulkExcelHelper.BuildTemplateWorkbook(
            "Customers",
            headers,
            mandatory,
            example,
            [("Country", "Countries", ["India", "United States"]), ("City", "Cities", ["Mumbai", "New York"])],
            [],
            cascading,
            textColumnHeaders: new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "Group SPOC Contact",
                "SPOC Phone",
            });

        using var ms = new MemoryStream(bytes);
        using var wb = new XLWorkbook(ms);

        var sheet = wb.Worksheet("Customers");
        var lookups = wb.Worksheet("Lookups");

        Assert.Equal("India", sheet.Cell(2, 6).GetString());
        Assert.Equal("Mumbai", sheet.Cell(2, 7).GetString());
        Assert.Equal("9876543210", sheet.Cell(2, 9).GetString());
        Assert.Equal("@", sheet.Cell(2, 9).Style.NumberFormat.Format);
        Assert.Equal("@", sheet.Cell(2, 16).Style.NumberFormat.Format);

        // City column G uses =INDIRECT(...) from helper column T
        var cityValidation = sheet.DataValidations.First(dv =>
            dv.Ranges.Any(r => r.RangeAddress.FirstAddress.ColumnNumber == 7));
        Assert.Equal(XLAllowedValues.List, cityValidation.AllowedValues);
        Assert.Contains("INDIRECT", cityValidation.Value, StringComparison.OrdinalIgnoreCase);

        // Helper cell T2 holds the VLOOKUP formula keyed by Country cell F2
        var helperFormula = sheet.Cell(2, headers.Length + 1).FormulaA1;
        Assert.Contains("VLOOKUP(F2", helperFormula, StringComparison.Ordinal);

        // Named ranges isolate cities strictly per country
        var indiaCities = wb.DefinedName("City_India").Ranges.First().Cells().Select(c => c.GetString()).ToList();
        var usCities = wb.DefinedName("City_United_States").Ranges.First().Cells().Select(c => c.GetString()).ToList();
        Assert.Equal(["Mumbai", "Pune"], indiaCities);
        Assert.Equal(["New York", "Austin"], usCities);
        Assert.Equal(XLWorksheetVisibility.VeryHidden, lookups.Visibility);
    }

    [Fact]
    public void EmployeeBulkWorkbook_ReflectsRailwayStationHeaderAndCoreInternExclusion()
    {
        Assert.Contains("Current address - Railway Station", EmployeeBulkWorkbook.Headers);
        Assert.Contains("Current address - Railway Station", EmployeeBulkWorkbook.MandatoryHeaders);
        Assert.DoesNotContain("Current Address - City", EmployeeBulkWorkbook.Headers);

        Assert.True(EmployeeBulkWorkbook.IsCoreIntern("Core", "Intern"));
        Assert.True(EmployeeBulkWorkbook.IsCoreIntern(" core ", " intern "));
        Assert.False(EmployeeBulkWorkbook.IsCoreIntern("Core", "Director"));
        Assert.False(EmployeeBulkWorkbook.IsCoreIntern("HR", "Intern"));
    }

    [Fact]
    public void EmployeeBulkImporter_ValidateEducationYears_RejectsSameOrEarlierPostGradYearAndMismatchedPairs()
    {
        List<(string? Field, string Message)> Validate(string? gd, string? gy, string? pgd, string? pgy)
        {
            var errs = new List<(string? Field, string Message)>();
            EmployeeBulkImporter.ValidateEducationYears(gd, gy, pgd, pgy, (f, m) => errs.Add((f, m)));
            return errs;
        }

        Assert.Contains(Validate("B.Tech", "2021", "M.Tech", "2021"), e => e.Field == "Post Graduation - Passing Year");
        Assert.Contains(Validate("B.Com", "2022", "M.Sc", "2022"), e => e.Field == "Post Graduation - Passing Year");
        Assert.Contains(Validate("B.Tech", "2022", "M.Tech", "2020"), e => e.Field == "Post Graduation - Passing Year");
        Assert.Contains(Validate("B.Tech", null, "NA", "NA"), e => e.Field == "Graduation - Passing Year");
        Assert.Contains(Validate(null, "2022", "NA", "NA"), e => e.Field == "Graduation Degree Name");
        Assert.Contains(Validate("B.Tech", "2022", "M.Tech", null), e => e.Field == "Post Graduation - Passing Year");
        Assert.Contains(Validate("B.Tech", "2022", "NA", "2024"), e => e.Field == "Post Graduation Degree Name");

        Assert.Empty(Validate("B.Tech", "2022", "M.Tech", "2024"));
        Assert.Empty(Validate("B.Tech", "2022", "NA", "NA"));
        Assert.Empty(Validate(null, null, null, null));
    }

    [Fact]
    public void EmployeeBulkImporter_IsNoManagerPlaceholder_RecognizesBlankAndCorePlaceholdersOnly()
    {
        Assert.True(EmployeeBulkImporter.IsNoManagerPlaceholder(null));
        Assert.True(EmployeeBulkImporter.IsNoManagerPlaceholder(""));
        Assert.True(EmployeeBulkImporter.IsNoManagerPlaceholder("Not Required"));
        Assert.True(EmployeeBulkImporter.IsNoManagerPlaceholder(" not required "));
        Assert.True(EmployeeBulkImporter.IsNoManagerPlaceholder("NA"));
        Assert.False(EmployeeBulkImporter.IsNoManagerPlaceholder("TK-0001"));
        Assert.False(EmployeeBulkImporter.IsNoManagerPlaceholder("TK-0001 - Admin"));
    }

    [Fact]
    public void ProjectBulkImportService_ValidateResourceLevel_MandatoryOnlyWhenRequired()
    {
        var emptyResourceResult = ProjectBulkImportService.ValidateResourceLevel("", 1, required: true, out var reqErr);
        Assert.Equal("", emptyResourceResult);
        Assert.NotNull(reqErr);

        var emptyScopeResult = ProjectBulkImportService.ValidateResourceLevel("", 2, required: false, out var scopeErr);
        Assert.Equal("", emptyScopeResult);
        Assert.Null(scopeErr);

        var validScopeDist = ProjectBulkImportService.ValidateResourceLevel("L1=1, Senior=1", 2, required: false, out var validDistErr);
        Assert.Equal("L1=1, Senior=1", validScopeDist);
        Assert.Null(validDistErr);

        ProjectBulkImportService.ValidateResourceLevel("L1=1", 2, required: false, out var badDistErr);
        Assert.NotNull(badDistErr);

        ProjectBulkImportService.ValidateResourceLevel("Senior", 3, required: true, out var singleForMultiErr);
        Assert.Null(singleForMultiErr);
    }

    [Fact]
    public void ProjectBulkImportService_ProjectTypeCascade_DependsOnContractType()
    {
        var opts = new List<PMS.API.Modules.Catalogs.Models.MstScreenOption>
        {
            new() { Category = PMS.API.Modules.Catalogs.Models.ScreenOptionCategory.WbsProjectType, ParentName = "Resource", Name = "Long Term" },
            new() { Category = PMS.API.Modules.Catalogs.Models.ScreenOptionCategory.WbsProjectType, ParentName = "Scope", Name = "Short term (Ad-hoc)" },
            new() { Category = PMS.API.Modules.Catalogs.Models.ScreenOptionCategory.WbsProjectType, ParentName = "Scope", Name = "Long Term" },
        };

        var groups = ProjectBulkImportService.BuildProjectTypeCascadeGroups(["Scope", "Resource"], opts);
        Assert.Equal(["Long Term"], ProjectBulkImportService.GetAllowedProjectTypesForContract("Resource", groups));
        Assert.Equal(["Short term (Ad-hoc)", "Long Term"], ProjectBulkImportService.GetAllowedProjectTypesForContract("Scope", groups));
    }

    [Fact]
    public void ProjectBulkImportService_WbsSequenceAndServiceModelNormalization_FollowProjectRules()
    {
        Assert.Equal(0, ProjectBulkImportService.GetMaxWbsSequenceNumber([]));
        Assert.Equal(3, ProjectBulkImportService.GetMaxWbsSequenceNumber(["WBS-01", "WBS-03", "PT001"]));

        Assert.Equal("Initial Test", ProjectBulkImportService.NormalizeScopeServiceModel("initial test"));
        Assert.Equal("Initial + 1 Re-Test", ProjectBulkImportService.NormalizeScopeServiceModel("Initial + 1 Re-test"));
        Assert.Equal("Initial + 2 Re-Tests", ProjectBulkImportService.NormalizeScopeServiceModel("Initial + 2 Re-test"));
        Assert.Equal("Initial + 3 Re-Tests", ProjectBulkImportService.NormalizeScopeServiceModel("Initial + 3 Re-test"));
        Assert.Null(ProjectBulkImportService.NormalizeScopeServiceModel("NA"));
    }

    [Fact]
    public void BulkExcelHelper_CustomValueCascadeAndSafeFormulaRead_WorkWithoutExcelEvaluation()
    {
        var bytes = BulkExcelHelper.BuildTemplateWorkbook(
            "WBS Services",
            ["Delivery Model", "Delivery Site", "Service Name", "Service ID"],
            new HashSet<string>(["Delivery Model", "Service Name"], StringComparer.OrdinalIgnoreCase),
            ["Offsite", "NA", "", ""],
            [],
            [],
            [
                new CascadingDropdown(
                    "Delivery Model",
                    "Delivery Site",
                    "DelSite_",
                    [("Offsite", ["NA"]), ("Onsite", ["Client Site"])],
                    "Delivery Site",
                    "Choose site",
                    "Help",
                    AllowCustomValue: true),
            ],
            configureWorkbook: (sheet, _, _) =>
            {
                sheet.Cell(2, 4).FormulaA1 = "WORKDAY(TODAY(), 4)";
            });

        using var ms = new MemoryStream(bytes);
        using var wb = new XLWorkbook(ms);
        var sheet = wb.Worksheet("WBS Services");
        var siteDv = sheet.DataValidations.First(dv =>
            dv.Ranges.Any(r => r.RangeAddress.FirstAddress.ColumnNumber == 2));
        Assert.Equal(XLErrorStyle.Warning, siteDv.ErrorStyle);

        // Formula with unsupported/unevaluated Excel function should read safely without throwing
        var cellText = BulkExcelHelper.ReadCell(sheet.Cell(2, 4));
        Assert.NotNull(cellText);
    }

    [Fact]
    public void ProjectBulkImportService_SubventureCascade_DependsOnCustomerName()
    {
        var clients = new List<Client>
        {
            new()
            {
                Name = "Tata",
                SubVentures =
                [
                    new SubVenture { Name = "Tata Motors" },
                    new SubVenture { Name = "Tata Consultancy" },
                    new SubVenture { Name = "Archived Div", DeletedAtUtc = DateTime.UtcNow },
                ],
            },
            new()
            {
                Name = "Reliance",
                SubVentures =
                [
                    new SubVenture { Name = "Jio Platforms" },
                ],
            },
            new()
            {
                Name = "Empty Customer",
                SubVentures = [],
            },
        };

        var subVentureGroups = ProjectBulkImportService.BuildSubVentureCascadeGroups(clients);
        Assert.Equal(2, subVentureGroups.Count);

        var projectTypeGroups = new List<(string ParentValue, IReadOnlyList<string> ChildValues)>
        {
            ("Scope", ["Short term (Ad-hoc)", "Long Term"]),
            ("Resource", ["Long Term"]),
        };

        var cascading = ProjectBulkImportService.BuildProjectTemplateCascadingDropdowns(
            subVentureGroups,
            projectTypeGroups);
        Assert.NotNull(cascading);
        Assert.Equal(2, cascading!.Count);

        var headers = new[] { "Customer Name", "Subventure Name", "Contract Type", "Project Type" };
        var bytes = BulkExcelHelper.BuildTemplateWorkbook(
            "Projects",
            headers,
            new HashSet<string>(headers, StringComparer.OrdinalIgnoreCase),
            ["Tata", "Tata Consultancy", "Scope", "Short term (Ad-hoc)"],
            [
                ("Customer Name", "Customers", ["Reliance", "Tata", "Empty Customer"]),
                ("Subventure Name", "Subventures", ["Jio Platforms", "Tata Consultancy", "Tata Motors"]),
                ("Contract Type", "ContractTypes", ["Scope", "Resource"]),
                ("Project Type", "ProjectTypes", ["Short term (Ad-hoc)", "Long Term"]),
            ],
            [],
            cascading);

        using var ms = new MemoryStream(bytes);
        using var wb = new XLWorkbook(ms);
        var sheet = wb.Worksheet("Projects");

        // Subventure Name (col B) uses =INDIRECT(...) from helper col E (headers.Length + 1)
        var svValidation = sheet.DataValidations.First(dv =>
            dv.Ranges.Any(r => r.RangeAddress.FirstAddress.ColumnNumber == 2));
        Assert.Equal(XLAllowedValues.List, svValidation.AllowedValues);
        Assert.Equal(XLErrorStyle.Stop, svValidation.ErrorStyle);
        Assert.Contains("INDIRECT(E2", svValidation.Value, StringComparison.OrdinalIgnoreCase);

        var svHelperFormula = sheet.Cell(2, headers.Length + 1).FormulaA1;
        Assert.Contains("VLOOKUP(A2", svHelperFormula, StringComparison.Ordinal);

        // Project Type (col D) still cascades from Contract Type (col C) via helper col F
        var ptValidation = sheet.DataValidations.First(dv =>
            dv.Ranges.Any(r => r.RangeAddress.FirstAddress.ColumnNumber == 4));
        Assert.Contains("INDIRECT(F2", ptValidation.Value, StringComparison.OrdinalIgnoreCase);

        // Defined ranges isolate active sub-ventures strictly per customer
        var tataVentures = wb.DefinedName("SubVent_Tata").Ranges.First().Cells().Select(c => c.GetString()).ToList();
        var relianceVentures = wb.DefinedName("SubVent_Reliance").Ranges.First().Cells().Select(c => c.GetString()).ToList();
        Assert.Equal(["Tata Consultancy", "Tata Motors"], tataVentures);
        Assert.Equal(["Jio Platforms"], relianceVentures);
    }
}


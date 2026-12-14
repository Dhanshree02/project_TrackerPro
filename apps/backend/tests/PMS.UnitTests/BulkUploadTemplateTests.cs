using ClosedXML.Excel;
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
    }
}


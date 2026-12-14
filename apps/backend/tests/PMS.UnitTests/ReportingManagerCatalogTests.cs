using PMS.API.Modules.MyTeam.DTOs;
using PMS.API.Modules.Resources.DTOs;
using PMS.API.Modules.Resources.Services;

namespace PMS.UnitTests;

public class ReportingManagerCatalogTests
{
    [Fact]
    public void BuildDisplayName_UsesFullNameWhenPresent()
    {
        var result = ReportingManagerCatalogSync.BuildDisplayName("Aarav", "Desai", "TK-0035");
        Assert.Equal("Aarav Desai", result);
    }

    [Fact]
    public void BuildDisplayName_FallsBackToEmployeeCodeWhenBlank()
    {
        var result = ReportingManagerCatalogSync.BuildDisplayName(" ", null, "TK-0035");
        Assert.Equal("TK-0035", result);
    }

    [Fact]
    public void AllocateUniqueCode_UsesEmployeeCodeWhenAvailable()
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "TK-0001" };
        var id = Guid.NewGuid();

        var code = ReportingManagerCatalogSync.AllocateUniqueCode("TK-0035", id, used);

        Assert.Equal("TK-0035", code);
    }

    [Fact]
    public void AllocateUniqueCode_AppendsSuffixWhenCodeCollides()
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "TK-0035", "TK-0035_2" };
        var id = Guid.NewGuid();

        var code = ReportingManagerCatalogSync.AllocateUniqueCode("TK-0035", id, used);

        Assert.Equal("TK-0035_3", code);
    }

    [Fact]
    public void EmployeeListItemDto_PreservesReportingManagerId()
    {
        var rmId = Guid.NewGuid();
        var item = new EmployeeListItemDto(
            Guid.NewGuid(),
            "TK-0099",
            "Test Employee",
            "test@talakunchi.com",
            "Engineering",
            "Engineer",
            "Aarav Desai",
            new DateOnly(2026, 1, 1),
            "Onsite",
            "Mumbai",
            "Permanent",
            null,
            null,
            "Active",
            DateTime.UtcNow,
            ReportingManagerId: rmId);

        Assert.Equal(rmId, item.ReportingManagerId);
    }

    [Fact]
    public void TeamMemberDto_PreservesReportingManagerId()
    {
        var rmId = Guid.NewGuid();
        var member = new TeamMemberDto(
            Guid.NewGuid(),
            "Test Member",
            "TM",
            "Engineer",
            "Engineering",
            null,
            ReportingManagerId: rmId);

        Assert.Equal(rmId, member.ReportingManagerId);
    }
}


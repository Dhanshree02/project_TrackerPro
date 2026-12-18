using PMS.API.Modules.Customers.Services;

namespace PMS.UnitTests;

public class ClientRenameCascadeTests
{
    [Theory]
    [InlineData("Acme Corp(Division 1)_NetworkPT_01", "Acme Corp", "Acme Global", "Division 1", "Division 1", "Acme Global(Division 1)_NetworkPT_01")]
    [InlineData("Acme Corp(Division 1)_NetworkPT_01", "Acme Corp", "Acme Corp", "Division 1", "Cyber Div", "Acme Corp(Cyber Div)_NetworkPT_01")]
    [InlineData("Acme Corp(Division 1)_NetworkPT_01", "Acme Corp", "Acme Global", "Division 1", "Cyber Div", "Acme Global(Cyber Div)_NetworkPT_01")]
    [InlineData("Acme Corp_Mixed_02", "Acme Corp", "Acme Global", null, null, "Acme Global_Mixed_02")]
    [InlineData("Custom Project Name", "Acme Corp", "Acme Global", "Division 1", "Cyber Div", null)]
    public void RewriteProjectNameForRename_PreservesSuffixAndUpdatesPrefixes(
        string currentProjectName,
        string oldClientName,
        string newClientName,
        string? oldSubVentureName,
        string? newSubVentureName,
        string? expected)
    {
        var result = ClientService.RewriteProjectNameForRename(
            currentProjectName,
            oldClientName,
            newClientName,
            oldSubVentureName,
            newSubVentureName);

        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData("Acme Corp", "acme corp")]
    [InlineData("  Acme Corp  ", "acme corp")]
    [InlineData("ACME CORP", "acme corp")]
    public void NormalizeClientNameKey_TrimsAndLowercases(string input, string expected)
    {
        Assert.Equal(expected, ClientService.NormalizeClientNameKey(input));
    }
}


using CnetPanel.Worker.Windows;
using CnetPanel.Shared.Platform;

namespace Tests.Integration.Windows;

public sealed class WindowsCommandLineTests
{
    [Theory]
    [InlineData("netpanel-app-sample", true)]
    [InlineData("NETPANEL-APP-123", true)]
    [InlineData("Administrator", false)]
    [InlineData("SYSTEM", false)]
    [InlineData("DOMAIN\\netpanel-app-sample", false)]
    [InlineData(".\\netpanel-app-sample", false)]
    [InlineData("netpanel-app-sample-user", false)]
    public void RunAsIdentity_AcceptsOnlyRestrictedLocalAppNames(string identity, bool expected) =>
        Assert.Equal(expected, WindowsRunAsIdentity.IsValidAppUser(identity));

    [Fact]
    public void Build_QuotesSpacesEmptyValuesQuotesAndTrailingBackslashes()
    {
        Assert.Equal(
            "\"C:\\Program Files\\app.exe\" plain \"two words\" \"a\\\"b\" \"\"",
            WindowsCommandLine.Build("C:\\Program Files\\app.exe", ["plain", "two words", "a\"b", string.Empty]));
        Assert.Equal(
            "app.exe \"C:\\path with space\\\\\"",
            WindowsCommandLine.Build("app.exe", ["C:\\path with space\\"]));
    }
}

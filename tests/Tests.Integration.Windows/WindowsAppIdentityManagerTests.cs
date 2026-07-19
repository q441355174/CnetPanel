using CnetPanel.Platform.Windows;

namespace Tests.Integration.Windows;

public sealed class WindowsAppIdentityManagerTests
{
    [Theory]
    [InlineData("Administrator")]
    [InlineData("SYSTEM")]
    [InlineData("DOMAIN\\netpanel-app-sample")]
    [InlineData("netpanel-app-sample-user")]
    public async Task EnsureCreated_RejectsUnsafeNamesBeforeNativeAccountCalls(string userName)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        await Assert.ThrowsAsync<ArgumentException>(() => new WindowsAppIdentityManager().EnsureCreatedAsync(userName, CancellationToken.None));
    }
}

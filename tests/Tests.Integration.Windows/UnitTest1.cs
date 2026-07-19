using CnetPanel.Platform.Windows;
using CnetPanel.Shared.Platform;

namespace Tests.Integration.Windows;

public sealed class WindowsPlatformSmokeTests
{
    [Fact]
    public void Adapter_IsPresentWithoutExecutingPrivilegedOperations()
    {
        var adapter = new WindowsPlatformAdapter();

        Assert.Equal(PlatformKind.Windows, adapter.PlatformKind);
    }
}

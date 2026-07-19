using CnetPanel.Platform.Linux;
using CnetPanel.Shared.Platform;

namespace Tests.Integration.Linux;

public sealed class LinuxPlatformSmokeTests
{
    [Fact]
    public void Adapter_IsPresentWithoutExecutingPrivilegedOperations()
    {
        var adapter = new LinuxPlatformAdapter();

        Assert.Equal(PlatformKind.Linux, adapter.PlatformKind);
    }
}

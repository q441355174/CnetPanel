using CnetPanel.Shared.Transport;

namespace Tests.Unit;

public sealed class GrpcChannelFactoryTests
{
    [Fact]
    public void Create_AcceptsUnixDomainSocketTransport()
    {
        var endpoint = new LocalIpcEndpoint(LocalIpcTransportKind.UnixDomainSocket, "/run/netpanel/daemon.sock");

        using var channel = GrpcChannelFactory.Create(endpoint);

        Assert.NotNull(channel);
    }

    [Fact]
    public void Create_AcceptsNamedPipeTransportOnWindows()
    {
        var endpoint = new LocalIpcEndpoint(LocalIpcTransportKind.NamedPipe, "netpanel.daemon");

        if (OperatingSystem.IsWindows())
        {
            using var channel = GrpcChannelFactory.Create(endpoint);
            Assert.NotNull(channel);
            return;
        }

        Assert.Throws<PlatformNotSupportedException>(() => GrpcChannelFactory.Create(endpoint));
    }
}

namespace CnetPanel.Shared.Transport;

public enum LocalIpcTransportKind
{
    UnixDomainSocket,
    NamedPipe,
}

public sealed record LocalIpcEndpoint(LocalIpcTransportKind TransportKind, string Address)
{
    public static LocalIpcEndpoint ForCurrentPlatform(string applicationName = "netpanel")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(applicationName);

        return OperatingSystem.IsWindows()
            ? new LocalIpcEndpoint(LocalIpcTransportKind.NamedPipe, $"{applicationName}.daemon")
            : new LocalIpcEndpoint(
                LocalIpcTransportKind.UnixDomainSocket,
                Path.Combine("/run", applicationName, "daemon.sock"));
    }
}

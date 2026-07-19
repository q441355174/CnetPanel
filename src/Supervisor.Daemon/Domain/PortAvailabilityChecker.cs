using System.Net.NetworkInformation;

namespace CnetPanel.Supervisor.Daemon.Domain;

public interface IPortAvailabilityChecker
{
    bool IsAvailable(int port);
}

public sealed class SystemPortAvailabilityChecker : IPortAvailabilityChecker
{
    public bool IsAvailable(int port) =>
        !IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(endpoint => endpoint.Port == port);
}

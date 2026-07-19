using CnetPanel.Supervisor.Daemon.Domain;

namespace Tests.Unit;

internal sealed class TestPortAvailabilityChecker(bool isAvailable = true) : IPortAvailabilityChecker
{
    public bool IsAvailable(int port) => isAvailable;
}

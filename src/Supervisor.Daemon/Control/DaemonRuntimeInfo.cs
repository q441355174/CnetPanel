namespace CnetPanel.Supervisor.Daemon.Control;

public sealed class DaemonRuntimeInfo(TimeProvider timeProvider)
{
    public DateTimeOffset StartedAtUtc { get; } = timeProvider.GetUtcNow();
}

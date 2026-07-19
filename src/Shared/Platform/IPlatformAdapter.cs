using System.Collections.Concurrent;
using System.Runtime.CompilerServices;

namespace CnetPanel.Shared.Platform;

public enum PlatformKind
{
    Linux,
    Windows,
}

public enum ManagedProcessState
{
    Stopped,
    Starting,
    Running,
    Stopping,
    Failed,
}

public enum StopMode
{
    Graceful,
    Force,
}

public sealed record AppLaunchSpec(
    string AppId,
    string ExecutablePath,
    IReadOnlyList<string> Arguments,
    string WorkingDirectory,
    string RunAsIdentity,
    string? SecretEnvironmentFile = null,
    ResourceLimits? ResourceLimits = null,
    int GracefulStopTimeoutSeconds = 30);

public sealed record ResourceLimits(int? CpuLimitPercent, int? MemoryLimitMb);

public sealed record LogCursor(string? Value);

public sealed record FirewallRule(int Port, bool AllowIpv4, bool AllowIpv6)
{
    public void Validate()
    {
        if (Port is < 1 or > 65535 || !AllowIpv4 && !AllowIpv6)
        {
            throw new ArgumentOutOfRangeException(nameof(Port), "Firewall rules require a valid TCP port and at least one address family.");
        }
    }
}

public sealed record AppIdentitySpec(string Name);

public sealed record ManagedProcess(
    string AppId,
    string PlatformResourceId,
    int MainProcessId,
    ManagedProcessState State,
    DateTimeOffset StartedAtUtc);

public sealed record PlatformLogEntry(DateTimeOffset TimestampUtc, string Text);

public sealed record PlatformMetricSample(DateTimeOffset TimestampUtc, double CpuPercent, long MemoryBytes);

public interface IPlatformAdapter
{
    PlatformKind PlatformKind { get; }

    Task<ManagedProcess> StartAppAsync(AppLaunchSpec launchSpec, CancellationToken cancellationToken);

    Task StopAppAsync(string appId, StopMode stopMode, CancellationToken cancellationToken);

    Task<IReadOnlyList<ManagedProcess>> QueryManagedAppsAsync(CancellationToken cancellationToken);

    IAsyncEnumerable<PlatformLogEntry> StreamLogsAsync(string appId, LogCursor cursor, CancellationToken cancellationToken);

    Task<PlatformMetricSample> ReadMetricsAsync(string appId, CancellationToken cancellationToken);

    Task ApplyResourceLimitsAsync(string appId, ResourceLimits limits, CancellationToken cancellationToken);

    Task OpenFirewallPortAsync(FirewallRule rule, CancellationToken cancellationToken);

    Task CreateRunAsIdentityAsync(AppIdentitySpec identitySpec, CancellationToken cancellationToken);
}

public sealed class FakePlatformAdapter : IPlatformAdapter
{
    private readonly ConcurrentDictionary<string, ManagedProcess> _processes = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, ConcurrentQueue<PlatformLogEntry>> _logs = new(StringComparer.Ordinal);

    public PlatformKind PlatformKind => OperatingSystem.IsWindows() ? PlatformKind.Windows : PlatformKind.Linux;

    public Task<ManagedProcess> StartAppAsync(AppLaunchSpec launchSpec, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(launchSpec.AppId);

        var process = new ManagedProcess(
            launchSpec.AppId,
            $"fake-{launchSpec.AppId}",
            0,
            ManagedProcessState.Running,
            DateTimeOffset.UtcNow);
        _processes[launchSpec.AppId] = process;
        GetLogs(launchSpec.AppId).Enqueue(new PlatformLogEntry(DateTimeOffset.UtcNow, "Application started."));
        return Task.FromResult(process);
    }

    public Task StopAppAsync(string appId, StopMode stopMode, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(appId);

        _processes.TryRemove(appId, out _);
        GetLogs(appId).Enqueue(new PlatformLogEntry(DateTimeOffset.UtcNow, $"Application stopped ({stopMode})."));
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<ManagedProcess>> QueryManagedAppsAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IReadOnlyList<ManagedProcess> processes = _processes.Values.OrderBy(process => process.AppId, StringComparer.Ordinal).ToArray();
        return Task.FromResult(processes);
    }

    public async IAsyncEnumerable<PlatformLogEntry> StreamLogsAsync(
        string appId,
        LogCursor cursor,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(appId);
        cancellationToken.ThrowIfCancellationRequested();

        foreach (var entry in GetLogs(appId).ToArray())
        {
            yield return entry;
            await Task.Yield();
        }
    }

    public Task<PlatformMetricSample> ReadMetricsAsync(string appId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(appId);
        var isRunning = _processes.ContainsKey(appId);
        return Task.FromResult(new PlatformMetricSample(DateTimeOffset.UtcNow, isRunning ? 1 : 0, 0));
    }

    public Task ApplyResourceLimitsAsync(string appId, ResourceLimits limits, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(appId);
        ArgumentNullException.ThrowIfNull(limits);
        return Task.CompletedTask;
    }

    public Task OpenFirewallPortAsync(FirewallRule rule, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        rule.Validate();
        return Task.CompletedTask;
    }

    public Task CreateRunAsIdentityAsync(AppIdentitySpec identitySpec, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(identitySpec.Name);
        return Task.CompletedTask;
    }

    private ConcurrentQueue<PlatformLogEntry> GetLogs(string appId) =>
        _logs.GetOrAdd(appId, static _ => new ConcurrentQueue<PlatformLogEntry>());
}

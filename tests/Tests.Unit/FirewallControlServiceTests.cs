using CnetPanel.Shared.Platform;
using CnetPanel.Supervisor.Daemon.Control;

namespace Tests.Unit;

public sealed class FirewallControlServiceTests
{
    [Fact]
    public async Task OpenAsync_ValidatesAndDelegatesRule()
    {
        var adapter = new RecordingPlatformAdapter();
        var service = new FirewallControlService(adapter);
        var rule = new FirewallRule(443, true, false);

        await service.OpenAsync(rule, CancellationToken.None);

        Assert.Equal(rule, adapter.Rule);
        Assert.Equal("tcp:443:ipv4=True:ipv6=False", FirewallControlService.BuildConfirmationTarget(rule));
    }

    [Fact]
    public async Task OpenAsync_RejectsRuleWithoutAddressFamily()
    {
        var service = new FirewallControlService(new RecordingPlatformAdapter());

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => service.OpenAsync(new FirewallRule(443, false, false), CancellationToken.None));
    }

    private sealed class RecordingPlatformAdapter : IPlatformAdapter
    {
        public FirewallRule? Rule { get; private set; }
        public PlatformKind PlatformKind => PlatformKind.Linux;
        public Task<ManagedProcess> StartAppAsync(AppLaunchSpec launchSpec, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task StopAppAsync(string appId, StopMode stopMode, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<ManagedProcess>> QueryManagedAppsAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
        public IAsyncEnumerable<PlatformLogEntry> StreamLogsAsync(string appId, LogCursor cursor, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<PlatformMetricSample> ReadMetricsAsync(string appId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task ApplyResourceLimitsAsync(string appId, ResourceLimits limits, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task CreateRunAsIdentityAsync(AppIdentitySpec identitySpec, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task OpenFirewallPortAsync(FirewallRule rule, CancellationToken cancellationToken)
        {
            Rule = rule;
            return Task.CompletedTask;
        }
    }
}

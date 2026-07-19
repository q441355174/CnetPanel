using CnetPanel.Platform.Linux;
using CnetPanel.Shared.Platform;

namespace Tests.Integration.Linux;

public sealed class LinuxPlatformAdapterTests
{
    [Fact]
    public async Task StartApp_UsesParameterizedTransientServiceWithoutScope()
    {
        var runner = new RecordingCommandRunner();
        runner.Enqueue(new CommandResult(0, string.Empty, string.Empty));
        runner.Enqueue(new CommandResult(0, "active\n123\n2026-07-17T12:00:00Z\n", string.Empty));
        var adapter = new LinuxPlatformAdapter(runner);

        var process = await adapter.StartAppAsync(new AppLaunchSpec("sample-app", "/srv/netpanel/apps/sample", ["--urls", "http://127.0.0.1:5000"], "/srv/netpanel/apps", "netpanel-sample"), CancellationToken.None);

        var start = runner.Calls[0];
        Assert.Equal("systemd-run", start.FileName);
        Assert.Contains("--unit=netpanel-app-sample-app.service", start.Arguments);
        Assert.Contains("--property=User=netpanel-sample", start.Arguments);
        Assert.DoesNotContain(start.Arguments, argument => argument.Contains("scope", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(ManagedProcessState.Running, process.State);
        Assert.Equal(123, process.MainProcessId);
    }

    [Fact]
    public async Task StartApp_UsesFixedEnvironmentFilePropertyForRuntimeSecrets()
    {
        var runner = new RecordingCommandRunner();
        runner.Enqueue(new CommandResult(0, string.Empty, string.Empty));
        runner.Enqueue(new CommandResult(0, "active\n123\n2026-07-17T12:00:00Z\n", string.Empty));
        var adapter = new LinuxPlatformAdapter(runner);

        await adapter.StartAppAsync(new AppLaunchSpec("sample-app", "/srv/netpanel/apps/sample", [], "/srv/netpanel/apps", "netpanel-sample", "/run/netpanel/app-secrets/sample-app/.env"), CancellationToken.None);

        Assert.Contains("--property=EnvironmentFile=/run/netpanel/app-secrets/sample-app/.env", runner.Calls[0].Arguments);
        Assert.DoesNotContain(runner.Calls[0].Arguments, argument => argument.StartsWith("--setenv", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task StopApp_UsesSystemctlAndForceKillIsExplicit()
    {
        var runner = new RecordingCommandRunner();
        runner.Enqueue(new CommandResult(0, string.Empty, string.Empty));
        runner.Enqueue(new CommandResult(0, string.Empty, string.Empty));
        var adapter = new LinuxPlatformAdapter(runner);

        await adapter.StopAppAsync("sample-app", StopMode.Graceful, CancellationToken.None);
        await adapter.StopAppAsync("sample-app", StopMode.Force, CancellationToken.None);

        Assert.Equal(["stop", "netpanel-app-sample-app.service"], runner.Calls[0].Arguments);
        Assert.Contains("--signal=SIGKILL", runner.Calls[1].Arguments);
    }

    [Fact]
    public async Task LogsMetricsAndLimits_UseSystemInterfaces()
    {
        var runner = new RecordingCommandRunner();
        runner.Enqueue(new CommandResult(0, "2026-07-17T12:00:00Z sample output\n", string.Empty));
        runner.Enqueue(new CommandResult(0, "1048576\n1000\n", string.Empty));
        runner.Enqueue(new CommandResult(0, string.Empty, string.Empty));
        var adapter = new LinuxPlatformAdapter(runner);

        var logs = await ToListAsync(adapter.StreamLogsAsync("sample-app", new LogCursor(null), CancellationToken.None));
        var metrics = await adapter.ReadMetricsAsync("sample-app", CancellationToken.None);
        await adapter.ApplyResourceLimitsAsync("sample-app", new ResourceLimits(50, 256), CancellationToken.None);

        Assert.Single(logs);
        Assert.Equal(DateTimeOffset.Parse("2026-07-17T12:00:00Z"), logs[0].TimestampUtc);
        Assert.Equal(1048576, metrics.MemoryBytes);
        Assert.Equal(0, metrics.CpuPercent);
        Assert.Equal("journalctl", runner.Calls[0].FileName);
        Assert.Contains("CPUQuota=50%", runner.Calls[2].Arguments);
        Assert.Contains("MemoryMax=256M", runner.Calls[2].Arguments);
    }

    [Fact]
    public async Task OpenFirewallPort_UsesFirewalldForDualStackTcpRule()
    {
        var runner = new RecordingCommandRunner();
        runner.Enqueue(new CommandResult(0, "running", string.Empty));
        runner.Enqueue(new CommandResult(0, string.Empty, string.Empty));
        runner.Enqueue(new CommandResult(0, string.Empty, string.Empty));
        runner.Enqueue(new CommandResult(0, string.Empty, string.Empty));
        var adapter = new LinuxPlatformAdapter(runner);

        await adapter.OpenFirewallPortAsync(new FirewallRule(443, true, true), CancellationToken.None);

        Assert.Equal("firewall-cmd", runner.Calls[0].FileName);
        Assert.Contains("--add-port=443/tcp", runner.Calls[1].Arguments);
        Assert.Contains(runner.Calls[2].Arguments, argument => argument.Contains("family=ipv6", StringComparison.Ordinal));
        Assert.Equal(["--reload"], runner.Calls[3].Arguments);
    }

    [Fact]
    public async Task OpenFirewallPort_UsesUfwWhenFirewalldIsUnavailable()
    {
        var runner = new RecordingCommandRunner();
        runner.Enqueue(new CommandResult(1, string.Empty, string.Empty));
        runner.Enqueue(new CommandResult(0, "Status: active", string.Empty));
        runner.Enqueue(new CommandResult(0, string.Empty, string.Empty));
        var adapter = new LinuxPlatformAdapter(runner);

        await adapter.OpenFirewallPortAsync(new FirewallRule(8443, true, false), CancellationToken.None);

        Assert.Equal("ufw", runner.Calls[1].FileName);
        Assert.Contains("0.0.0.0/0", runner.Calls[2].Arguments);
    }

    [Fact]
    public async Task OpenFirewallPort_RejectsUnsupportedBackendAndInvalidRule()
    {
        var runner = new RecordingCommandRunner();
        runner.Enqueue(new CommandResult(1, string.Empty, string.Empty));
        runner.Enqueue(new CommandResult(1, string.Empty, string.Empty));
        var adapter = new LinuxPlatformAdapter(runner);

        await Assert.ThrowsAsync<PlatformNotSupportedException>(() => adapter.OpenFirewallPortAsync(new FirewallRule(80, true, false), CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => adapter.OpenFirewallPortAsync(new FirewallRule(80, false, false), CancellationToken.None));
    }

    private static async Task<List<T>> ToListAsync<T>(IAsyncEnumerable<T> values)
    {
        var results = new List<T>();
        await foreach (var value in values)
        {
            results.Add(value);
        }

        return results;
    }

    private sealed class RecordingCommandRunner : ISystemCommandRunner
    {
        private readonly Queue<CommandResult> results = new();

        public List<(string FileName, IReadOnlyList<string> Arguments)> Calls { get; } = [];

        public void Enqueue(CommandResult result) => results.Enqueue(result);

        public Task<CommandResult> RunAsync(string fileName, IReadOnlyList<string> arguments, CancellationToken cancellationToken)
        {
            Calls.Add((fileName, arguments.ToArray()));
            return Task.FromResult(results.Dequeue());
        }
    }
}

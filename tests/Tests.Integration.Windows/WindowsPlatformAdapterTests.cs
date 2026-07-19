using System.IO.Pipes;
using System.Text;
using CnetPanel.Platform.Windows;
using CnetPanel.Shared.Platform;

namespace Tests.Integration.Windows;

public sealed class WindowsPlatformAdapterTests
{
    [Fact]
    public async Task StartAndQuery_UseWorkerStateFiles()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"netpanel-worker-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var launcher = new RecordingWorkerLauncher();
            var identityManager = new RecordingIdentityManager();
            var adapter = new WindowsPlatformAdapter(launcher, directory, new RecordingProcessInspector(123, 456), identityManager);
            var process = await adapter.StartAppAsync(new AppLaunchSpec("sample-app", Path.Combine(directory, "sample.exe"), ["--port", "5000"], directory, "netpanel-app-sample"), CancellationToken.None);
            var managed = await adapter.QueryManagedAppsAsync(CancellationToken.None);

            Assert.Equal("sample-app", launcher.Request!.AppId);
            Assert.Equal("netpanel-worker-sample-app.exe", process.PlatformResourceId);
            Assert.Single(managed);
            Assert.Null(launcher.Request.ResourceLimits);
            Assert.Equal(30, launcher.Request.GracefulStopTimeoutSeconds);
            Assert.Equal("netpanel-app-sample", identityManager.CreatedUserName);
            Assert.Equal(Path.Combine(directory, "sample.exe"), identityManager.ExecutablePath);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task Start_PropagatesValidatedStartupConstraintsToWorker()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"netpanel-worker-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var launcher = new RecordingWorkerLauncher();
            var adapter = new WindowsPlatformAdapter(launcher, directory, new RecordingIdentityManager());
            var limits = new ResourceLimits(75, 512);

            await adapter.StartAppAsync(new AppLaunchSpec("sample-app", Path.Combine(directory, "sample.exe"), [], directory, "netpanel-app-sample", ResourceLimits: limits, GracefulStopTimeoutSeconds: 45), CancellationToken.None);

            Assert.Equal(limits, launcher.Request!.ResourceLimits);
            Assert.Equal(45, launcher.Request.GracefulStopTimeoutSeconds);
            Assert.StartsWith("netpanel-worker-sample-app-", launcher.Request.ControlPipeName, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task ApplyResourceLimits_DelegatesOnlyToRunningWorker()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"netpanel-worker-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var launcher = new RecordingWorkerLauncher();
            var adapter = new WindowsPlatformAdapter(launcher, directory, new RecordingProcessInspector(123, 456), new RecordingIdentityManager());
            await adapter.StartAppAsync(new AppLaunchSpec("sample-app", Path.Combine(directory, "sample.exe"), [], directory, "netpanel-app-sample"), CancellationToken.None);
            var limits = new ResourceLimits(60, 768);

            await adapter.ApplyResourceLimitsAsync("sample-app", limits, CancellationToken.None);

            Assert.Equal(limits, launcher.AppliedLimits);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task Stop_DelegatesToWorkerWithoutDirectApplicationControl()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"netpanel-worker-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var launcher = new RecordingWorkerLauncher();
            var adapter = new WindowsPlatformAdapter(launcher, directory, new RecordingProcessInspector(123, 456), new RecordingIdentityManager());
            await adapter.StartAppAsync(new AppLaunchSpec("sample-app", Path.Combine(directory, "sample.exe"), [], directory, "netpanel-app-sample"), CancellationToken.None);

            await adapter.StopAppAsync("sample-app", StopMode.Force, CancellationToken.None);

            Assert.Equal(StopMode.Force, launcher.StopMode);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task Query_ChangesMissingWorkerToFailed()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"netpanel-worker-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var appId = "sample-app";
            var statePath = Path.Combine(directory, $"{appId}.json");
            var pipeName = $"netpanel-worker-{appId}-{Guid.NewGuid():N}";
            var state = new WindowsWorkerState(appId, 101, 202, ManagedProcessState.Running, DateTimeOffset.UtcNow, ControlPipeName: pipeName);
            await WindowsWorkerStateFile.WriteAsync(statePath, state, CancellationToken.None);
            var adapter = new WindowsPlatformAdapter(new RecordingWorkerLauncher(), directory, new RecordingProcessInspector(101), new RecordingIdentityManager());

            var processes = await adapter.QueryManagedAppsAsync(CancellationToken.None);
            var persisted = await WindowsWorkerStateFile.ReadAsync(statePath, CancellationToken.None);

            Assert.Single(processes);
            Assert.Equal(ManagedProcessState.Failed, processes[0].State);
            Assert.Equal(ManagedProcessState.Failed, persisted!.State);
            Assert.Equal(1, persisted.ExitCode);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task Query_IgnoresStateWithMismatchedFileName()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"netpanel-worker-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var state = new WindowsWorkerState("sample-app", 101, 202, ManagedProcessState.Running, DateTimeOffset.UtcNow, ControlPipeName: $"netpanel-worker-sample-app-{Guid.NewGuid():N}");
            await WindowsWorkerStateFile.WriteAsync(Path.Combine(directory, "other-app.json"), state, CancellationToken.None);
            var adapter = new WindowsPlatformAdapter(new RecordingWorkerLauncher(), directory, new RecordingProcessInspector(101, 202), new RecordingIdentityManager());

            Assert.Empty(await adapter.QueryManagedAppsAsync(CancellationToken.None));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task ReadMetrics_UsesWorkerSample()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"netpanel-worker-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var launcher = new RecordingWorkerLauncher();
            var adapter = new WindowsPlatformAdapter(launcher, directory, new RecordingProcessInspector(123, 456), new RecordingIdentityManager());
            await adapter.StartAppAsync(new AppLaunchSpec("sample-app", Path.Combine(directory, "sample.exe"), [], directory, "netpanel-app-sample"), CancellationToken.None);

            var metrics = await adapter.ReadMetricsAsync("sample-app", CancellationToken.None);

            Assert.Equal(123_456, metrics.MemoryBytes);
            Assert.Equal(0, metrics.CpuPercent);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task StreamLogs_ReturnsOnlyMatchingWorkerEventsInTimestampOrder()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"netpanel-worker-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var appId = "sample-app";
            var pipeName = $"netpanel-worker-{appId}-{Guid.NewGuid():N}";
            var state = new WindowsWorkerState(appId, 101, 202, ManagedProcessState.Running, DateTimeOffset.UtcNow, ControlPipeName: pipeName);
            await WindowsWorkerStateFile.WriteAsync(Path.Combine(directory, $"{appId}.json"), state, CancellationToken.None);
            var reader = new RecordingEventLogReader(
            [
                new WindowsEventLogRecord(DateTimeOffset.UnixEpoch.AddSeconds(2), WindowsWorkerEventLogParser.Source, "app=sample-app stream=stderr second"),
                new WindowsEventLogRecord(DateTimeOffset.UnixEpoch, WindowsWorkerEventLogParser.Source, "app=sample-app stream=stdout first"),
                new WindowsEventLogRecord(DateTimeOffset.UnixEpoch.AddSeconds(1), WindowsWorkerEventLogParser.Source, "app=other-app stream=stdout excluded"),
                new WindowsEventLogRecord(DateTimeOffset.UnixEpoch.AddSeconds(3), "OtherSource", "app=sample-app stream=stdout excluded"),
            ]);
            var adapter = new WindowsPlatformAdapter(new RecordingWorkerLauncher(), directory, new RecordingProcessInspector(101, 202), reader, new RecordingIdentityManager());

            var entries = new List<PlatformLogEntry>();
            await foreach (var entry in adapter.StreamLogsAsync(appId, new LogCursor(null), CancellationToken.None))
            {
                entries.Add(entry);
            }

            Assert.Equal(["first", "second"], entries.Select(entry => entry.Text));
            Assert.Equal(500, reader.MaximumEntries);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task Stop_UsesWorkerControlPipeInsteadOfKillingWorker()
    {
        var pipeName = $"netpanel-worker-sample-app-{Guid.NewGuid():N}";
        var received = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var server = Task.Run(async () =>
        {
            using var pipe = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            await pipe.WaitForConnectionAsync();
            using var reader = new StreamReader(pipe, Encoding.UTF8, false, 1024, leaveOpen: true);
            await using var writer = new StreamWriter(pipe, new UTF8Encoding(false), 1024, leaveOpen: true) { AutoFlush = true };
            received.TrySetResult(await reader.ReadLineAsync() ?? string.Empty);
            await writer.WriteLineAsync("accepted");
        });
        var launcher = new ProcessWindowsWorkerLauncher("unused-worker.exe");
        var state = new WindowsWorkerState("sample-app", 0, 0, ManagedProcessState.Running, DateTimeOffset.UtcNow, ControlPipeName: pipeName);

        await launcher.StopAsync(state, StopMode.Graceful, CancellationToken.None);
        await server;

        Assert.Equal("graceful", await received.Task);
    }

    [Fact]
    public async Task StateFiles_AreWrittenAtomicallyAndReadBack()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"netpanel-worker-tests-{Guid.NewGuid():N}");
        var path = Path.Combine(directory, "sample.json");
        try
        {
            var state = new WindowsWorkerState("sample-app", 100, 200, ManagedProcessState.Running, DateTimeOffset.UtcNow);
            await WindowsWorkerStateFile.WriteAsync(path, state, CancellationToken.None);
            var read = await WindowsWorkerStateFile.ReadAsync(path, CancellationToken.None);

            Assert.Equal(state, read);
            Assert.False(File.Exists(path + ".tmp"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task OpenFirewallPort_DelegatesValidatedRule()
    {
        var firewall = new RecordingFirewallManager();
        var adapter = new WindowsPlatformAdapter(new RecordingWorkerLauncher(), Path.GetTempPath(), new RecordingProcessInspector(), new RecordingEventLogReader([]), new RecordingIdentityManager(), firewall);
        var rule = new FirewallRule(443, true, false);

        await adapter.OpenFirewallPortAsync(rule, CancellationToken.None);

        Assert.Equal(rule, firewall.Rule);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => adapter.OpenFirewallPortAsync(new FirewallRule(443, false, false), CancellationToken.None));
    }

    private sealed class RecordingFirewallManager : IWindowsFirewallManager
    {
        public FirewallRule? Rule { get; private set; }

        public Task OpenTcpPortAsync(FirewallRule rule, CancellationToken cancellationToken)
        {
            rule.Validate();
            Rule = rule;
            return Task.CompletedTask;
        }
    }

    private sealed class RecordingEventLogReader(IReadOnlyList<WindowsEventLogRecord> records) : IWindowsEventLogReader
    {
        public int MaximumEntries { get; private set; }

        public IReadOnlyList<WindowsEventLogRecord> ReadRecent(int maximumEntries)
        {
            MaximumEntries = maximumEntries;
            return records;
        }
    }

    private sealed class RecordingProcessInspector(params int[] runningProcessIds) : IWindowsProcessInspector
    {
        private readonly HashSet<int> runningProcessIds = runningProcessIds.ToHashSet();

        public bool IsRunning(int processId) => runningProcessIds.Contains(processId);
    }

    private sealed class RecordingIdentityManager : IWindowsAppIdentityManager
    {
        public string? CreatedUserName { get; private set; }
        public string? ExecutablePath { get; private set; }

        public Task EnsureCreatedAsync(string userName, CancellationToken cancellationToken)
        {
            CreatedUserName = userName;
            return Task.CompletedTask;
        }

        public Task GrantLaunchAccessAsync(string userName, string executablePath, string workingDirectory, CancellationToken cancellationToken)
        {
            ExecutablePath = executablePath;
            return Task.CompletedTask;
        }
    }

    private sealed class RecordingWorkerLauncher : IWindowsWorkerLauncher
    {
        public WindowsWorkerLaunchRequest? Request { get; private set; }

        public StopMode? StopMode { get; private set; }

        public ResourceLimits? AppliedLimits { get; private set; }

        public async Task<WindowsWorkerState> StartAsync(WindowsWorkerLaunchRequest request, CancellationToken cancellationToken)
        {
            Request = request;
            var state = new WindowsWorkerState(request.AppId, 123, 456, ManagedProcessState.Running, DateTimeOffset.UtcNow, GracefulStopTimeoutSeconds: request.GracefulStopTimeoutSeconds, ControlPipeName: request.ControlPipeName);
            await WindowsWorkerStateFile.WriteAsync(request.StateFilePath, state, cancellationToken);
            return state;
        }

        public Task StopAsync(WindowsWorkerState state, StopMode stopMode, CancellationToken cancellationToken)
        {
            StopMode = stopMode;
            return Task.CompletedTask;
        }

        public Task ApplyResourceLimitsAsync(WindowsWorkerState state, ResourceLimits limits, CancellationToken cancellationToken)
        {
            AppliedLimits = limits;
            return Task.CompletedTask;
        }

        public Task<WindowsWorkerMetricSample> ReadMetricsAsync(WindowsWorkerState state, CancellationToken cancellationToken) =>
            Task.FromResult(new WindowsWorkerMetricSample(1_000_000, 123_456));
    }
}

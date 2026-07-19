using System.Collections.Concurrent;
using CnetPanel.Shared.Platform;
using CnetPanel.Supervisor.Daemon.Control;
using CnetPanel.Supervisor.Daemon.Data;
using CnetPanel.Supervisor.Daemon.Domain;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;

namespace Tests.Unit;

public sealed class AppReconciliationServiceTests : IAsyncLifetime
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), $"netpanel-reconciliation-tests-{Guid.NewGuid():N}");
    private readonly string applicationRoot;
    private readonly TestDbContextFactory factory;

    public AppReconciliationServiceTests()
    {
        applicationRoot = Path.Combine(directory, "apps");
        Directory.CreateDirectory(applicationRoot);
        var options = new DbContextOptionsBuilder<NetPanelDbContext>().UseSqlite($"Data Source={Path.Combine(directory, "netpanel.db")}").Options;
        factory = new TestDbContextFactory(options);
    }

    public async Task InitializeAsync() =>
        await new DatabaseInitializer(factory, NullLogger<DatabaseInitializer>.Instance).InitializeAsync(CancellationToken.None);

    public Task DisposeAsync()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(directory, recursive: true);
        return Task.CompletedTask;
    }

    [Fact]
    public async Task Reconcile_ClaimsRunningAppsRestoresMissingAppsStopsDisabledAndOrphansWithinLimit()
    {
        var claimedApp = await AddAppAsync("claimed", enabled: true);
        var missingApp = await AddAppAsync("missing", enabled: true);
        var disabledApp = await AddAppAsync("disabled", enabled: false);
        var adapter = new TrackingPlatformAdapter();
        await adapter.StartAppAsync(ToLaunchSpec(claimedApp), CancellationToken.None);
        await adapter.StartAppAsync(ToLaunchSpec(disabledApp), CancellationToken.None);
        // Orphan: managed process with no configuration row.
        await adapter.StartAppAsync(new AppLaunchSpec("orphan-app", Path.Combine(applicationRoot, "orphan"), [], applicationRoot, "netpanel-app"), CancellationToken.None);
        var service = CreateService(adapter, maximumConcurrentStarts: 1);

        var result = await service.ReconcileAsync(CancellationToken.None);

        Assert.Equal(1, result.StartedCount);
        Assert.Equal(2, result.StoppedCount); // disabled + orphan
        Assert.Empty(result.FailedAppIds);
        Assert.Equal(1, adapter.MaximumConcurrentStarts);
        var managedIds = (await adapter.QueryManagedAppsAsync(CancellationToken.None)).Select(process => process.AppId).ToArray();
        Assert.Equal(
            new[] { claimedApp.Id.ToString("D"), missingApp.Id.ToString("D") }.OrderBy(id => id, StringComparer.Ordinal),
            managedIds.OrderBy(id => id, StringComparer.Ordinal));
        Assert.DoesNotContain(managedIds, id => id == disabledApp.Id.ToString("D"));
        Assert.DoesNotContain(managedIds, id => id == "orphan-app");
    }

    [Fact]
    public async Task Reconcile_DoesNotRestartAlreadyRunningEnabledApp()
    {
        var runningApp = await AddAppAsync("running", enabled: true);
        var adapter = new TrackingPlatformAdapter();
        await adapter.StartAppAsync(ToLaunchSpec(runningApp), CancellationToken.None);
        var startsBeforeReconcile = adapter.StartCallCount;
        var service = CreateService(adapter, maximumConcurrentStarts: 2);

        var result = await service.ReconcileAsync(CancellationToken.None);

        Assert.Equal(0, result.StartedCount);
        Assert.Equal(0, result.StoppedCount);
        Assert.Equal(startsBeforeReconcile, adapter.StartCallCount);
        Assert.Contains((await adapter.QueryManagedAppsAsync(CancellationToken.None)), process => process.AppId == runningApp.Id.ToString("D"));
    }

    [Fact]
    public async Task Reconcile_IsolatesFailedApplicationStarts()
    {
        var failedApp = await AddAppAsync("failed", enabled: true);
        var healthyApp = await AddAppAsync("healthy", enabled: true);
        var adapter = new TrackingPlatformAdapter([failedApp.Id.ToString("D")]);
        var service = CreateService(adapter, maximumConcurrentStarts: 2);

        var result = await service.ReconcileAsync(CancellationToken.None);

        Assert.Equal(1, result.StartedCount);
        Assert.Equal([failedApp.Id.ToString("D")], result.FailedAppIds);
        var managed = await adapter.QueryManagedAppsAsync(CancellationToken.None);
        Assert.Contains(managed, process => process.AppId == healthyApp.Id.ToString("D"));
    }

    private AppReconciliationService CreateService(TrackingPlatformAdapter adapter, int maximumConcurrentStarts) => new(
        factory,
        adapter,
        new AppControlService(factory, adapter, new RuntimeSecretMaterializer(new TestSecretProtector(), new RuntimeSecretOptions(Path.Combine(directory, "run"))), new AppLifecycleLock(), new TestPortAvailabilityChecker()),
        new AppReconciliationOptions(maximumConcurrentStarts, TimeSpan.FromSeconds(30)));

    private async Task<ManagedApp> AddAppAsync(string name, bool enabled)
    {
        var app = new ManagedApp
        {
            Id = Guid.NewGuid(),
            Version = 1,
            Name = name,
            Enabled = enabled,
            ExecPath = Path.Combine(applicationRoot, name),
            WorkingDirectory = applicationRoot,
            RunAsUser = "netpanel-app",
            ListenPort = 5000 + name[0],
            UpstreamTarget = $"127.0.0.1:{5000 + name[0]}",
        };
        await using var context = await factory.CreateDbContextAsync();
        context.Apps.Add(app);
        await context.SaveChangesAsync();
        return app;
    }

    private static AppLaunchSpec ToLaunchSpec(ManagedApp app) => new(app.Id.ToString("D"), app.ExecPath, [], app.WorkingDirectory, app.RunAsUser);

    private sealed class TestDbContextFactory(DbContextOptions<NetPanelDbContext> options) : IDbContextFactory<NetPanelDbContext>
    {
        public NetPanelDbContext CreateDbContext() => new(options);
        public Task<NetPanelDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default) => Task.FromResult(CreateDbContext());
    }

    private sealed class TestSecretProtector : ISecretProtector
    {
        public byte[] Protect(string plaintext) => [];
        public string Unprotect(byte[] ciphertext) => string.Empty;
    }

    private sealed class TrackingPlatformAdapter(IReadOnlyList<string>? failingAppIds = null) : IPlatformAdapter
    {
        private readonly ConcurrentDictionary<string, ManagedProcess> processes = new(StringComparer.Ordinal);
        private readonly HashSet<string> failingIds = (failingAppIds ?? []).ToHashSet(StringComparer.Ordinal);
        private int concurrentStarts;

        public int MaximumConcurrentStarts { get; private set; }
        public int StartCallCount { get; private set; }
        public PlatformKind PlatformKind => PlatformKind.Linux;

        public async Task<ManagedProcess> StartAppAsync(AppLaunchSpec launchSpec, CancellationToken cancellationToken)
        {
            var concurrent = Interlocked.Increment(ref concurrentStarts);
            MaximumConcurrentStarts = Math.Max(MaximumConcurrentStarts, concurrent);
            try
            {
                await Task.Delay(20, cancellationToken);
                if (failingIds.Contains(launchSpec.AppId))
                {
                    throw new InvalidOperationException("Start failed.");
                }

                StartCallCount++;
                var process = new ManagedProcess(launchSpec.AppId, $"test-{launchSpec.AppId}", 0, ManagedProcessState.Running, DateTimeOffset.UtcNow);
                processes[launchSpec.AppId] = process;
                return process;
            }
            finally
            {
                Interlocked.Decrement(ref concurrentStarts);
            }
        }

        public Task StopAppAsync(string appId, StopMode stopMode, CancellationToken cancellationToken)
        {
            processes.TryRemove(appId, out _);
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<ManagedProcess>> QueryManagedAppsAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ManagedProcess>>(processes.Values.OrderBy(process => process.AppId, StringComparer.Ordinal).ToArray());

        public async IAsyncEnumerable<PlatformLogEntry> StreamLogsAsync(string appId, LogCursor cursor, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
        {
            await Task.CompletedTask;
            yield break;
        }

        public Task<PlatformMetricSample> ReadMetricsAsync(string appId, CancellationToken cancellationToken) => Task.FromResult(new PlatformMetricSample(DateTimeOffset.UtcNow, 0, 0));
        public Task ApplyResourceLimitsAsync(string appId, ResourceLimits limits, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task OpenFirewallPortAsync(FirewallRule rule, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task CreateRunAsIdentityAsync(AppIdentitySpec identitySpec, CancellationToken cancellationToken) => Task.CompletedTask;
    }
}

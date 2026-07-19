using CnetPanel.Shared.Platform;
using CnetPanel.Supervisor.Daemon.Control;
using CnetPanel.Supervisor.Daemon.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Tests.Unit;

public sealed class AppReadinessMonitoringServiceTests : IAsyncLifetime
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), $"netpanel-readiness-tests-{Guid.NewGuid():N}");
    private readonly TestDbContextFactory factory;
    private readonly FakePlatformAdapter adapter = new();
    private readonly RecordingCaddyRunner caddyRunner = new();
    private readonly Guid appId = Guid.NewGuid();

    public AppReadinessMonitoringServiceTests()
    {
        Directory.CreateDirectory(directory);
        factory = new TestDbContextFactory(new DbContextOptionsBuilder<NetPanelDbContext>().UseSqlite($"Data Source={Path.Combine(directory, "netpanel.db")}").Options);
    }

    public async Task InitializeAsync()
    {
        await using var context = await factory.CreateDbContextAsync();
        await context.Database.EnsureCreatedAsync();
        var app = new ManagedApp
        {
            Id = appId,
            Version = 1,
            Name = "website",
            Type = ManagedAppType.Website,
            Enabled = true,
            ExecPath = Path.Combine(directory, "app"),
            WorkingDirectory = directory,
            ArgumentsJson = "[]",
            RunAsUser = "netpanel-app",
            ListenPort = 5000,
            UpstreamTarget = "127.0.0.1:5000",
            ReadinessFailureThreshold = 2,
        };
        app.Domains.Add(new CnetPanel.Supervisor.Daemon.Data.AppDomain { Domain = "example.test" });
        app.RuntimeState = new AppRuntimeState { AppId = app.Id, UnitName = "test", LastState = RuntimeState.Starting };
        context.Apps.Add(app);
        await context.SaveChangesAsync();
        await adapter.StartAppAsync(new AppLaunchSpec(appId.ToString("D"), app.ExecPath, [], directory, app.RunAsUser), CancellationToken.None);
    }

    public Task DisposeAsync()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(directory, recursive: true);
        return Task.CompletedTask;
    }

    [Fact]
    public async Task Monitor_FirstSuccessMarksRunningAndPublishesProxyOnlyOnce()
    {
        var service = CreateService([true, true]);

        var first = await service.MonitorAsync(CancellationToken.None);
        var second = await service.MonitorAsync(CancellationToken.None);

        Assert.Equal(1, first.ReadyCount);
        Assert.True(first.ProxyPublished);
        Assert.Equal(0, second.ReadyCount);
        Assert.False(second.ProxyPublished);
        Assert.Equal(2, caddyRunner.Calls.Count);
        await AssertStateAsync(RuntimeState.Running);
    }

    [Fact]
    public async Task Monitor_OnlyRemovesRouteAfterConfiguredFailureThreshold()
    {
        var service = CreateService([false, false]);

        var first = await service.MonitorAsync(CancellationToken.None);
        var second = await service.MonitorAsync(CancellationToken.None);

        Assert.Equal(0, first.FailedCount);
        Assert.False(first.ProxyPublished);
        Assert.Equal(1, second.FailedCount);
        Assert.True(second.ProxyPublished);
        Assert.Equal(2, caddyRunner.Calls.Count);
        await AssertStateAsync(RuntimeState.Failed);
    }

    private AppReadinessMonitoringService CreateService(IEnumerable<bool> results) => new(
        factory,
        adapter,
        new SequenceReadinessProbe(results),
        new CaddyConfigurationService(factory, caddyRunner, new CaddyConfigurationOptions(Path.Combine(directory, "Caddyfile"))));

    private async Task AssertStateAsync(RuntimeState expected)
    {
        await using var context = await factory.CreateDbContextAsync();
        var state = await context.AppRuntimeStates.SingleAsync(candidate => candidate.AppId == appId);
        Assert.Equal(expected, state.LastState);
    }

    private sealed class TestDbContextFactory(DbContextOptions<NetPanelDbContext> options) : IDbContextFactory<NetPanelDbContext>
    {
        public NetPanelDbContext CreateDbContext() => new(options);
        public Task<NetPanelDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default) => Task.FromResult(CreateDbContext());
    }

    private sealed class SequenceReadinessProbe(IEnumerable<bool> results) : IReadinessProbe
    {
        private readonly Queue<bool> values = new(results);
        public Task<bool> IsReadyAsync(string upstreamTarget, string? healthCheckUrl, CancellationToken cancellationToken) => Task.FromResult(values.Dequeue());
    }

    private sealed class RecordingCaddyRunner : ICaddyCommandRunner
    {
        public List<IReadOnlyList<string>> Calls { get; } = [];
        public Task<CaddyCommandResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
        {
            Calls.Add(arguments.ToArray());
            return Task.FromResult(new CaddyCommandResult(0, string.Empty));
        }
    }
}

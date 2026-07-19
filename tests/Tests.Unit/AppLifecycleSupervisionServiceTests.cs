using CnetPanel.Shared.Platform;
using CnetPanel.Supervisor.Daemon.Control;
using CnetPanel.Supervisor.Daemon.Data;
using CnetPanel.Supervisor.Daemon.Domain;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Tests.Unit;

public sealed class AppLifecycleSupervisionServiceTests : IAsyncLifetime
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), $"netpanel-lifecycle-tests-{Guid.NewGuid():N}");
    private readonly TestDbContextFactory factory;
    private readonly FakePlatformAdapter adapter = new();
    private readonly RecordingCaddyRunner caddyRunner = new();
    private readonly FakeTimeProvider clock = new(DateTimeOffset.UtcNow);

    public AppLifecycleSupervisionServiceTests()
    {
        Directory.CreateDirectory(directory);
        factory = new TestDbContextFactory(new DbContextOptionsBuilder<NetPanelDbContext>().UseSqlite($"Data Source={Path.Combine(directory, "netpanel.db")}").Options);
    }

    public async Task InitializeAsync()
    {
        await using var context = await factory.CreateDbContextAsync();
        await context.Database.EnsureCreatedAsync();
    }

    public Task DisposeAsync()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(directory, recursive: true);
        return Task.CompletedTask;
    }

    [Fact]
    public async Task Supervise_MissingOnFailureAppEntersBackoffThenRestartsWhenDue()
    {
        var app = await AddAppAsync(ManagedAppRestartPolicy.OnFailure, RuntimeState.Running, restartCount: 0);
        var service = CreateService();

        var crashed = await service.SuperviseAsync(CancellationToken.None);
        var waiting = await service.SuperviseAsync(CancellationToken.None);
        clock.Advance(TimeSpan.FromSeconds(1));
        var restarted = await service.SuperviseAsync(CancellationToken.None);

        Assert.Equal(1, crashed.BackoffCount);
        Assert.Equal(0, waiting.RestartedCount);
        Assert.Equal(1, restarted.RestartedCount);
        await AssertStateAsync(app.Id, RuntimeState.Starting, restartCount: 1);
    }

    [Fact]
    public async Task Supervise_MissingNeverRestartAppStopsWithoutRestart()
    {
        var app = await AddAppAsync(ManagedAppRestartPolicy.Never, RuntimeState.Running, restartCount: 0);

        var result = await CreateService().SuperviseAsync(CancellationToken.None);

        Assert.Equal(0, result.BackoffCount);
        Assert.Equal(0, result.FailedCount);
        await AssertStateAsync(app.Id, RuntimeState.Stopped, restartCount: 0);
    }

    [Fact]
    public async Task Supervise_RestartLimitMarksWebsiteFailedAndPublishesUnavailableRoute()
    {
        var app = await AddAppAsync(ManagedAppRestartPolicy.OnFailure, RuntimeState.Running, restartCount: 2, website: true, maxRestarts: 2);

        var result = await CreateService().SuperviseAsync(CancellationToken.None);

        Assert.Equal(1, result.FailedCount);
        Assert.True(result.ProxyPublished);
        Assert.Equal(2, caddyRunner.Calls.Count);
        await AssertStateAsync(app.Id, RuntimeState.Failed, restartCount: 2);
    }

    private AppLifecycleSupervisionService CreateService() => new(
        factory,
        adapter,
        new AppControlService(factory, adapter, new RuntimeSecretMaterializer(new TestSecretProtector(), new RuntimeSecretOptions(Path.Combine(directory, "run"))), new AppLifecycleLock(), new TestPortAvailabilityChecker()),
        new AppLifecycleStateMachine(),
        new CaddyConfigurationService(factory, caddyRunner, new CaddyConfigurationOptions(Path.Combine(directory, "Caddyfile"))),
        clock);

    private async Task<ManagedApp> AddAppAsync(ManagedAppRestartPolicy policy, RuntimeState state, int restartCount, bool website = false, int maxRestarts = 3)
    {
        var app = new ManagedApp
        {
            Id = Guid.NewGuid(),
            Version = 1,
            Name = Guid.NewGuid().ToString("N"),
            Type = website ? ManagedAppType.Website : ManagedAppType.Service,
            Enabled = true,
            ExecPath = Path.Combine(directory, "app"),
            WorkingDirectory = directory,
            ArgumentsJson = "[]",
            RunAsUser = "netpanel-app",
            ListenPort = 5000 + restartCount + (website ? 100 : 0),
            UpstreamTarget = $"127.0.0.1:{5000 + restartCount + (website ? 100 : 0)}",
            RestartPolicy = policy,
            MaxRestarts = maxRestarts,
            RestartBackoffBaseMs = 1000,
            RestartBackoffMaxMs = 60000,
            ReadinessFailureThreshold = 3,
        };
        if (website)
        {
            app.Domains.Add(new CnetPanel.Supervisor.Daemon.Data.AppDomain { Domain = "example.test" });
        }

        app.RuntimeState = new AppRuntimeState
        {
            AppId = app.Id,
            UnitName = "test",
            LastState = state,
            RestartCount = restartCount,
            LastReadyAtUtc = clock.GetUtcNow().Subtract(TimeSpan.FromSeconds(10)),
        };
        await using var context = await factory.CreateDbContextAsync();
        context.Apps.Add(app);
        await context.SaveChangesAsync();
        return app;
    }

    private async Task AssertStateAsync(Guid appId, RuntimeState state, int restartCount)
    {
        await using var context = await factory.CreateDbContextAsync();
        var runtime = await context.AppRuntimeStates.SingleAsync(candidate => candidate.AppId == appId);
        Assert.Equal(state, runtime.LastState);
        Assert.Equal(restartCount, runtime.RestartCount);
    }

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

    private sealed class RecordingCaddyRunner : ICaddyCommandRunner
    {
        public List<IReadOnlyList<string>> Calls { get; } = [];
        public Task<CaddyCommandResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
        {
            Calls.Add(arguments.ToArray());
            return Task.FromResult(new CaddyCommandResult(0, string.Empty));
        }
    }

    private sealed class FakeTimeProvider(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset current = now;
        public override DateTimeOffset GetUtcNow() => current;
        public void Advance(TimeSpan duration) => current = current.Add(duration);
    }
}

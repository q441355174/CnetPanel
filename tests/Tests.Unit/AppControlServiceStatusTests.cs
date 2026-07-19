using CnetPanel.Shared.Platform;
using CnetPanel.Supervisor.Daemon.Control;
using CnetPanel.Supervisor.Daemon.Data;
using CnetPanel.Supervisor.Daemon.Domain;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Tests.Unit;

public sealed class AppControlServiceStatusTests : IAsyncLifetime
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), $"netpanel-status-tests-{Guid.NewGuid():N}");
    private TestDbContextFactory factory = null!;

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(directory);
        factory = new TestDbContextFactory(new DbContextOptionsBuilder<NetPanelDbContext>()
            .UseSqlite($"Data Source={Path.Combine(directory, "netpanel.db")}").Options);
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
    public async Task GetStatus_PreservesPersistedRestartMetadataForRunningProcess()
    {
        var appId = Guid.NewGuid();
        await using (var context = await factory.CreateDbContextAsync())
        {
            context.Apps.Add(new ManagedApp
            {
                Id = appId,
                Version = 1,
                Name = "status-app",
                Enabled = true,
                ExecPath = "/apps/status-app",
                WorkingDirectory = "/apps",
                RunAsUser = "netpanel-app",
                ListenPort = 5000,
                UpstreamTarget = "127.0.0.1:5000",
                RuntimeState = new AppRuntimeState
                {
                    AppId = appId,
                    LastState = RuntimeState.Running,
                    RestartCount = 3,
                    LastExitCode = 17,
                    LastReadyAtUtc = DateTimeOffset.UtcNow.AddMinutes(-1),
                },
            });
            await context.SaveChangesAsync();
        }

        var adapter = new FakePlatformAdapter();
        await adapter.StartAppAsync(new AppLaunchSpec(appId.ToString("D"), "/apps/status-app", [], "/apps", "netpanel-app"), CancellationToken.None);
        var service = new AppControlService(
            factory,
            adapter,
            new RuntimeSecretMaterializer(new TestSecretProtector(), new RuntimeSecretOptions(Path.Combine(directory, "run"))),
            new AppLifecycleLock(),
            new TestPortAvailabilityChecker(),
            caddyConfigurationService: null);

        var status = await service.GetStatusAsync(appId, CancellationToken.None);

        Assert.NotNull(status);
        Assert.Equal(3, status.RestartCount);
        Assert.Equal(17, status.LastExitCode);
        Assert.NotNull(status.LastReadyAtUtc);
    }

    [Fact]
    public async Task Start_RejectsUnavailablePortBeforeLaunching()
    {
        var appId = Guid.NewGuid();
        await using (var context = await factory.CreateDbContextAsync())
        {
            context.Apps.Add(new ManagedApp
            {
                Id = appId,
                Version = 1,
                Name = "occupied-port-app",
                Enabled = true,
                ExecPath = "/apps/occupied-port-app",
                WorkingDirectory = "/apps",
                RunAsUser = "netpanel-app",
                ListenPort = 5001,
                UpstreamTarget = "127.0.0.1:5001",
            });
            await context.SaveChangesAsync();
        }

        var adapter = new FakePlatformAdapter();
        var service = new AppControlService(
            factory,
            adapter,
            new RuntimeSecretMaterializer(new TestSecretProtector(), new RuntimeSecretOptions(Path.Combine(directory, "run"))),
            new AppLifecycleLock(),
            new TestPortAvailabilityChecker(isAvailable: false),
            caddyConfigurationService: null);

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.StartAsync(appId, CancellationToken.None));
        Assert.Empty(await adapter.QueryManagedAppsAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Start_PublishesProxyConfigurationForWebsiteApplications()
    {
        var appId = Guid.NewGuid();
        await using (var context = await factory.CreateDbContextAsync())
        {
            context.Apps.Add(new ManagedApp
            {
                Id = appId,
                Version = 1,
                Name = "website-app",
                Type = ManagedAppType.Website,
                Enabled = true,
                ExecPath = "/apps/website-app",
                WorkingDirectory = "/apps",
                ArgumentsJson = "[]",
                RunAsUser = "netpanel-app",
                ListenPort = 5002,
                UpstreamTarget = "127.0.0.1:5002",
                EnableHttps = false,
            });
            await context.SaveChangesAsync();
        }

        var adapter = new FakePlatformAdapter();
        var caddyRunner = new RecordingCaddyRunner();
        var service = new AppControlService(
            factory,
            adapter,
            new RuntimeSecretMaterializer(new TestSecretProtector(), new RuntimeSecretOptions(Path.Combine(directory, "run"))),
            new AppLifecycleLock(),
            new TestPortAvailabilityChecker(),
            new CaddyConfigurationService(factory, caddyRunner, new CaddyConfigurationOptions(Path.Combine(directory, "Caddyfile"))));

        await service.StartAsync(appId, CancellationToken.None);

        Assert.Contains(caddyRunner.Calls, call => call.Count > 0 && call[0] == "validate");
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
}

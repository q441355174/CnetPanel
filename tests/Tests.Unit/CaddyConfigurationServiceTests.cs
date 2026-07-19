using CnetPanel.Supervisor.Daemon.Control;
using Microsoft.Data.Sqlite;
using CnetPanel.Supervisor.Daemon.Data;
using Microsoft.EntityFrameworkCore;

namespace Tests.Unit;

public sealed class CaddyConfigurationServiceTests : IAsyncLifetime
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), $"netpanel-caddy-tests-{Guid.NewGuid():N}");
    private readonly TestDbContextFactory factory;
    private readonly RecordingCaddyRunner runner = new();
    private readonly string configurationPath;

    public CaddyConfigurationServiceTests()
    {
        Directory.CreateDirectory(directory);
        configurationPath = Path.Combine(directory, "Caddyfile");
        factory = new TestDbContextFactory(new DbContextOptionsBuilder<NetPanelDbContext>().UseSqlite($"Data Source={Path.Combine(directory, "netpanel.db")}").Options);
    }

    public async Task InitializeAsync()
    {
        await using var context = await factory.CreateDbContextAsync();
        await context.Database.EnsureCreatedAsync();
        var app = new ManagedApp
        {
            Id = Guid.NewGuid(),
            Name = "website",
            Type = ManagedAppType.Website,
            Enabled = true,
            ExecPath = Path.Combine(directory, "app"),
            WorkingDirectory = directory,
            ArgumentsJson = "[]",
            RunAsUser = "netpanel-app",
            ListenPort = 5000,
            UpstreamTarget = "127.0.0.1:5000",
            EnableHttps = false,
        };
        app.Domains.Add(new CnetPanel.Supervisor.Daemon.Data.AppDomain { Domain = "example.test" });
        app.RuntimeState = new AppRuntimeState { AppId = app.Id, UnitName = "test", LastState = RuntimeState.Running };
        context.Apps.Add(app);
        await context.SaveChangesAsync();
    }

    public Task DisposeAsync()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(directory, recursive: true);
        return Task.CompletedTask;
    }

    [Fact]
    public async Task GenerateConfiguration_OnlyRoutesReadyWebsites()
    {
        var service = CreateService();

        var configuration = await service.GenerateConfigurationAsync(CancellationToken.None);

        Assert.Contains("http://example.test", configuration, StringComparison.Ordinal);
        Assert.Contains("reverse_proxy 127.0.0.1:5000", configuration, StringComparison.Ordinal);
        Assert.DoesNotContain("localhost", configuration, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task GenerateConfiguration_UsesMaintenanceResponseWhenWebsiteIsNotReady()
    {
        await using (var context = await factory.CreateDbContextAsync())
        {
            var app = await context.Apps.Include(candidate => candidate.RuntimeState).SingleAsync();
            app.RuntimeState!.LastState = RuntimeState.Starting;
            app.UnavailableRouteMode = UnavailableRouteMode.Maintenance;
            await context.SaveChangesAsync();
        }

        var configuration = await CreateService().GenerateConfigurationAsync(CancellationToken.None);

        Assert.Contains("http://example.test", configuration, StringComparison.Ordinal);
        Assert.Contains("respond \"Service unavailable\" 503", configuration, StringComparison.Ordinal);
        Assert.DoesNotContain("reverse_proxy", configuration, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Publish_ValidatesThenAtomicallyReplacesAndReloads()
    {
        var service = CreateService();

        await service.PublishAsync(CancellationToken.None);

        Assert.True(File.Exists(configurationPath));
        Assert.Equal(["validate", "reload"], runner.Calls.Select(call => call[0]));
    }

    [Fact]
    public async Task Publish_ReloadFailureRestoresLastKnownGoodConfiguration()
    {
        await File.WriteAllTextAsync(configurationPath, "previous configuration");
        runner.Enqueue(new CaddyCommandResult(0, string.Empty));
        runner.Enqueue(new CaddyCommandResult(1, "reload failure"));
        runner.Enqueue(new CaddyCommandResult(0, string.Empty));
        var service = CreateService();

        await Assert.ThrowsAsync<CaddyConfigurationException>(() => service.PublishAsync(CancellationToken.None));

        Assert.Equal("previous configuration", await File.ReadAllTextAsync(configurationPath));
        Assert.Equal(["validate", "reload", "reload"], runner.Calls.Select(call => call[0]));
    }

    private CaddyConfigurationService CreateService() => new(factory, runner, new CaddyConfigurationOptions(configurationPath));

    private sealed class TestDbContextFactory(DbContextOptions<NetPanelDbContext> options) : IDbContextFactory<NetPanelDbContext>
    {
        public NetPanelDbContext CreateDbContext() => new(options);

        public Task<NetPanelDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default) => Task.FromResult(CreateDbContext());
    }

    private sealed class RecordingCaddyRunner : ICaddyCommandRunner
    {
        private readonly Queue<CaddyCommandResult> results = new();

        public List<IReadOnlyList<string>> Calls { get; } = [];

        public void Enqueue(CaddyCommandResult result) => results.Enqueue(result);

        public Task<CaddyCommandResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
        {
            Calls.Add(arguments.ToArray());
            return Task.FromResult(results.Count > 0 ? results.Dequeue() : new CaddyCommandResult(0, string.Empty));
        }
    }
}

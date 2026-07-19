using CnetPanel.Shared.Platform;
using CnetPanel.Supervisor.Daemon.Control;
using CnetPanel.Supervisor.Daemon.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Tests.Unit;

public sealed class DaemonStatusServiceTests : IAsyncLifetime
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), $"netpanel-daemon-status-{Guid.NewGuid():N}");
    private DbContextOptions<NetPanelDbContext> options = null!;

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(directory);
        options = new DbContextOptionsBuilder<NetPanelDbContext>().UseSqlite($"Data Source={Path.Combine(directory, "netpanel.db")}").Options;
        await using var context = new NetPanelDbContext(options);
        await context.Database.EnsureCreatedAsync();
    }

    public Task DisposeAsync()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(directory, recursive: true);
        return Task.CompletedTask;
    }

    [Fact]
    public async Task GetAsync_AggregatesConfiguredApplicationStates()
    {
        await using (var context = new NetPanelDbContext(options))
        {
            context.Apps.AddRange(
                CreateApp(RuntimeState.Running),
                CreateApp(RuntimeState.Failed),
                CreateApp(RuntimeState.Stopped),
                CreateApp(null));
            await context.SaveChangesAsync();
        }

        var service = new DaemonStatusService(new TestDbContextFactory(options), new FakePlatformAdapter(), new DaemonRuntimeInfo(TimeProvider.System), new FixedInotifyCapacityProbe(new InotifyCapacitySnapshot(InotifyHealth.Ready, 2, 128)));

        var status = await service.GetAsync(CancellationToken.None);

        Assert.True(status.DatabaseReady);
        Assert.Equal(4, status.ConfiguredApps);
        Assert.Equal(1, status.RunningApps);
        Assert.Equal(1, status.FailedApps);
        Assert.Equal(2, status.StoppedApps);
        Assert.Equal(InotifyHealth.Ready, status.Inotify.Health);
        Assert.Equal(2, status.Inotify.CurrentInstances);
    }

    [Theory]
    [InlineData(0, 100, InotifyHealth.Ready)]
    [InlineData(79, 100, InotifyHealth.Ready)]
    [InlineData(80, 100, InotifyHealth.Warning)]
    [InlineData(94, 100, InotifyHealth.Warning)]
    [InlineData(95, 100, InotifyHealth.Critical)]
    public void LinuxInotifyCapacityProbe_ClassifiesCapacity(int current, int maximum, InotifyHealth expected)
    {
        Assert.Equal(expected, LinuxInotifyCapacityProbe.GetHealth(current, maximum));
    }

    private static ManagedApp CreateApp(RuntimeState? state) => new()
    {
        Id = Guid.NewGuid(),
        Name = Guid.NewGuid().ToString("N"),
        ExecPath = "/apps/sample",
        ArgumentsJson = "[]",
        WorkingDirectory = "/apps",
        RunAsUser = "netpanel-app",
        ListenPort = Random.Shared.Next(10000, 60000),
        UpstreamTarget = "127.0.0.1:5000",
        RuntimeState = state is null ? null : new AppRuntimeState { LastState = state.Value },
    };

    private sealed class FixedInotifyCapacityProbe(InotifyCapacitySnapshot snapshot) : IInotifyCapacityProbe
    {
        public Task<InotifyCapacitySnapshot> GetAsync(CancellationToken cancellationToken) => Task.FromResult(snapshot);
    }

    private sealed class TestDbContextFactory(DbContextOptions<NetPanelDbContext> options) : IDbContextFactory<NetPanelDbContext>
    {
        public NetPanelDbContext CreateDbContext() => new(options);
        public Task<NetPanelDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default) => Task.FromResult(CreateDbContext());
    }
}

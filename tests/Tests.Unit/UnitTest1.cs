using CnetPanel.Shared.Platform;
using CnetPanel.Shared.Transport;
using CnetPanel.Supervisor.Daemon.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;

namespace Tests.Unit;

public sealed class FakePlatformAdapterTests
{
    [Fact]
    public async Task StartQueryStopAndLogs_TransitionManagedProcess()
    {
        var adapter = new FakePlatformAdapter();
        var launchSpec = new AppLaunchSpec(
            "sample-app",
            "/apps/sample",
            ["--urls", "http://127.0.0.1:5000"],
            "/apps",
            "netpanel-sample");

        var started = await adapter.StartAppAsync(launchSpec, CancellationToken.None);
        var managed = await adapter.QueryManagedAppsAsync(CancellationToken.None);
        var logs = await ToListAsync(adapter.StreamLogsAsync(launchSpec.AppId, new LogCursor(null), CancellationToken.None));
        await adapter.StopAppAsync(launchSpec.AppId, StopMode.Graceful, CancellationToken.None);
        var stopped = await adapter.QueryManagedAppsAsync(CancellationToken.None);

        Assert.Equal(ManagedProcessState.Running, started.State);
        Assert.Single(managed);
        Assert.Contains(logs, entry => entry.Text == "Application started.");
        Assert.Empty(stopped);
    }

    [Fact]
    public void LocalIpcEndpoint_UsesCurrentPlatformTransport()
    {
        var endpoint = LocalIpcEndpoint.ForCurrentPlatform();

        Assert.NotEqual(LocalIpcTransportKind.UnixDomainSocket, LocalIpcTransportKind.NamedPipe);
        Assert.Equal(
            OperatingSystem.IsWindows() ? LocalIpcTransportKind.NamedPipe : LocalIpcTransportKind.UnixDomainSocket,
            endpoint.TransportKind);
        Assert.DoesNotContain("http", endpoint.Address, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task DatabaseInitializer_AppliesMigrationAndEnablesWalIdempotently()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"netpanel-tests-{Guid.NewGuid():N}");
        var databasePath = Path.Combine(directory, "netpanel.db");
        Directory.CreateDirectory(directory);

        try
        {
            var options = new DbContextOptionsBuilder<NetPanelDbContext>()
                .UseSqlite($"Data Source={databasePath}")
                .Options;
            var factory = new TestDbContextFactory(options);
            var initializer = new DatabaseInitializer(factory, NullLogger<DatabaseInitializer>.Instance);

            await initializer.InitializeAsync(CancellationToken.None);
            await initializer.InitializeAsync(CancellationToken.None);

            await using (var context = await factory.CreateDbContextAsync())
            {
                await context.Database.OpenConnectionAsync();
                await using var command = context.Database.GetDbConnection().CreateCommand();
                command.CommandText = "PRAGMA journal_mode;";
                var journalMode = (string)(await command.ExecuteScalarAsync())!;
                Assert.Equal("wal", journalMode, ignoreCase: true);
            }

            Assert.True(File.Exists(databasePath));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(directory, recursive: true);
        }
    }

    private sealed class TestDbContextFactory(DbContextOptions<NetPanelDbContext> options) : IDbContextFactory<NetPanelDbContext>
    {
        public NetPanelDbContext CreateDbContext() => new(options);

        public Task<NetPanelDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(CreateDbContext());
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
}

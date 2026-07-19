using CnetPanel.Supervisor.Daemon.Control;
using CnetPanel.Supervisor.Daemon.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Tests.Unit;

public sealed class LoginSecurityServiceTests : IAsyncLifetime
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), $"netpanel-login-tests-{Guid.NewGuid():N}");
    private TestDbContextFactory factory = null!;
    private LoginSecurityService service = null!;

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(directory);
        factory = new TestDbContextFactory(new DbContextOptionsBuilder<NetPanelDbContext>().UseSqlite($"Data Source={Path.Combine(directory, "netpanel.db")}").Options);
        await using var context = await factory.CreateDbContextAsync();
        await context.Database.EnsureCreatedAsync();
        service = new LoginSecurityService(factory);
    }

    public Task DisposeAsync()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(directory, recursive: true);
        return Task.CompletedTask;
    }

    [Fact]
    public async Task FiveFailures_LockUsernameAndNormalizedAddress()
    {
        for (var index = 0; index < 5; index++)
        {
            await service.RecordAsync("admin", "::ffff:127.0.0.1", success: false, CancellationToken.None);
        }

        var check = await service.CheckAsync("admin", "127.0.0.1", CancellationToken.None);

        Assert.False(check.Allowed);
        Assert.True(check.RetryAfter > TimeSpan.Zero);
    }

    [Fact]
    public async Task Audit_DoesNotContainCredentialValues()
    {
        await service.RecordAsync("admin", "127.0.0.1", success: false, CancellationToken.None);

        await using var context = await factory.CreateDbContextAsync();
        var audit = await context.AuditLogs.SingleAsync();
        Assert.Equal("LoginFailed", audit.Action);
        Assert.DoesNotContain("password", audit.Detail, StringComparison.OrdinalIgnoreCase);
    }

    private sealed class TestDbContextFactory(DbContextOptions<NetPanelDbContext> options) : IDbContextFactory<NetPanelDbContext>
    {
        public NetPanelDbContext CreateDbContext() => new(options);

        public Task<NetPanelDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default) => Task.FromResult(CreateDbContext());
    }
}

using CnetPanel.Supervisor.Daemon.Control;
using CnetPanel.Supervisor.Daemon.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Tests.Unit;

public sealed class AuditLogServiceTests : IAsyncLifetime
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), $"netpanel-audit-tests-{Guid.NewGuid():N}");
    private TestDbContextFactory factory = null!;
    private AuditLogService service = null!;

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(directory);
        factory = new TestDbContextFactory(new DbContextOptionsBuilder<NetPanelDbContext>().UseSqlite($"Data Source={Path.Combine(directory, "netpanel.db")}").Options);
        await using var context = await factory.CreateDbContextAsync();
        await context.Database.EnsureCreatedAsync();
        service = new AuditLogService(factory);
    }

    public Task DisposeAsync()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(directory, recursive: true);
        return Task.CompletedTask;
    }

    [Fact]
    public async Task RecordAsync_NormalizesMappedAddress()
    {
        var appId = Guid.NewGuid();
        await service.RecordAsync("admin", "AppStarted", appId, "Application start requested.", "::ffff:127.0.0.1", CancellationToken.None);

        await using var context = await factory.CreateDbContextAsync();
        var audit = await context.AuditLogs.SingleAsync();
        Assert.Equal("127.0.0.1", audit.SourceIp);
        Assert.Equal(appId.ToString("D"), audit.TargetAppId);
    }

    [Fact]
    public async Task RecordAsync_RejectsSensitiveDetail()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => service.RecordAsync("admin", "AppUpdated", null, "secret value changed", null, CancellationToken.None));
    }

    [Fact]
    public async Task ListAsync_UsesTimestampAndIdCursorWithoutDuplicateEntries()
    {
        var timestamp = DateTimeOffset.UtcNow;
        await using (var context = await factory.CreateDbContextAsync())
        {
            context.AuditLogs.AddRange(
                new AuditLog { Id = Guid.Parse("00000000-0000-0000-0000-000000000003"), UserId = "admin", Action = "AppStarted", Detail = "Third", TimestampUtc = timestamp },
                new AuditLog { Id = Guid.Parse("00000000-0000-0000-0000-000000000002"), UserId = "admin", Action = "AppStopped", Detail = "Second", TimestampUtc = timestamp },
                new AuditLog { Id = Guid.Parse("00000000-0000-0000-0000-000000000001"), UserId = "admin", Action = "AppStarted", Detail = "First", TimestampUtc = timestamp });
            await context.SaveChangesAsync();
        }

        var firstPage = await service.ListAsync(2, null, null, "AppStarted", CancellationToken.None);
        var cursor = firstPage.Entries.Last();
        var secondPage = await service.ListAsync(2, cursor.TimestampUtc, cursor.Id, "AppStarted", CancellationToken.None);

        Assert.Equal(2, firstPage.Entries.Count);
        Assert.False(firstPage.HasMore);
        Assert.Empty(secondPage.Entries);

        var allFirstPage = await service.ListAsync(2, null, null, null, CancellationToken.None);
        var allCursor = allFirstPage.Entries.Last();
        var allSecondPage = await service.ListAsync(2, allCursor.TimestampUtc, allCursor.Id, null, CancellationToken.None);
        Assert.Equal(2, allFirstPage.Entries.Count);
        Assert.Single(allSecondPage.Entries);
        Assert.DoesNotContain(allSecondPage.Entries, entry => allFirstPage.Entries.Any(first => first.Id == entry.Id));
    }

    [Fact]
    public async Task ListAsync_RejectsIdWithoutTimestamp()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => service.ListAsync(10, null, Guid.NewGuid(), null, CancellationToken.None));
    }

    private sealed class TestDbContextFactory(DbContextOptions<NetPanelDbContext> options) : IDbContextFactory<NetPanelDbContext>
    {
        public NetPanelDbContext CreateDbContext() => new(options);

        public Task<NetPanelDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default) => Task.FromResult(CreateDbContext());
    }
}

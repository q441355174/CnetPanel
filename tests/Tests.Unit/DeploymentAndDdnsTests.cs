using System.IO.Compression;
using System.Net;
using CnetPanel.Supervisor.Daemon.Control;
using CnetPanel.Supervisor.Daemon.Data;
using CnetPanel.Supervisor.Daemon.Domain;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Tests.Unit;

public sealed class DeploymentAndDdnsTests
{
    [Fact]
    public async Task DeployAsync_ExtractsUnderVersionDirectoryAndAtomicallySetsCurrent()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"netpanel-deploy-tests-{Guid.NewGuid():N}");
        var archivePath = Path.Combine(directory, "app.zip");
        Directory.CreateDirectory(directory);
        try
        {
            CreateArchive(archivePath, [("app.txt", "content")]);
            var service = new DeploymentService(new DeploymentOptions(Path.Combine(directory, "applications")));

            var release = await service.DeployAsync(archivePath, "sample-app", CancellationToken.None);

            Assert.Equal("content", await File.ReadAllTextAsync(Path.Combine(release, "app.txt")));
            Assert.Equal(release, await File.ReadAllTextAsync(Path.Combine(directory, "applications", "sample-app", "current")));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task DeployAsync_RejectsZipSlipPaths()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"netpanel-deploy-tests-{Guid.NewGuid():N}");
        var archivePath = Path.Combine(directory, "unsafe.zip");
        Directory.CreateDirectory(directory);
        try
        {
            CreateArchive(archivePath, [("../outside.txt", "unsafe")]);
            var service = new DeploymentService(new DeploymentOptions(Path.Combine(directory, "applications")));

            await Assert.ThrowsAsync<DeploymentException>(() => service.DeployAsync(archivePath, "sample-app", CancellationToken.None));
            Assert.False(File.Exists(Path.Combine(directory, "applications", "outside.txt")));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task SynchronizeAsync_UpdatesOnlyWhenAddressChanges()
    {
        var provider = new RecordingDnsProvider();
        var service = new DdnsSyncService(
            [new FixedProbe(IPAddress.Parse("203.0.113.5")), new FixedProbe(IPAddress.Parse("203.0.113.5"))],
            provider);
        var request = new DdnsSyncRequest("example.test", "@", DnsRecordType.A, 600);

        var updated = await service.SynchronizeAsync(request, "203.0.113.4", CancellationToken.None);
        var unchanged = await service.SynchronizeAsync(request, "203.0.113.5", CancellationToken.None);

        Assert.True(updated);
        Assert.False(unchanged);
        Assert.Single(provider.Updates);
        Assert.Equal("203.0.113.5", provider.Updates[0].Address);
    }

    [Fact]
    public async Task DetectAsync_RequiresAProbeMajority()
    {
        var service = new DdnsSyncService(
            [new FixedProbe(IPAddress.Parse("203.0.113.5")), new FixedProbe(IPAddress.Parse("203.0.113.6")), new FixedProbe(null)],
            new RecordingDnsProvider());

        var detection = await service.DetectAsync(CancellationToken.None);

        Assert.Null(detection.IPv4);
    }

    [Fact]
    public async Task TriggerSyncAsync_DisabledRecordDoesNotCallProvider()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"netpanel-ddns-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var options = new DbContextOptionsBuilder<NetPanelDbContext>().UseSqlite($"Data Source={Path.Combine(directory, "netpanel.db")}").Options;
            var providerId = Guid.NewGuid();
            var recordId = Guid.NewGuid();
            await using (var context = new NetPanelDbContext(options))
            {
                await context.Database.EnsureCreatedAsync();
                context.DnsProviders.Add(new DnsProvider { Id = providerId, Name = "test", EncryptedCredentials = [1] });
                context.DdnsRecords.Add(new DdnsRecord
                {
                    Id = recordId,
                    ProviderId = providerId,
                    Domain = "example.test",
                    ResourceRecord = "@",
                    TypesJson = "[0]",
                    Ttl = 600,
                    Enabled = false,
                });
                await context.SaveChangesAsync();
            }

            var dnsProvider = new RecordingDnsProvider();
            var service = new DdnsManagementService(
                new TestDbContextFactory(options),
                new TestSecretProtector(),
                new DdnsSyncService([new FixedProbe(IPAddress.Parse("203.0.113.5"))], dnsProvider));

            var updated = await service.TriggerSyncAsync(recordId, CancellationToken.None);

            Assert.False(updated);
            Assert.Empty(dnsProvider.Updates);
            await using var verification = new NetPanelDbContext(options);
            Assert.Equal("Disabled", (await verification.DdnsRecords.SingleAsync()).LastStatus);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(directory, recursive: true);
        }
    }

    private static void CreateArchive(string archivePath, IReadOnlyList<(string Name, string Contents)> entries)
    {
        using var archive = ZipFile.Open(archivePath, ZipArchiveMode.Create);
        foreach (var (name, contents) in entries)
        {
            using var writer = new StreamWriter(archive.CreateEntry(name).Open());
            writer.Write(contents);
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

    private sealed class FixedProbe(IPAddress? address) : IPublicIpProbe
    {
        public Task<IPAddress?> GetAddressAsync(AddressFamilyKind addressFamily, CancellationToken cancellationToken) =>
            Task.FromResult(addressFamily == AddressFamilyKind.IPv4 ? address : null);
    }

    private sealed class RecordingDnsProvider : IDnsProvider
    {
        public List<DnsRecordUpdate> Updates { get; } = [];

        public Task UpsertAsync(DnsRecordUpdate update, CancellationToken cancellationToken)
        {
            Updates.Add(update);
            return Task.CompletedTask;
        }
    }
}

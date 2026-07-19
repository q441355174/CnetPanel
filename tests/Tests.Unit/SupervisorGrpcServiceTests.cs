using CnetPanel.Shared.Platform;
using CnetPanel.Supervisor.Daemon.Control;
using CnetPanel.Supervisor.Daemon.Data;
using CnetPanel.Supervisor.Daemon.Domain;
using Grpc.Core;
using Microsoft.EntityFrameworkCore;
using Netpanel;

namespace Tests.Unit;

public sealed class SupervisorGrpcServiceTests
{
    [Fact]
    public async Task NonDdnsRpcAndDetection_WorkWithoutConfiguredSyncBackend()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"netpanel-grpc-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var options = new DbContextOptionsBuilder<NetPanelDbContext>().UseSqlite($"Data Source={Path.Combine(directory, "netpanel.db")}").Options;
            var appId = Guid.NewGuid();
            await using (var context = new NetPanelDbContext(options))
            {
                await context.Database.EnsureCreatedAsync();
                context.Apps.Add(new ManagedApp
                {
                    Id = appId,
                    Version = 1,
                    Name = "stopped-app",
                    Enabled = true,
                    ExecPath = Path.Combine(directory, "apps", "stopped-app"),
                    WorkingDirectory = Path.Combine(directory, "apps"),
                    RunAsUser = "netpanel-app",
                    ListenPort = 5001,
                    UpstreamTarget = "127.0.0.1:5001",
                });
                await context.SaveChangesAsync();
            }

            var factory = new SqliteDbContextFactory(options);
            var adapter = new FakePlatformAdapter();
            var service = new SupervisorGrpcService(
                new AppControlService(factory, adapter, new RuntimeSecretMaterializer(new TestSecretProtector(), new RuntimeSecretOptions(Path.Combine(directory, "run"))), new AppLifecycleLock(), new TestPortAvailabilityChecker(isAvailable: false)),
                new AppConfigurationService(factory, new AppConfigurationValidator(new AppValidationOptions([Path.Combine(directory, "apps")])), new TestSecretProtector(), new TestPortAvailabilityChecker()),
                new LoginSecurityService(factory),
                new AuditLogService(factory),
                new ArtifactInspectionService(factory, new ArtifactInspector()),
                new CaddyConfigurationService(factory, new TestCaddyCommandRunner(), new CaddyConfigurationOptions(Path.Combine(directory, "Caddyfile"))),
                new DdnsManagementService(factory, new TestSecretProtector()),
                new DotnetInventoryService(),
                new DotnetManagementService(factory),
                new MaintenanceService(new MaintenanceOptions(Path.Combine(directory, "netpanel.db"), directory, directory)),
                new HighRiskOperationConfirmationService(TimeProvider.System),
                new FirewallControlService(adapter),
                new DaemonStatusService(factory, adapter, new DaemonRuntimeInfo(TimeProvider.System)));

            var result = await service.ListApps(new Empty(), TestServerCallContext.Instance);

            var app = Assert.Single(result.Apps);
            Assert.Equal("stopped-app", app.Name);
            Assert.True(app.Enabled);
            var startFailure = await Assert.ThrowsAsync<RpcException>(() => service.StartApp(new AppId { Id = appId.ToString("D") }, TestServerCallContext.Instance));
            Assert.Equal(StatusCode.FailedPrecondition, startFailure.StatusCode);
            Assert.Equal("Application port is already in use.", startFailure.Status.Detail);
            var detection = await service.GetDetectedIp(new Empty(), TestServerCallContext.Instance);
            Assert.Empty(detection.Ipv4);
            Assert.Empty(detection.Ipv6);
            var syncFailure = await Assert.ThrowsAsync<RpcException>(() => service.TriggerDdnsSync(
                new DdnsId { Id = Guid.NewGuid().ToString("D") },
                TestServerCallContext.Instance));
            Assert.Equal(StatusCode.FailedPrecondition, syncFailure.StatusCode);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            Directory.Delete(directory, recursive: true);
        }
    }

    private sealed class TestCaddyCommandRunner : ICaddyCommandRunner
    {
        public Task<CaddyCommandResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken) =>
            Task.FromResult(new CaddyCommandResult(0, string.Empty));
    }

    private sealed class TestSecretProtector : ISecretProtector
    {
        public byte[] Protect(string plaintext) => [];

        public string Unprotect(byte[] ciphertext) => string.Empty;
    }

    private sealed class SqliteDbContextFactory(DbContextOptions<NetPanelDbContext> options) : IDbContextFactory<NetPanelDbContext>
    {
        public NetPanelDbContext CreateDbContext() => new(options);

        public Task<NetPanelDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default) => Task.FromResult(CreateDbContext());
    }

    private sealed class TestServerCallContext : ServerCallContext
    {
        public static TestServerCallContext Instance { get; } = new();

        protected override string MethodCore => "test";
        protected override string HostCore => "test";
        protected override string PeerCore => "test";
        protected override DateTime DeadlineCore => DateTime.MaxValue;
        protected override Metadata RequestHeadersCore => [];
        protected override CancellationToken CancellationTokenCore => CancellationToken.None;
        protected override Metadata ResponseTrailersCore => [];
        protected override Status StatusCore { get; set; }
        protected override WriteOptions? WriteOptionsCore { get; set; }
        protected override AuthContext AuthContextCore => new("test", []);
        protected override ContextPropagationToken CreatePropagationTokenCore(ContextPropagationOptions? options) => throw new NotSupportedException();
        protected override Task WriteResponseHeadersAsyncCore(Metadata responseHeaders) => Task.CompletedTask;
    }
}

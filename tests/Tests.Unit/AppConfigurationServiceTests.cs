using CnetPanel.Supervisor.Daemon.Data;
using CnetPanel.Supervisor.Daemon.Domain;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;
using System.Net;
using System.Net.Sockets;

namespace Tests.Unit;

public sealed class AppConfigurationServiceTests : IAsyncLifetime
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), $"netpanel-domain-tests-{Guid.NewGuid():N}");
    private readonly string databasePath;
    private readonly string applicationRoot;
    private readonly TestDbContextFactory factory;
    private readonly AppConfigurationService service;

    public AppConfigurationServiceTests()
    {
        databasePath = Path.Combine(directory, "netpanel.db");
        applicationRoot = Path.Combine(directory, "apps");
        Directory.CreateDirectory(applicationRoot);
        var options = new DbContextOptionsBuilder<NetPanelDbContext>().UseSqlite($"Data Source={databasePath}").Options;
        factory = new TestDbContextFactory(options);
        var validator = new AppConfigurationValidator(new AppValidationOptions([applicationRoot]));
        var protector = new AesGcmSecretProtector(new SecretKeyOptions(Path.Combine(directory, "keys", "master.key")));
        service = new AppConfigurationService(factory, validator, protector, new TestPortAvailabilityChecker());
    }

    public async Task InitializeAsync()
    {
        var initializer = new DatabaseInitializer(factory, NullLogger<DatabaseInitializer>.Instance);
        await initializer.InitializeAsync(CancellationToken.None);
    }

    public Task DisposeAsync()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(directory, recursive: true);
        return Task.CompletedTask;
    }

    [Fact]
    public async Task CreateAndUpdate_UsesOptimisticVersioningAndAuditsMetadataOnly()
    {
        var created = await service.CreateAsync(CreateValidConfiguration(), "admin", "127.0.0.1", CancellationToken.None);
        var updatedConfiguration = CreateValidConfiguration(created.Id) with { Name = "updated-app" };
        var updated = await service.UpdateAsync(updatedConfiguration, created.Version, "admin", "127.0.0.1", CancellationToken.None);

        var conflict = await Assert.ThrowsAsync<VersionConflictException>(() => service.UpdateAsync(updatedConfiguration, created.Version, "admin", "127.0.0.1", CancellationToken.None));
        Assert.NotEmpty(conflict.Message);
        Assert.Equal(2, updated.Version);

        await using var context = await factory.CreateDbContextAsync();
        var audit = (await context.AuditLogs.ToListAsync()).OrderBy(log => log.TimestampUtc).ToList();
        Assert.Equal(["AppCreated", "AppUpdated"], audit.Select(log => log.Action));
        Assert.DoesNotContain(audit, log => log.Detail.Contains("secret", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task ReplaceSecrets_EncryptsValuesAndNeverReturnsThemFromAppReads()
    {
        var created = await service.CreateAsync(CreateValidConfiguration(), "admin", null, CancellationToken.None);
        await service.ReplaceSecretsAsync(created.Id, created.Version, [new SecretValue("ConnectionString", "connection.txt", "Server=private;Password=secret")], "admin", null, CancellationToken.None);

        var app = await service.GetAsync(created.Id, CancellationToken.None);
        Assert.NotNull(app);
        Assert.Single(app.Secrets);
        Assert.DoesNotContain("Server=private", System.Text.Encoding.UTF8.GetString(app.Secrets[0].EncryptedValue), StringComparison.Ordinal);

        await using var context = await factory.CreateDbContextAsync();
        var audit = await context.AuditLogs.SingleAsync(log => log.Action == "AppSecretsReplaced");
        Assert.DoesNotContain("Server=private", audit.Detail, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/outside/app", "/tmp", "netpanel-app", 5000, "127.0.0.1:5000")]
    [InlineData("shell", "work", "root", 5000, "127.0.0.1:5000")]
    [InlineData("shell", "work", "netpanel-app", 0, "127.0.0.1:5000")]
    [InlineData("shell", "work", "netpanel-app", 5000, "localhost:5000")]
    public void Validator_RejectsUnsafeConfiguration(string executable, string workingDirectory, string identity, int port, string upstream)
    {
        var executablePath = executable.StartsWith('/') ? executable : Path.Combine(applicationRoot, executable);
        var workingDirectoryPath = workingDirectory.StartsWith('/') ? workingDirectory : Path.Combine(applicationRoot, workingDirectory);
        var validator = new AppConfigurationValidator(new AppValidationOptions([applicationRoot]));
        var configuration = CreateValidConfiguration() with
        {
            ExecPath = executablePath,
            WorkingDirectory = workingDirectoryPath,
            RunAsUser = identity,
            ListenPort = port,
            UpstreamTarget = upstream,
        };

        Assert.Throws<DomainValidationException>(() => validator.Validate(configuration));
    }

    [Fact]
    public void Validator_RejectsShellAndInvalidFqdn()
    {
        var validator = new AppConfigurationValidator(new AppValidationOptions([applicationRoot]));
        var shell = CreateValidConfiguration() with { ExecPath = Path.Combine(applicationRoot, "bash") };
        var invalidDomain = CreateValidConfiguration() with { Type = ManagedAppType.Website, Domains = ["not_valid.example"] };

        Assert.Throws<DomainValidationException>(() => validator.Validate(shell));
        Assert.Throws<DomainValidationException>(() => validator.Validate(invalidDomain));
    }

    [Theory]
    [InlineData("API_TOKEN")]
    [InlineData("ConnectionPassword")]
    [InlineData("client_secret")]
    [InlineData("provider-credential")]
    [InlineData("ApiKey")]
    public void Validator_RejectsSensitiveEnvironmentVariableName(string name)
    {
        var validator = new AppConfigurationValidator(new AppValidationOptions([applicationRoot]));
        var configuration = CreateValidConfiguration() with { EnvironmentVariables = new Dictionary<string, string> { [name] = "value" } };

        Assert.Throws<DomainValidationException>(() => validator.Validate(configuration));
    }

    [Fact]
    public void Validator_AllowsNonSensitiveEnvironmentVariableName()
    {
        var validator = new AppConfigurationValidator(new AppValidationOptions([applicationRoot]));
        var configuration = CreateValidConfiguration() with { EnvironmentVariables = new Dictionary<string, string> { ["ASPNETCORE_ENVIRONMENT"] = "Production" } };

        validator.Validate(configuration);
    }

    [Fact]
    public void Validator_AllowsConfiguredApplicationRootOutsideBaseDirectory()
    {
        var customRoot = Path.Combine(directory, "install-apps");
        Directory.CreateDirectory(customRoot);
        var executable = Path.Combine(customRoot, "sample-app");
        var workingDirectory = Path.Combine(customRoot, "work");
        Directory.CreateDirectory(workingDirectory);
        var validator = new AppConfigurationValidator(new AppValidationOptions([customRoot]));
        var configuration = CreateValidConfiguration() with
        {
            ExecPath = executable,
            WorkingDirectory = workingDirectory,
            Arguments = ["--urls", "http://127.0.0.1:5000"],
        };

        validator.Validate(configuration);
    }

    [Fact]
    public async Task Create_RejectsUnavailablePort()
    {
        var serviceWithOccupiedPort = new AppConfigurationService(
            factory,
            new AppConfigurationValidator(new AppValidationOptions([applicationRoot])),
            new AesGcmSecretProtector(new SecretKeyOptions(Path.Combine(directory, "keys", "master.key"))),
            new TestPortAvailabilityChecker(isAvailable: false));

        await Assert.ThrowsAsync<DomainValidationException>(() => serviceWithOccupiedPort.CreateAsync(
            CreateValidConfiguration(), "admin", null, CancellationToken.None));
    }

    [Fact]
    public async Task Update_UnchangedPortDoesNotProbeSystemListener()
    {
        var created = await service.CreateAsync(CreateValidConfiguration(), "admin", null, CancellationToken.None);
        var serviceWithOccupiedPort = new AppConfigurationService(
            factory,
            new AppConfigurationValidator(new AppValidationOptions([applicationRoot])),
            new AesGcmSecretProtector(new SecretKeyOptions(Path.Combine(directory, "keys", "master.key"))),
            new TestPortAvailabilityChecker(isAvailable: false));

        var updated = await serviceWithOccupiedPort.UpdateAsync(
            CreateValidConfiguration(created.Id) with { Name = "renamed-app" },
            created.Version,
            "admin",
            null,
            CancellationToken.None);

        Assert.Equal("renamed-app", updated.Name);
    }

    [Fact]
    public async Task Update_ChangedPortRejectsOccupiedPort()
    {
        var created = await service.CreateAsync(CreateValidConfiguration(), "admin", null, CancellationToken.None);
        var serviceWithOccupiedPort = new AppConfigurationService(
            factory,
            new AppConfigurationValidator(new AppValidationOptions([applicationRoot])),
            new AesGcmSecretProtector(new SecretKeyOptions(Path.Combine(directory, "keys", "master.key"))),
            new TestPortAvailabilityChecker(isAvailable: false));

        var exception = await Assert.ThrowsAsync<DomainValidationException>(() => serviceWithOccupiedPort.UpdateAsync(
            CreateValidConfiguration(created.Id) with { ListenPort = 5002, UpstreamTarget = "127.0.0.1:5002" },
            created.Version,
            "admin",
            null,
            CancellationToken.None));

        Assert.Equal("Application port is already in use.", exception.Message);
    }

    [Fact]
    public async Task Create_RejectsPortAssignedToAnotherManagedApplication()
    {
        await service.CreateAsync(CreateValidConfiguration(), "admin", null, CancellationToken.None);

        var exception = await Assert.ThrowsAsync<DomainValidationException>(() => service.CreateAsync(
            CreateValidConfiguration() with { Id = Guid.NewGuid(), Name = "second-app" },
            "admin",
            null,
            CancellationToken.None));

        Assert.Equal("Application port is already in use.", exception.Message);
    }

    [Fact]
    public void SystemPortAvailabilityChecker_DetectsTcpListener()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        Assert.False(new SystemPortAvailabilityChecker().IsAvailable(port));
    }

    private AppConfiguration CreateValidConfiguration(Guid? id = null) => new(
        id ?? Guid.Empty,
        "sample-app",
        ManagedAppType.Service,
        true,
        Path.Combine(applicationRoot, "sample-app"),
        ["--urls", "http://127.0.0.1:5000"],
        Path.Combine(applicationRoot, "work"),
        "netpanel-app",
        5000,
        "127.0.0.1:5000",
        new Dictionary<string, string> { ["ASPNETCORE_ENVIRONMENT"] = "Production" },
        []);

    private sealed class TestDbContextFactory(DbContextOptions<NetPanelDbContext> options) : IDbContextFactory<NetPanelDbContext>
    {
        public NetPanelDbContext CreateDbContext() => new(options);

        public Task<NetPanelDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default) => Task.FromResult(CreateDbContext());
    }
}

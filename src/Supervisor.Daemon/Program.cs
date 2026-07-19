using CnetPanel.Platform.Linux;
using CnetPanel.Platform.Windows;
using CnetPanel.Shared.Platform;
using CnetPanel.Shared.Transport;
using CnetPanel.Supervisor.Daemon;
using CnetPanel.Supervisor.Daemon.Control;
using CnetPanel.Supervisor.Daemon.Data;
using CnetPanel.Supervisor.Daemon.Domain;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
builder.Host.UseDefaultServiceProvider(options => options.ValidateOnBuild = true);
builder.Host.UseSystemd();
builder.Host.UseWindowsService(options => options.ServiceName = "NetPanelDaemon");
if (OperatingSystem.IsWindows())
{
    var allowWebService = builder.Configuration.GetValue<bool>("Ipc:AllowNetPanelWebService");
    var webServicePipeSecurity = allowWebService ? WindowsNamedPipeSecurity.CreateForNetPanelWebService() : null;
    builder.WebHost.UseNamedPipes(options =>
    {
        options.CurrentUserOnly = !allowWebService;
        if (webServicePipeSecurity is not null)
        {
            options.PipeSecurity = webServicePipeSecurity;
        }
    });
}

var endpoint = LocalIpcEndpoint.ForCurrentPlatform();
builder.WebHost.ConfigureKestrel(options =>
{
    if (endpoint.TransportKind == LocalIpcTransportKind.UnixDomainSocket)
    {
        if (OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("Unix socket transport requires a Unix platform.");
        }

        if (File.Exists(endpoint.Address))
        {
            File.Delete(endpoint.Address);
        }

        LocalIpcPermissions.PrepareUnixSocketDirectory(endpoint.Address);
        options.ListenUnixSocket(endpoint.Address, listen => listen.Protocols = HttpProtocols.Http2);
        return;
    }

    options.ListenNamedPipe(endpoint.Address, listen => listen.Protocols = HttpProtocols.Http2);
});
var databasePath = builder.Configuration["Database:Path"] ?? Path.Combine(AppContext.BaseDirectory, "data", "netpanel.db");
var applicationRoot = Path.GetFullPath(builder.Configuration["Deployment:ApplicationRoot"] ?? Path.Combine(AppContext.BaseDirectory, "apps"));
var maintenanceOptions = MaintenanceOptions.FromConfiguration(builder.Configuration, databasePath, applicationRoot);
Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(databasePath))!);
Directory.CreateDirectory(applicationRoot);

builder.Services.AddGrpc();
builder.Services.AddDbContextFactory<NetPanelDbContext>(options => options.UseSqlite($"Data Source={databasePath}"));
builder.Services.AddSingleton<DatabaseInitializer>();
builder.Services.AddSingleton(new AppValidationOptions([applicationRoot]));
builder.Services.AddSingleton<AppConfigurationValidator>();
builder.Services.AddSingleton<IPortAvailabilityChecker, SystemPortAvailabilityChecker>();
builder.Services.AddSingleton<ISecretProtector>(new AesGcmSecretProtector(SecretKeyOptions.ForCurrentPlatform()));
builder.Services.AddSingleton(RuntimeSecretOptions.ForCurrentPlatform());
builder.Services.AddSingleton<RuntimeSecretMaterializer>();
builder.Services.AddSingleton<AppConfigurationService>();
builder.Services.AddSingleton<AppLifecycleLock>();
builder.Services.AddSingleton<AppControlService>();
builder.Services.AddSingleton<ArtifactInspector>();
builder.Services.AddSingleton<ArtifactInspectionService>();
builder.Services.AddSingleton<DdnsManagementService>();
builder.Services.AddSingleton<DotnetInventoryService>();
builder.Services.AddSingleton<DotnetManagementService>();
builder.Services.AddSingleton(new CaddyConfigurationOptions(builder.Configuration["Caddy:ConfigurationPath"] ?? Path.Combine(AppContext.BaseDirectory, "caddy", "Caddyfile")));
builder.Services.AddSingleton<ICaddyCommandRunner>(new ProcessCaddyCommandRunner(builder.Configuration["Caddy:ExecutablePath"] ?? "caddy"));
builder.Services.AddSingleton<CaddyConfigurationService>();
builder.Services.AddSingleton<AppReadinessMonitoringService>();
builder.Services.AddSingleton(new DeploymentOptions(applicationRoot));
builder.Services.AddSingleton(maintenanceOptions);
builder.Services.AddSingleton<DeploymentService>();
builder.Services.AddSingleton<MaintenanceService>();
builder.Services.AddSingleton<AppLifecycleStateMachine>();
builder.Services.AddSingleton<AppLifecycleSupervisionService>();
builder.Services.AddSingleton(AppReconciliationOptions.FromConfiguration(builder.Configuration));
builder.Services.AddSingleton(AppReadinessMonitoringOptions.FromConfiguration(builder.Configuration));
builder.Services.AddSingleton<IReadinessProbe>(new NetworkReadinessProbe(new HttpClient()));
builder.Services.AddSingleton<AppReconciliationService>();
builder.Services.AddSingleton<LoginSecurityService>();
builder.Services.AddSingleton<AuditLogService>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<IInotifyCapacityProbe>(_ => OperatingSystem.IsLinux() ? new LinuxInotifyCapacityProbe() : new UnsupportedInotifyCapacityProbe());
builder.Services.AddSingleton<DaemonRuntimeInfo>();
builder.Services.AddSingleton<DaemonStatusService>();
builder.Services.AddSingleton<HighRiskOperationConfirmationService>();
builder.Services.AddSingleton(endpoint);
builder.Services.AddSingleton<IPlatformAdapter>(_ => OperatingSystem.IsWindows() ? new WindowsPlatformAdapter() : new LinuxPlatformAdapter());
builder.Services.AddSingleton<FirewallControlService>();
builder.Services.AddHostedService<Worker>();

var app = builder.Build();
using (var scope = app.Services.CreateScope())
{
    var initializer = scope.ServiceProvider.GetRequiredService<DatabaseInitializer>();
    await initializer.InitializeAsync(CancellationToken.None).ConfigureAwait(false);
}

app.MapGrpcService<SupervisorGrpcService>();
await app.StartAsync().ConfigureAwait(false);
if (!OperatingSystem.IsWindows() && endpoint.TransportKind == LocalIpcTransportKind.UnixDomainSocket)
{
    LocalIpcPermissions.RestrictUnixSocket(endpoint.Address);
}

await app.WaitForShutdownAsync().ConfigureAwait(false);

using CnetPanel.Supervisor.Daemon.Data;
using CnetPanel.Supervisor.Daemon.Domain;
using Grpc.Core;
using Netpanel;

namespace CnetPanel.Supervisor.Daemon.Control;

public sealed class SupervisorGrpcService(
    AppControlService appControlService,
    AppConfigurationService appConfigurationService,
    LoginSecurityService loginSecurityService,
    AuditLogService auditLogService,
    ArtifactInspectionService artifactInspectionService,
    CaddyConfigurationService caddyConfigurationService,
    DdnsManagementService ddnsManagementService,
    DotnetInventoryService dotnetInventoryService,
    DotnetManagementService dotnetManagementService,
    MaintenanceService maintenanceService,
    HighRiskOperationConfirmationService confirmationService,
    FirewallControlService firewallControlService,
    DaemonStatusService daemonStatusService) : global::Netpanel.Supervisor.SupervisorBase
{
    public override async Task<BackupInfo> BackupDatabase(Empty request, ServerCallContext context)
    {
        var backup = await maintenanceService.BackupDatabaseAsync(context.CancellationToken).ConfigureAwait(false);
        return new BackupInfo { Path = backup.Path, CreatedAtUnixMs = backup.CreatedAtUtc.ToUnixTimeMilliseconds(), SizeBytes = backup.SizeBytes };
    }

    public override async Task<HighRiskConfirmation> RequestHighRiskConfirmation(HighRiskConfirmationRequest request, ServerCallContext context)
    {
        try
        {
            var confirmation = confirmationService.Issue(request.Operation, request.Target);
            await auditLogService.RecordAsync(AuditLogService.GetActor(context), "HighRiskOperationConfirmed", null, $"Confirmation requested for {request.Operation}.", AuditLogService.GetSourceIp(context), context.CancellationToken).ConfigureAwait(false);
            return new HighRiskConfirmation { Token = confirmation.Token, ExpiresAtUnixMs = confirmation.ExpiresAtUtc.ToUnixTimeMilliseconds() };
        }
        catch (ArgumentException exception)
        {
            throw new RpcException(new Status(StatusCode.InvalidArgument, exception.Message));
        }
    }

    public override async Task<OpResult> RestoreDatabase(BackupRestoreRequest request, ServerCallContext context)
    {
        ConsumeConfirmation(Netpanel.HighRiskOperation.RestoreDatabase, request.Path, request.ConfirmationToken);
        await maintenanceService.RestoreDatabaseAsync(request.Path, context.CancellationToken).ConfigureAwait(false);
        await auditLogService.RecordAsync(AuditLogService.GetActor(context), "DatabaseRestored", null, "Database restore completed.", AuditLogService.GetSourceIp(context), context.CancellationToken).ConfigureAwait(false);
        return new OpResult { Success = true, Message = "Database restored." };
    }

    public override async Task<OpResult> RollbackDeployment(AppId request, ServerCallContext context)
    {
        ConsumeConfirmation(Netpanel.HighRiskOperation.RollbackDeployment, request.Id, request.ConfirmationToken);
        await maintenanceService.RollbackDeploymentAsync(request.Id, context.CancellationToken).ConfigureAwait(false);
        await auditLogService.RecordAsync(AuditLogService.GetActor(context), "DeploymentRolledBack", ParseAppId(request.Id), "Deployment rollback completed.", AuditLogService.GetSourceIp(context), context.CancellationToken).ConfigureAwait(false);
        return new OpResult { Success = true, Message = "Deployment rolled back." };
    }

    public override async Task<Netpanel.DaemonStatus> GetDaemonStatus(Empty request, ServerCallContext context)
    {
        var status = await daemonStatusService.GetAsync(context.CancellationToken).ConfigureAwait(false);
        return new Netpanel.DaemonStatus
        {
            Platform = status.Platform.ToString(),
            StartedAtUnixMs = status.StartedAtUtc.ToUnixTimeMilliseconds(),
            DatabaseReady = status.DatabaseReady,
            ConfiguredApps = status.ConfiguredApps,
            RunningApps = status.RunningApps,
            FailedApps = status.FailedApps,
            StoppedApps = status.StoppedApps,
            InotifyHealth = status.Inotify.Health switch
            {
                Control.InotifyHealth.Ready => Netpanel.InotifyHealth.Ready,
                Control.InotifyHealth.Warning => Netpanel.InotifyHealth.Warning,
                Control.InotifyHealth.Critical => Netpanel.InotifyHealth.Critical,
                _ => Netpanel.InotifyHealth.Unsupported,
            },
            InotifyCurrentInstances = status.Inotify.CurrentInstances,
            InotifyMaximumInstances = status.Inotify.MaximumInstances,
        };
    }

    public override async Task<OpResult> OpenFirewallPort(OpenFirewallPortRequest request, ServerCallContext context)
    {
        var rule = new Shared.Platform.FirewallRule(request.Port, request.AllowIpv4, request.AllowIpv6);
        try
        {
            var target = FirewallControlService.BuildConfirmationTarget(rule);
            ConsumeConfirmation(Netpanel.HighRiskOperation.OpenFirewallPort, target, request.ConfirmationToken);
            await firewallControlService.OpenAsync(rule, context.CancellationToken).ConfigureAwait(false);
            await auditLogService.RecordAsync(
                AuditLogService.GetActor(context),
                "FirewallPortOpened",
                null,
                $"TCP port {rule.Port} opened (IPv4={rule.AllowIpv4}, IPv6={rule.AllowIpv6}).",
                AuditLogService.GetSourceIp(context),
                context.CancellationToken).ConfigureAwait(false);
            return new OpResult { Success = true, Message = "TCP firewall port opened." };
        }
        catch (ArgumentException exception)
        {
            throw new RpcException(new Status(StatusCode.InvalidArgument, exception.Message));
        }
    }

    public override Task<Netpanel.DiskWatermark> GetDiskWatermark(Empty request, ServerCallContext context)
    {
        var watermark = maintenanceService.GetDiskWatermark();
        return Task.FromResult(new Netpanel.DiskWatermark { RootPath = watermark.RootPath, TotalBytes = watermark.TotalBytes, FreeBytes = watermark.FreeBytes, UsedPercent = watermark.UsedPercent });
    }

    public override async Task<LoginCheckResult> CheckLogin(LoginCheckRequest request, ServerCallContext context)
    {
        try
        {
            var check = await loginSecurityService.CheckAsync(request.Username, request.SourceIp, context.CancellationToken).ConfigureAwait(false);
            return new LoginCheckResult { Allowed = check.Allowed, RetryAfterSec = (int)Math.Ceiling(check.RetryAfter.TotalSeconds) };
        }
        catch (ArgumentException exception)
        {
            throw new RpcException(new Status(StatusCode.InvalidArgument, exception.Message));
        }
    }

    public override async Task<Empty> RecordLogin(LoginAttemptRequest request, ServerCallContext context)
    {
        try
        {
            await loginSecurityService.RecordAsync(request.Username, request.SourceIp, request.Success, context.CancellationToken).ConfigureAwait(false);
            return new Empty();
        }
        catch (ArgumentException exception)
        {
            throw new RpcException(new Status(StatusCode.InvalidArgument, exception.Message));
        }
    }

    public override async Task<DotnetInventory> ListDotnetInstalls(Empty request, ServerCallContext context)
    {
        var inventory = await dotnetInventoryService.ListAsync(context.CancellationToken).ConfigureAwait(false);
        var result = new DotnetInventory();
        result.Runtimes.AddRange(inventory.Runtimes.Select(runtime => new DotnetComponent { Name = runtime.Name, Version = runtime.Version, InstallRoot = runtime.InstallRoot, Source = runtime.Source }));
        result.Sdks.AddRange(inventory.Sdks.Select(sdk => new DotnetComponent { Name = sdk.Name, Version = sdk.Version, InstallRoot = sdk.InstallRoot, Source = sdk.Source }));
        return result;
    }

    public override async Task InstallDotnet(InstallDotnetRequest request, IServerStreamWriter<LogLine> responseStream, ServerCallContext context)
    {
        ConsumeConfirmation(Netpanel.HighRiskOperation.InstallDotnet, BuildInstallTarget(request), request.ConfirmationToken);
        await auditLogService.RecordAsync(AuditLogService.GetActor(context), "DotnetInstallationStarted", null, "Runtime installation started.", AuditLogService.GetSourceIp(context), context.CancellationToken).ConfigureAwait(false);
        await foreach (var line in dotnetManagementService.InstallAsync(request.Kind, request.Channel, request.Method, context.CancellationToken).ConfigureAwait(false))
        {
            await responseStream.WriteAsync(new LogLine
            {
                TsUnixMs = line.TimestampUtc.ToUnixTimeMilliseconds(),
                Text = line.Text,
                Stream = Netpanel.Stream.Stdout,
            }).ConfigureAwait(false);
        }
    }

    public override async Task<OpResult> UninstallDotnet(UninstallDotnetRequest request, ServerCallContext context)
    {
        await dotnetManagementService.UninstallAsync(request.Name, request.Version, context.CancellationToken).ConfigureAwait(false);
        return new OpResult { Success = true, Message = "Runtime uninstall validation completed." };
    }

    public override async Task<DetectedIp> GetDetectedIp(Empty request, ServerCallContext context)
    {
        var detection = await ddnsManagementService.DetectAsync(context.CancellationToken).ConfigureAwait(false);
        return new DetectedIp
        {
            Ipv4 = detection.IPv4?.ToString() ?? string.Empty,
            Ipv6 = detection.IPv6?.ToString() ?? string.Empty,
            Ipv4CgnatSuspected = detection.IsCgnatSuspected,
        };
    }

    public override async Task<DdnsList> ListDdns(Empty request, ServerCallContext context)
    {
        var (providers, records) = await ddnsManagementService.ListAsync(context.CancellationToken).ConfigureAwait(false);
        var result = new DdnsList();
        result.Providers.AddRange(providers.Select(provider => new Netpanel.DnsProvider
        {
            Id = provider.Id.ToString("D"),
            Name = provider.Name,
            Type = provider.Type switch
            {
                Data.DnsProviderType.Aliyun => Netpanel.DnsProviderType.DnsProviderAliyun,
                Data.DnsProviderType.DnsPod => Netpanel.DnsProviderType.DnsProviderDnspod,
                _ => Netpanel.DnsProviderType.DnsProviderCloudflare,
            },
            Version = provider.Version,
            HasCredentials = provider.EncryptedCredentials.Length > 0,
        }));
        result.Records.AddRange(records.Select(record =>
        {
            var response = new Netpanel.DdnsRecord
            {
                Id = record.Id.ToString("D"),
                Version = record.Version,
                ProviderId = record.ProviderId.ToString("D"),
                Domain = record.Domain,
                Rr = record.ResourceRecord,
                Ttl = record.Ttl,
                Enabled = record.Enabled,
                LastIpv4 = record.LastIpv4 ?? string.Empty,
                LastIpv6 = record.LastIpv6 ?? string.Empty,
                LastUpdatedAtUnixMs = record.LastUpdatedAtUtc?.ToUnixTimeMilliseconds() ?? 0,
                LastStatus = record.LastStatus,
            };
            response.Types_.AddRange(System.Text.Json.JsonSerializer.Deserialize<Netpanel.DnsRecordType[]>(record.TypesJson) ?? []);
            return response;
        }));
        return result;
    }

    public override async Task<Netpanel.DnsProvider> UpsertDnsProvider(UpsertDnsProviderRequest request, ServerCallContext context)
    {
        try
        {
            var provider = await ddnsManagementService.UpsertProviderAsync(
                request.Provider.Type switch
                {
                    Netpanel.DnsProviderType.DnsProviderAliyun => Data.DnsProviderType.Aliyun,
                    Netpanel.DnsProviderType.DnsProviderDnspod => Data.DnsProviderType.DnsPod,
                    _ => Data.DnsProviderType.Cloudflare,
                },
                request.Provider.Name,
                request.Credentials,
                request.ExpectedVersion,
                context.CancellationToken).ConfigureAwait(false);
            return new Netpanel.DnsProvider { Id = provider.Id.ToString("D"), Name = provider.Name, Version = provider.Version, HasCredentials = true };
        }
        catch (VersionConflictException exception)
        {
            throw new RpcException(new Status(StatusCode.Aborted, exception.Message));
        }
        catch (DomainValidationException exception)
        {
            throw new RpcException(new Status(StatusCode.InvalidArgument, exception.Message));
        }
    }

    public override async Task<Empty> DeleteDnsProvider(DeleteDnsProviderRequest request, ServerCallContext context)
    {
        try
        {
            await ddnsManagementService.DeleteProviderAsync(ParseAppId(request.Id), request.ExpectedVersion, context.CancellationToken).ConfigureAwait(false);
            return new Empty();
        }
        catch (VersionConflictException exception)
        {
            throw new RpcException(new Status(StatusCode.Aborted, exception.Message));
        }
    }

    public override async Task<Netpanel.DdnsRecord> UpsertDdns(UpsertDdnsRequest request, ServerCallContext context)
    {
        try
        {
            var model = new DdnsRecordModel(
                ParseAppIdOrNew(request.Record.Id),
                ParseAppId(request.Record.ProviderId),
                request.Record.Domain,
                request.Record.Rr,
                request.Record.Types_.Select(type => type == Netpanel.DnsRecordType.Aaaa ? Netpanel.DnsRecordType.Aaaa : Netpanel.DnsRecordType.A).ToArray(),
                request.Record.Ttl,
                request.Record.Enabled);
            var record = await ddnsManagementService.UpsertRecordAsync(model, request.ExpectedVersion, context.CancellationToken).ConfigureAwait(false);
            return new Netpanel.DdnsRecord { Id = record.Id.ToString("D"), Version = record.Version, ProviderId = record.ProviderId.ToString("D"), Domain = record.Domain, Rr = record.ResourceRecord, Ttl = record.Ttl, Enabled = record.Enabled, LastStatus = record.LastStatus };
        }
        catch (VersionConflictException exception)
        {
            throw new RpcException(new Status(StatusCode.Aborted, exception.Message));
        }
        catch (DomainValidationException exception)
        {
            throw new RpcException(new Status(StatusCode.InvalidArgument, exception.Message));
        }
    }

    public override async Task<Empty> DeleteDdns(DeleteDdnsRequest request, ServerCallContext context)
    {
        try
        {
            await ddnsManagementService.DeleteRecordAsync(ParseAppId(request.Id), request.ExpectedVersion, context.CancellationToken).ConfigureAwait(false);
            return new Empty();
        }
        catch (VersionConflictException exception)
        {
            throw new RpcException(new Status(StatusCode.Aborted, exception.Message));
        }
    }

    public override async Task<OpResult> TriggerDdnsSync(DdnsId request, ServerCallContext context)
    {
        try
        {
            var updated = await ddnsManagementService.TriggerSyncAsync(ParseAppId(request.Id), context.CancellationToken).ConfigureAwait(false);
            return new OpResult { Success = true, Message = updated ? "DDNS record updated." : "DDNS record already current." };
        }
        catch (InvalidOperationException exception)
        {
            throw new RpcException(new Status(StatusCode.FailedPrecondition, exception.Message));
        }
    }

    public override async Task<AuditLogList> ListAuditLogs(AuditLogQuery request, ServerCallContext context)
    {
        try
        {
            DateTimeOffset? before = request.BeforeUnixMs > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(request.BeforeUnixMs) : null;
            Guid? beforeId = string.IsNullOrWhiteSpace(request.BeforeId)
                ? null
                : Guid.TryParse(request.BeforeId, out var parsedBeforeId)
                    ? parsedBeforeId
                    : throw new ArgumentException("Audit cursor ID must be a GUID.", nameof(request.BeforeId));
            var page = await auditLogService.ListAsync(request.PageSize == 0 ? 50 : request.PageSize, before, beforeId, request.Action, context.CancellationToken).ConfigureAwait(false);
            var result = new AuditLogList { HasMore = page.HasMore };
            result.Entries.AddRange(page.Entries.Select(entry => new AuditLogEntry
            {
                Id = entry.Id.ToString("D"),
                UserId = entry.UserId,
                Action = entry.Action,
                TargetAppId = entry.TargetAppId ?? string.Empty,
                Detail = entry.Detail,
                TimestampUnixMs = entry.TimestampUtc.ToUnixTimeMilliseconds(),
                SourceIp = entry.SourceIp ?? string.Empty,
            }));
            return result;
        }
        catch (ArgumentException exception)
        {
            throw new RpcException(new Status(StatusCode.InvalidArgument, exception.Message));
        }
    }

    public override async Task<ArtifactInfo> InspectArtifact(InspectRequest request, ServerCallContext context)
    {
        var inspection = await artifactInspectionService.InspectAsync(ParseAppId(request.AppId), context.CancellationToken).ConfigureAwait(false);
        var result = new ArtifactInfo
        {
            IsDotnet = inspection.PublishMode != ArtifactPublishMode.Unknown,
            IsLinux = inspection.Format == ArtifactFormat.Elf,
            Mode = ToProtoPublishMode(inspection.PublishMode),
            Tfm = inspection.TargetFramework ?? string.Empty,
            Arch = inspection.Architecture ?? string.Empty,
            ArchMatchesHost = inspection.ArchitectureMatchesHost,
            RuntimeSatisfied = inspection.IsRunnable,
            ExecutableBit = inspection.IsExecutable,
            SuggestedExec = inspection.Path,
        };
        result.Problems.AddRange(inspection.Problems);
        return result;
    }

    public override async Task<App> GetApp(AppId request, ServerCallContext context)
    {
        var app = await appConfigurationService.GetAsync(ParseAppId(request.Id), context.CancellationToken).ConfigureAwait(false)
            ?? throw new RpcException(new Status(StatusCode.NotFound, "Application was not found."));
        return ToProtoApp(app);
    }

    public override async Task<App> UpsertApp(UpsertAppRequest request, ServerCallContext context)
    {
        try
        {
            var configuration = ToConfiguration(request.App);
            var actor = AuditLogService.GetActor(context);
            var sourceIp = AuditLogService.GetSourceIp(context);
            var result = request.ExpectedVersion == 0
                ? await appConfigurationService.CreateAsync(configuration, actor, sourceIp, context.CancellationToken).ConfigureAwait(false)
                : await appConfigurationService.UpdateAsync(configuration, request.ExpectedVersion, actor, sourceIp, context.CancellationToken).ConfigureAwait(false);
            return ToProtoApp(result);
        }
        catch (VersionConflictException exception)
        {
            throw new RpcException(new Status(StatusCode.Aborted, exception.Message));
        }
        catch (DomainValidationException exception)
        {
            throw new RpcException(new Status(StatusCode.InvalidArgument, exception.Message));
        }
    }

    public override async Task<App> ReplaceAppSecrets(ReplaceAppSecretsRequest request, ServerCallContext context)
    {
        try
        {
            var appId = ParseAppId(request.AppId);
            await appConfigurationService.ReplaceSecretsAsync(
                appId,
                request.ExpectedVersion,
                request.Secrets.Select(secret => new SecretValue(secret.Name, $"{secret.Name}.secret", secret.Value)).ToArray(),
                AuditLogService.GetActor(context),
                AuditLogService.GetSourceIp(context),
                context.CancellationToken).ConfigureAwait(false);
            var app = await appConfigurationService.GetAsync(appId, context.CancellationToken).ConfigureAwait(false)
                ?? throw new RpcException(new Status(StatusCode.NotFound, "Application was not found."));
            return ToProtoApp(app);
        }
        catch (VersionConflictException exception)
        {
            throw new RpcException(new Status(StatusCode.Aborted, exception.Message));
        }
        catch (DomainValidationException exception)
        {
            throw new RpcException(new Status(StatusCode.InvalidArgument, exception.Message));
        }
    }

    public override async Task<Empty> DeleteApp(DeleteAppRequest request, ServerCallContext context)
    {
        try
        {
            var appId = ParseAppId(request.Id);
            await appConfigurationService.DeleteAsync(appId, request.ExpectedVersion, AuditLogService.GetActor(context), AuditLogService.GetSourceIp(context), context.CancellationToken).ConfigureAwait(false);
            return new Empty();
        }
        catch (VersionConflictException exception)
        {
            throw new RpcException(new Status(StatusCode.Aborted, exception.Message));
        }
    }

    public override async Task<AppList> ListApps(Empty request, ServerCallContext context)
    {
        var apps = await appConfigurationService.ListAsync(context.CancellationToken).ConfigureAwait(false);
        var result = new AppList();
        result.Apps.AddRange(apps.Select(ToProtoApp));
        return result;
    }

    private async Task<T> ExecuteLifecycleOperationAsync<T>(Func<Task<T>> operation)
    {
        try
        {
            return await operation().ConfigureAwait(false);
        }
        catch (KeyNotFoundException)
        {
            throw new RpcException(new Status(StatusCode.NotFound, "Application was not found."));
        }
        catch (InvalidOperationException exception)
        {
            throw new RpcException(new Status(StatusCode.FailedPrecondition, exception.Message));
        }
        catch (Exception)
        {
            throw new RpcException(new Status(StatusCode.Internal, "The application lifecycle operation failed."));
        }
    }

    public override Task<OpResult> StartApp(AppId request, ServerCallContext context) =>
        ExecuteLifecycleOperationAsync(async () =>
        {
            var appId = ParseAppId(request.Id);
            await appControlService.StartAsync(appId, context.CancellationToken).ConfigureAwait(false);
            await auditLogService.RecordAsync(AuditLogService.GetActor(context), "AppStarted", appId, "Application start requested.", AuditLogService.GetSourceIp(context), context.CancellationToken).ConfigureAwait(false);
            return new OpResult { Success = true, Message = "Application started." };
        });

    public override Task<OpResult> StopApp(StopRequest request, ServerCallContext context) =>
        ExecuteLifecycleOperationAsync(async () =>
        {
            var appId = ParseAppId(request.Id);
            await appControlService.StopAsync(appId, request.Force ? Shared.Platform.StopMode.Force : Shared.Platform.StopMode.Graceful, context.CancellationToken).ConfigureAwait(false);
            await auditLogService.RecordAsync(AuditLogService.GetActor(context), "AppStopped", appId, "Application stop requested.", AuditLogService.GetSourceIp(context), context.CancellationToken).ConfigureAwait(false);
            return new OpResult { Success = true, Message = "Application stopped." };
        });

    public override Task<OpResult> RestartApp(AppId request, ServerCallContext context) =>
        ExecuteLifecycleOperationAsync(async () =>
        {
            var appId = ParseAppId(request.Id);
            await appControlService.RestartAsync(appId, context.CancellationToken).ConfigureAwait(false);
            await auditLogService.RecordAsync(AuditLogService.GetActor(context), "AppRestarted", appId, "Application restart requested.", AuditLogService.GetSourceIp(context), context.CancellationToken).ConfigureAwait(false);
            return new OpResult { Success = true, Message = "Application restarted." };
        });

    public override async Task<OpResult> ApplyProxyConfig(AppId request, ServerCallContext context)
    {
        var appId = ParseAppId(request.Id);
        try
        {
            await caddyConfigurationService.PublishAsync(context.CancellationToken).ConfigureAwait(false);
            await auditLogService.RecordAsync(AuditLogService.GetActor(context), "ProxyConfigurationPublished", appId, "Proxy configuration published.", AuditLogService.GetSourceIp(context), context.CancellationToken).ConfigureAwait(false);
            return new OpResult { Success = true, Message = "Proxy configuration published." };
        }
        catch (CaddyConfigurationException exception)
        {
            throw new RpcException(new Status(StatusCode.FailedPrecondition, exception.Message));
        }
    }

    public override async Task<AppStatus> GetStatus(AppId request, ServerCallContext context)
    {
        var appId = ParseAppId(request.Id);
        var status = await appControlService.GetStatusAsync(appId, context.CancellationToken).ConfigureAwait(false);
        if (status is null)
        {
            throw new RpcException(new Status(StatusCode.NotFound, "Application was not found."));
        }

        var process = status.Process;
        return new AppStatus
        {
            Id = process.AppId,
            UnitName = process.PlatformResourceId,
            MainPid = process.MainProcessId,
            State = ToProtoState(process.State),
            RestartCount = status.RestartCount,
            LastExitCode = status.LastExitCode ?? 0,
            LastStartedAtUnixMs = process.StartedAtUtc == DateTimeOffset.MinValue ? 0 : process.StartedAtUtc.ToUnixTimeMilliseconds(),
            LastReadyAtUnixMs = status.LastReadyAtUtc?.ToUnixTimeMilliseconds() ?? 0,
        };
    }

    public override async Task StreamLogs(LogRequest request, IServerStreamWriter<LogLine> responseStream, ServerCallContext context)
    {
        var appId = ParseAppId(request.Id);
        await foreach (var entry in appControlService.StreamLogsAsync(appId, new Shared.Platform.LogCursor(null), context.CancellationToken).ConfigureAwait(false))
        {
            await responseStream.WriteAsync(new LogLine
            {
                TsUnixMs = entry.TimestampUtc.ToUnixTimeMilliseconds(),
                Text = entry.Text,
                Stream = Netpanel.Stream.Stdout,
            }).ConfigureAwait(false);
        }
    }

    public override async Task StreamMetrics(AppId request, IServerStreamWriter<MetricSample> responseStream, ServerCallContext context)
    {
        var appId = ParseAppId(request.Id);
        var sample = await appControlService.ReadMetricsAsync(appId, context.CancellationToken).ConfigureAwait(false);
        await responseStream.WriteAsync(new MetricSample
        {
            TsUnixMs = sample.TimestampUtc.ToUnixTimeMilliseconds(),
            CpuPercent = sample.CpuPercent,
            MemBytes = sample.MemoryBytes,
        }).ConfigureAwait(false);
    }

    private void ConsumeConfirmation(Netpanel.HighRiskOperation operation, string target, string token)
    {
        try
        {
            confirmationService.Consume(operation, target, token);
        }
        catch (HighRiskConfirmationRequiredException exception)
        {
            throw new RpcException(new Status(StatusCode.FailedPrecondition, exception.Message));
        }
    }

    private static string BuildInstallTarget(InstallDotnetRequest request) => $"{request.Kind}:{request.Channel}:{request.Method}";

    private static App ToProtoApp(ManagedApp app)
    {
        var result = new App
        {
            Id = app.Id.ToString("D"),
            Version = app.Version,
            Name = app.Name,
            Type = app.Type == ManagedAppType.Website ? AppType.Website : AppType.Service,
            Enabled = app.Enabled,
            ExecPath = app.ExecPath,
            WorkingDirectory = app.WorkingDirectory,
            RunAsUser = app.RunAsUser,
            AspnetcoreEnvironment = app.AspNetCoreEnvironment,
            ListenPort = app.ListenPort,
            RestartPolicy = app.RestartPolicy switch
            {
                ManagedAppRestartPolicy.Always => RestartPolicy.Always,
                ManagedAppRestartPolicy.Never => RestartPolicy.Never,
                _ => RestartPolicy.OnFailure,
            },
            MaxRestarts = app.MaxRestarts,
            RestartBackoffBaseMs = app.RestartBackoffBaseMs,
            RestartBackoffMaxMs = app.RestartBackoffMaxMs,
            GracefulStopTimeoutSec = app.GracefulStopTimeoutSec,
            HealthCheckUrl = app.HealthCheckUrl ?? string.Empty,
            HealthCheckIntervalSec = app.HealthCheckIntervalSec,
            ReadinessFailureThreshold = app.ReadinessFailureThreshold,
            EnableHttps = app.EnableHttps,
            UnavailableRouteMode = app.UnavailableRouteMode == Data.UnavailableRouteMode.Disabled
                ? Netpanel.UnavailableRouteMode.UnavailableRouteDisabled
                : Netpanel.UnavailableRouteMode.UnavailableRouteMaintenance,
            UpstreamTarget = app.UpstreamTarget,
        };
        if (app.CpuLimitPercent is not null)
        {
            result.CpuLimitPercent = app.CpuLimitPercent.Value;
        }

        if (app.MemoryLimitMb is not null)
        {
            result.MemLimitMb = app.MemoryLimitMb.Value;
        }

        if (app.ArtifactInspectedAtUtc is not null)
        {
            result.Artifact = new ArtifactMetadata
            {
                Mode = app.ArtifactMode switch
                {
                    nameof(ArtifactPublishMode.SelfContained) => PublishMode.Scd,
                    nameof(ArtifactPublishMode.NativeAot) => PublishMode.Aot,
                    _ => PublishMode.Fdd,
                },
                Rid = app.ArtifactRid ?? string.Empty,
                Tfm = app.ArtifactTfm ?? string.Empty,
                Arch = app.ArtifactArch ?? string.Empty,
                InspectedAtUnixMs = app.ArtifactInspectedAtUtc.Value.ToUnixTimeMilliseconds(),
            };
        }

        result.Args.AddRange(System.Text.Json.JsonSerializer.Deserialize<string[]>(app.ArgumentsJson) ?? []);
        result.Domains.AddRange(app.Domains.Select(domain => domain.Domain));
        foreach (var variable in app.EnvironmentVariables)
        {
            result.EnvironmentVars[variable.Key] = variable.Value;
        }

        return result;
    }

    private static AppConfiguration ToConfiguration(App app) => new(
        ParseAppIdOrNew(app.Id),
        app.Name,
        app.Type == AppType.Website ? ManagedAppType.Website : ManagedAppType.Service,
        app.Enabled,
        app.ExecPath,
        app.Args.ToArray(),
        app.WorkingDirectory,
        app.RunAsUser,
        app.ListenPort,
        app.UpstreamTarget,
        new Dictionary<string, string>(app.EnvironmentVars),
        app.Domains.ToArray(),
        app.RestartPolicy switch
        {
            RestartPolicy.Always => ManagedAppRestartPolicy.Always,
            RestartPolicy.Never => ManagedAppRestartPolicy.Never,
            _ => ManagedAppRestartPolicy.OnFailure,
        },
        app.MaxRestarts,
        app.RestartBackoffBaseMs,
        app.RestartBackoffMaxMs,
        app.GracefulStopTimeoutSec,
        app.AspnetcoreEnvironment,
        string.IsNullOrWhiteSpace(app.HealthCheckUrl) ? null : app.HealthCheckUrl,
        app.HealthCheckIntervalSec,
        app.ReadinessFailureThreshold,
        app.HasCpuLimitPercent ? app.CpuLimitPercent : null,
        app.HasMemLimitMb ? app.MemLimitMb : null,
        app.EnableHttps,
        app.UnavailableRouteMode == Netpanel.UnavailableRouteMode.UnavailableRouteDisabled
            ? Data.UnavailableRouteMode.Disabled
            : Data.UnavailableRouteMode.Maintenance);

    private static Guid ParseAppIdOrNew(string value) => string.IsNullOrWhiteSpace(value) ? Guid.Empty : ParseAppId(value);

    private static Guid ParseAppId(string value) => Guid.TryParse(value, out var appId)
        ? appId
        : throw new RpcException(new Status(StatusCode.InvalidArgument, "Application ID must be a GUID."));

    private static PublishMode ToProtoPublishMode(ArtifactPublishMode mode) => mode switch
    {
        ArtifactPublishMode.FrameworkDependent => PublishMode.Fdd,
        ArtifactPublishMode.SelfContained => PublishMode.Scd,
        ArtifactPublishMode.NativeAot => PublishMode.Aot,
        _ => PublishMode.Fdd,
    };

    private static State ToProtoState(Shared.Platform.ManagedProcessState state) => state switch
    {
        Shared.Platform.ManagedProcessState.Starting => State.Starting,
        Shared.Platform.ManagedProcessState.Running => State.Running,
        Shared.Platform.ManagedProcessState.Stopping => State.Stopping,
        Shared.Platform.ManagedProcessState.Stopped => State.Stopped,
        _ => State.Failed,
    };
}

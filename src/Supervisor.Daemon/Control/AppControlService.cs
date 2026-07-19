using System.Text.Json;
using CnetPanel.Shared.Platform;
using CnetPanel.Supervisor.Daemon.Data;
using CnetPanel.Supervisor.Daemon.Domain;
using Microsoft.EntityFrameworkCore;

namespace CnetPanel.Supervisor.Daemon.Control;

public sealed record AppRuntimeStatus(
    ManagedProcess Process,
    int RestartCount,
    int? LastExitCode,
    DateTimeOffset? LastReadyAtUtc);

public sealed class AppControlService(
    IDbContextFactory<NetPanelDbContext> contextFactory,
    IPlatformAdapter platformAdapter,
    RuntimeSecretMaterializer runtimeSecretMaterializer,
    AppLifecycleLock lifecycleLock,
    IPortAvailabilityChecker portAvailabilityChecker,
    CaddyConfigurationService? caddyConfigurationService = null)
{
    public async Task<IReadOnlyList<ManagedProcess>> ListAsync(CancellationToken cancellationToken) =>
        await platformAdapter.QueryManagedAppsAsync(cancellationToken).ConfigureAwait(false);

    public async Task<ManagedProcess> StartAsync(Guid appId, CancellationToken cancellationToken)
    {
        await using var heldLock = await lifecycleLock.AcquireAsync(appId, cancellationToken).ConfigureAwait(false);
        return await StartCoreAsync(appId, cancellationToken).ConfigureAwait(false);
    }

    public async Task StopAsync(Guid appId, StopMode stopMode, CancellationToken cancellationToken)
    {
        await using var heldLock = await lifecycleLock.AcquireAsync(appId, cancellationToken).ConfigureAwait(false);
        await StopCoreAsync(appId, stopMode, cancellationToken).ConfigureAwait(false);
    }

    public async Task RestartAsync(Guid appId, CancellationToken cancellationToken)
    {
        await using var heldLock = await lifecycleLock.AcquireAsync(appId, cancellationToken).ConfigureAwait(false);
        await StopCoreAsync(appId, StopMode.Graceful, cancellationToken).ConfigureAwait(false);
        await StartCoreAsync(appId, cancellationToken).ConfigureAwait(false);
    }

    private async Task<ManagedProcess> StartCoreAsync(Guid appId, CancellationToken cancellationToken)
    {
        var app = await GetEnabledAppAsync(appId, cancellationToken).ConfigureAwait(false);
        if (!portAvailabilityChecker.IsAvailable(app.ListenPort))
        {
            throw new InvalidOperationException("Application port is already in use.");
        }

        var secretMaterial = await runtimeSecretMaterializer.MaterializeAsync(app.Id, app.Secrets, cancellationToken).ConfigureAwait(false);
        try
        {
            var process = await platformAdapter.StartAppAsync(ToLaunchSpec(app, secretMaterial), cancellationToken).ConfigureAwait(false);
            await UpdateRuntimeStateAsync(app.Id, process with { State = ManagedProcessState.Starting }, cancellationToken).ConfigureAwait(false);
            await PublishProxyIfWebsiteAsync(app, cancellationToken).ConfigureAwait(false);
            return process;
        }
        catch
        {
            runtimeSecretMaterializer.Remove(app.Id);
            throw;
        }
    }

    private async Task StopCoreAsync(Guid appId, StopMode stopMode, CancellationToken cancellationToken)
    {
        var app = await GetAppAsync(appId, cancellationToken).ConfigureAwait(false);
        await platformAdapter.StopAppAsync(app.Id.ToString("D"), stopMode, cancellationToken).ConfigureAwait(false);
        runtimeSecretMaterializer.Remove(app.Id);
        await UpdateRuntimeStateAsync(app.Id, new ManagedProcess(app.Id.ToString("D"), string.Empty, 0, ManagedProcessState.Stopped, DateTimeOffset.UtcNow), cancellationToken).ConfigureAwait(false);
        await PublishProxyIfWebsiteAsync(app, cancellationToken).ConfigureAwait(false);
    }

    private async Task PublishProxyIfWebsiteAsync(ManagedApp app, CancellationToken cancellationToken)
    {
        if (app.Type != ManagedAppType.Website || caddyConfigurationService is null)
        {
            return;
        }

        await caddyConfigurationService.PublishAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<AppRuntimeStatus?> GetStatusAsync(Guid appId, CancellationToken cancellationToken)
    {
        var process = (await platformAdapter.QueryManagedAppsAsync(cancellationToken).ConfigureAwait(false))
            .SingleOrDefault(candidate => string.Equals(candidate.AppId, appId.ToString("D"), StringComparison.Ordinal));

        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var app = await context.Apps.AsNoTracking().Include(candidate => candidate.RuntimeState)
            .SingleOrDefaultAsync(candidate => candidate.Id == appId, cancellationToken).ConfigureAwait(false);
        if (app is null)
        {
            return process is null ? null : new AppRuntimeStatus(process, 0, null, null);
        }

        var runtime = app.RuntimeState;
        if (process is not null)
        {
            return new AppRuntimeStatus(process, runtime?.RestartCount ?? 0, runtime?.LastExitCode, runtime?.LastReadyAtUtc);
        }

        var fallback = new ManagedProcess(
            appId.ToString("D"),
            runtime?.UnitName ?? string.Empty,
            runtime?.MainPid ?? 0,
            ToManagedProcessState(runtime?.LastState ?? RuntimeState.Stopped),
            runtime?.LastStartedAtUtc ?? DateTimeOffset.MinValue);
        return new AppRuntimeStatus(fallback, runtime?.RestartCount ?? 0, runtime?.LastExitCode, runtime?.LastReadyAtUtc);
    }

    public IAsyncEnumerable<PlatformLogEntry> StreamLogsAsync(Guid appId, LogCursor cursor, CancellationToken cancellationToken) =>
        platformAdapter.StreamLogsAsync(appId.ToString("D"), cursor, cancellationToken);

    public Task<PlatformMetricSample> ReadMetricsAsync(Guid appId, CancellationToken cancellationToken) =>
        platformAdapter.ReadMetricsAsync(appId.ToString("D"), cancellationToken);

    private async Task<ManagedApp> GetEnabledAppAsync(Guid appId, CancellationToken cancellationToken)
    {
        var app = await GetAppAsync(appId, cancellationToken).ConfigureAwait(false);
        if (!app.Enabled)
        {
            throw new InvalidOperationException("Disabled applications cannot be started.");
        }

        return app;
    }

    private async Task<ManagedApp> GetAppAsync(Guid appId, CancellationToken cancellationToken)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        return await context.Apps.Include(app => app.Secrets).SingleOrDefaultAsync(app => app.Id == appId, cancellationToken).ConfigureAwait(false)
            ?? throw new KeyNotFoundException("Application was not found.");
    }

    private async Task UpdateRuntimeStateAsync(Guid appId, ManagedProcess process, CancellationToken cancellationToken)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var state = await context.AppRuntimeStates.SingleOrDefaultAsync(candidate => candidate.AppId == appId, cancellationToken).ConfigureAwait(false);
        if (state is null)
        {
            state = new AppRuntimeState { AppId = appId };
            context.AppRuntimeStates.Add(state);
        }

        state.UnitName = process.PlatformResourceId;
        state.MainPid = process.MainProcessId;
        state.LastState = ToRuntimeState(process.State);
        state.LastStartedAtUtc = process.StartedAtUtc;
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    private static AppLaunchSpec ToLaunchSpec(ManagedApp app, RuntimeSecretMaterial secretMaterial) => new(
        app.Id.ToString("D"),
        app.ExecPath,
        JsonSerializer.Deserialize<string[]>(app.ArgumentsJson) ?? [],
        app.WorkingDirectory,
        app.RunAsUser,
        secretMaterial.EnvironmentFilePath,
        new ResourceLimits(app.CpuLimitPercent, app.MemoryLimitMb),
        app.GracefulStopTimeoutSec);

    private static RuntimeState ToRuntimeState(ManagedProcessState state) => state switch
    {
        ManagedProcessState.Starting => RuntimeState.Starting,
        ManagedProcessState.Running => RuntimeState.Running,
        ManagedProcessState.Stopping => RuntimeState.Stopping,
        ManagedProcessState.Stopped => RuntimeState.Stopped,
        _ => RuntimeState.Failed,
    };

    private static ManagedProcessState ToManagedProcessState(RuntimeState state) => state switch
    {
        RuntimeState.Starting => ManagedProcessState.Starting,
        RuntimeState.Running => ManagedProcessState.Running,
        RuntimeState.Stopping => ManagedProcessState.Stopping,
        RuntimeState.Stopped => ManagedProcessState.Stopped,
        _ => ManagedProcessState.Failed,
    };
}

using CnetPanel.Shared.Platform;
using CnetPanel.Supervisor.Daemon.Data;
using Microsoft.EntityFrameworkCore;

namespace CnetPanel.Supervisor.Daemon.Control;

public sealed record AppLifecycleSupervisionResult(int RestartedCount, int BackoffCount, int FailedCount, bool ProxyPublished);

public sealed class AppLifecycleSupervisionService(
    IDbContextFactory<NetPanelDbContext> contextFactory,
    IPlatformAdapter platformAdapter,
    AppControlService appControlService,
    AppLifecycleStateMachine stateMachine,
    CaddyConfigurationService caddyConfigurationService,
    TimeProvider timeProvider)
{
    public async Task<AppLifecycleSupervisionResult> SuperviseAsync(CancellationToken cancellationToken)
    {
        var processes = await platformAdapter.QueryManagedAppsAsync(cancellationToken).ConfigureAwait(false);
        var activeAppIds = processes.Where(process => process.State is ManagedProcessState.Starting or ManagedProcessState.Running)
            .Select(process => process.AppId).ToHashSet(StringComparer.Ordinal);
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var apps = await context.Apps.Include(app => app.RuntimeState).Where(app => app.Enabled).ToListAsync(cancellationToken).ConfigureAwait(false);
        var now = timeProvider.GetUtcNow();
        var restarted = 0;
        var backedOff = 0;
        var failed = 0;
        var websiteStateChanged = false;

        foreach (var app in apps)
        {
            var runtime = app.RuntimeState;
            if (runtime is null || runtime.LastState == RuntimeState.Stopped)
            {
                continue;
            }

            var appId = app.Id.ToString("D");
            if (runtime.LastState == RuntimeState.Backoff)
            {
                var delay = AppLifecycleStateMachine.ComputeBackoffDelay(runtime.RestartCount - 1, ToRestartSettings(app));
                if (runtime.LastStartedAtUtc is { } backoffStartedAt && now - backoffStartedAt >= delay)
                {
                    await appControlService.StartAsync(app.Id, cancellationToken).ConfigureAwait(false);
                    restarted++;
                    websiteStateChanged |= app.Type == ManagedAppType.Website;
                }

                continue;
            }

            if (activeAppIds.Contains(appId) && runtime.LastState != RuntimeState.Failed)
            {
                continue;
            }

            if (runtime.LastState == RuntimeState.Failed && activeAppIds.Contains(appId))
            {
                await platformAdapter.StopAppAsync(appId, StopMode.Graceful, cancellationToken).ConfigureAwait(false);
            }

            var runningDuration = runtime.LastReadyAtUtc is { } readyAt ? now - readyAt : TimeSpan.Zero;
            var transition = stateMachine.ProcessExited(1, runtime.RestartCount, runningDuration, ToRestartSettings(app));
            runtime.LastState = transition.State;
            runtime.RestartCount = transition.RestartCount;
            runtime.LastExitCode = 1;
            runtime.LastStartedAtUtc = now;
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            websiteStateChanged |= app.Type == ManagedAppType.Website;

            if (transition.State == RuntimeState.Backoff)
            {
                backedOff++;
            }
            else if (transition.State == RuntimeState.Failed)
            {
                failed++;
            }
        }

        if (websiteStateChanged)
        {
            await caddyConfigurationService.PublishAsync(cancellationToken).ConfigureAwait(false);
        }

        return new AppLifecycleSupervisionResult(restarted, backedOff, failed, websiteStateChanged);
    }

    private static RestartSettings ToRestartSettings(ManagedApp app) => new(
        app.RestartPolicy,
        app.MaxRestarts,
        app.RestartBackoffBaseMs,
        app.RestartBackoffMaxMs,
        TimeSpan.FromMinutes(1));
}

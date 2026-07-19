using System.Collections.Concurrent;
using CnetPanel.Shared.Platform;
using CnetPanel.Supervisor.Daemon.Data;
using Microsoft.EntityFrameworkCore;

namespace CnetPanel.Supervisor.Daemon.Control;

public sealed record AppReadinessMonitoringOptions(TimeSpan Interval)
{
    public static AppReadinessMonitoringOptions FromConfiguration(IConfiguration configuration)
    {
        var intervalSeconds = configuration.GetValue<int?>("Readiness:MonitoringIntervalSeconds") ?? 5;
        if (intervalSeconds is < 1 or > 3600)
        {
            throw new ArgumentOutOfRangeException(nameof(configuration), "Readiness monitoring interval is outside supported bounds.");
        }

        return new AppReadinessMonitoringOptions(TimeSpan.FromSeconds(intervalSeconds));
    }
}

public sealed record AppReadinessMonitoringResult(int ReadyCount, int FailedCount, bool ProxyPublished);

public sealed class AppReadinessMonitoringService(
    IDbContextFactory<NetPanelDbContext> contextFactory,
    IPlatformAdapter platformAdapter,
    IReadinessProbe readinessProbe,
    CaddyConfigurationService caddyConfigurationService)
{
    private readonly ConcurrentDictionary<Guid, int> consecutiveFailures = new();

    public async Task<AppReadinessMonitoringResult> MonitorAsync(CancellationToken cancellationToken)
    {
        var processes = await platformAdapter.QueryManagedAppsAsync(cancellationToken).ConfigureAwait(false);
        var activeAppIds = processes
            .Where(process => process.State is ManagedProcessState.Starting or ManagedProcessState.Running)
            .Select(process => process.AppId)
            .ToHashSet(StringComparer.Ordinal);

        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var apps = await context.Apps
            .Include(app => app.RuntimeState)
            .Where(app => app.Enabled)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var readyCount = 0;
        var failedCount = 0;
        var websiteStateChanged = false;

        foreach (var app in apps)
        {
            if (!activeAppIds.Contains(app.Id.ToString("D")))
            {
                continue;
            }

            var isReady = await readinessProbe.IsReadyAsync(app.UpstreamTarget, app.HealthCheckUrl, cancellationToken).ConfigureAwait(false);
            if (isReady)
            {
                consecutiveFailures.TryRemove(app.Id, out _);
                if (await UpdateStateAsync(context, app, RuntimeState.Running, cancellationToken).ConfigureAwait(false))
                {
                    readyCount++;
                    websiteStateChanged |= app.Type == ManagedAppType.Website;
                }

                continue;
            }

            var failures = consecutiveFailures.AddOrUpdate(app.Id, 1, static (_, count) => count + 1);
            if (failures >= app.ReadinessFailureThreshold && await UpdateStateAsync(context, app, RuntimeState.Failed, cancellationToken).ConfigureAwait(false))
            {
                failedCount++;
                websiteStateChanged |= app.Type == ManagedAppType.Website;
            }
        }

        if (websiteStateChanged)
        {
            await caddyConfigurationService.PublishAsync(cancellationToken).ConfigureAwait(false);
        }

        return new AppReadinessMonitoringResult(readyCount, failedCount, websiteStateChanged);
    }

    private static async Task<bool> UpdateStateAsync(NetPanelDbContext context, ManagedApp app, RuntimeState state, CancellationToken cancellationToken)
    {
        var runtimeState = app.RuntimeState;
        if (runtimeState is null)
        {
            runtimeState = new AppRuntimeState { AppId = app.Id, UnitName = string.Empty, LastState = RuntimeState.Starting };
            context.AppRuntimeStates.Add(runtimeState);
            app.RuntimeState = runtimeState;
        }

        if (runtimeState.LastState == state)
        {
            return false;
        }

        runtimeState.LastState = state;
        if (state == RuntimeState.Running)
        {
            runtimeState.LastReadyAtUtc = DateTimeOffset.UtcNow;
        }

        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }
}

using System.Collections.Concurrent;
using CnetPanel.Shared.Platform;
using CnetPanel.Supervisor.Daemon.Data;
using Microsoft.EntityFrameworkCore;

namespace CnetPanel.Supervisor.Daemon.Control;

public sealed record AppReconciliationOptions(int MaximumConcurrentStarts, TimeSpan Interval)
{
    public static AppReconciliationOptions FromConfiguration(IConfiguration configuration)
    {
        var maximumConcurrentStarts = configuration.GetValue<int?>("Reconciliation:MaximumConcurrentStarts") ?? 2;
        var intervalSeconds = configuration.GetValue<int?>("Reconciliation:IntervalSeconds") ?? 30;
        if (maximumConcurrentStarts is < 1 or > 32 || intervalSeconds is < 1 or > 3600)
        {
            throw new ArgumentOutOfRangeException(nameof(configuration), "Reconciliation settings are outside supported bounds.");
        }

        return new AppReconciliationOptions(maximumConcurrentStarts, TimeSpan.FromSeconds(intervalSeconds));
    }
}

public sealed record AppReconciliationResult(int StartedCount, int StoppedCount, IReadOnlyList<string> FailedAppIds);

public sealed class AppReconciliationService(
    IDbContextFactory<NetPanelDbContext> contextFactory,
    IPlatformAdapter platformAdapter,
    AppControlService appControlService,
    AppReconciliationOptions options)
{
    public async Task<AppReconciliationResult> ReconcileAsync(CancellationToken cancellationToken)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        // All configured apps are part of the inventory. Only enabled apps are desired to run.
        var configuredApps = await context.Apps.AsNoTracking().Include(app => app.RuntimeState).ToListAsync(cancellationToken).ConfigureAwait(false);
        var enabledApps = configuredApps.Where(app => app.Enabled).ToArray();
        var disabledAppIds = configuredApps.Where(app => !app.Enabled).Select(app => app.Id.ToString("D")).ToHashSet(StringComparer.Ordinal);
        var configuredAppIds = configuredApps.Select(app => app.Id.ToString("D")).ToHashSet(StringComparer.Ordinal);

        var actualProcesses = await platformAdapter.QueryManagedAppsAsync(cancellationToken).ConfigureAwait(false);
        var actualAppIds = actualProcesses.Select(process => process.AppId).ToHashSet(StringComparer.Ordinal);

        // Claim running enabled apps: do nothing if already present.
        // Restore only enabled apps that are missing.
        var missingEnabledApps = enabledApps.Where(app => !actualAppIds.Contains(app.Id.ToString("D"))).ToArray();
        var failedAppIds = new ConcurrentBag<string>();
        var startedCount = 0;

        await Parallel.ForEachAsync(missingEnabledApps, new ParallelOptions
        {
            MaxDegreeOfParallelism = options.MaximumConcurrentStarts,
            CancellationToken = cancellationToken,
        }, async (app, token) =>
        {
            try
            {
                await appControlService.StartAsync(app.Id, token).ConfigureAwait(false);
                Interlocked.Increment(ref startedCount);
            }
            catch (Exception) when (!token.IsCancellationRequested)
            {
                failedAppIds.Add(app.Id.ToString("D"));
            }
        }).ConfigureAwait(false);

        // Stop:
        // 1) disabled apps that still have a managed process
        // 2) managed processes whose app no longer exists in configuration
        var processesToStop = actualProcesses
            .Where(process => disabledAppIds.Contains(process.AppId) || !configuredAppIds.Contains(process.AppId))
            .ToArray();
        foreach (var process in processesToStop)
        {
            await platformAdapter.StopAppAsync(process.AppId, StopMode.Graceful, cancellationToken).ConfigureAwait(false);
        }

        return new AppReconciliationResult(startedCount, processesToStop.Length, failedAppIds.OrderBy(id => id, StringComparer.Ordinal).ToArray());
    }
}

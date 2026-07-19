using CnetPanel.Shared.Platform;
using CnetPanel.Supervisor.Daemon.Control;

namespace CnetPanel.Supervisor.Daemon;

public sealed class Worker(
    ILogger<Worker> logger,
    IPlatformAdapter platformAdapter,
    AppReconciliationService reconciliationService,
    AppReconciliationOptions reconciliationOptions,
    AppLifecycleSupervisionService lifecycleSupervisionService,
    AppReadinessMonitoringService readinessMonitoringService,
    AppReadinessMonitoringOptions readinessMonitoringOptions) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("NetPanel daemon started with {PlatformAdapter}.", platformAdapter.GetType().Name);
        await Task.WhenAll(
            RunReconciliationLoopAsync(stoppingToken),
            RunReadinessMonitoringLoopAsync(stoppingToken)).ConfigureAwait(false);
    }

    private async Task RunReconciliationLoopAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(reconciliationOptions.Interval);
        do
        {
            try
            {
                await lifecycleSupervisionService.SuperviseAsync(cancellationToken).ConfigureAwait(false);
                var result = await reconciliationService.ReconcileAsync(cancellationToken).ConfigureAwait(false);
                if (result.FailedAppIds.Count != 0)
                {
                    logger.LogWarning("Application reconciliation failed for {ApplicationCount} applications.", result.FailedAppIds.Count);
                }
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                logger.LogError(exception, "Application reconciliation cycle failed.");
            }
        }
        while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false));
    }

    private async Task RunReadinessMonitoringLoopAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(readinessMonitoringOptions.Interval);
        do
        {
            try
            {
                await readinessMonitoringService.MonitorAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                logger.LogError(exception, "Application readiness monitoring cycle failed.");
            }
        }
        while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false));
    }
}

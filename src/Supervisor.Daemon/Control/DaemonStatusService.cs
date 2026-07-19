using CnetPanel.Shared.Platform;
using CnetPanel.Supervisor.Daemon.Data;
using Microsoft.EntityFrameworkCore;

namespace CnetPanel.Supervisor.Daemon.Control;

public sealed record DaemonStatusSnapshot(
    PlatformKind Platform,
    DateTimeOffset StartedAtUtc,
    bool DatabaseReady,
    int ConfiguredApps,
    int RunningApps,
    int FailedApps,
    int StoppedApps,
    InotifyCapacitySnapshot Inotify);

public sealed class DaemonStatusService(
    IDbContextFactory<NetPanelDbContext> contextFactory,
    IPlatformAdapter platformAdapter,
    DaemonRuntimeInfo runtimeInfo,
    IInotifyCapacityProbe? inotifyCapacityProbe = null)
{
    public async Task<DaemonStatusSnapshot> GetAsync(CancellationToken cancellationToken)
    {
        var inotify = await (inotifyCapacityProbe ?? new UnsupportedInotifyCapacityProbe()).GetAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            var apps = await context.Apps.AsNoTracking().Include(app => app.RuntimeState).ToListAsync(cancellationToken).ConfigureAwait(false);
            return new DaemonStatusSnapshot(
                platformAdapter.PlatformKind,
                runtimeInfo.StartedAtUtc,
                true,
                apps.Count,
                apps.Count(app => app.RuntimeState?.LastState is RuntimeState.Running or RuntimeState.Starting or RuntimeState.Stopping),
                apps.Count(app => app.RuntimeState?.LastState is RuntimeState.Failed or RuntimeState.Crashed or RuntimeState.Backoff),
                apps.Count(app => app.RuntimeState is null || app.RuntimeState.LastState == RuntimeState.Stopped),
                inotify);
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            return new DaemonStatusSnapshot(platformAdapter.PlatformKind, runtimeInfo.StartedAtUtc, false, 0, 0, 0, 0, inotify);
        }
    }
}

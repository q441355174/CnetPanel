using CnetPanel.Supervisor.Daemon.Data;

namespace CnetPanel.Supervisor.Daemon.Control;

public sealed record RestartSettings(
    ManagedAppRestartPolicy Policy,
    int MaxRestarts,
    int BaseDelayMilliseconds,
    int MaximumDelayMilliseconds,
    TimeSpan StableRunningThreshold);

public sealed record LifecycleTransition(RuntimeState State, int RestartCount, TimeSpan? RestartDelay, bool ShouldStart);

public sealed class AppLifecycleStateMachine
{
    public LifecycleTransition StartRequested() => new(RuntimeState.Starting, 0, null, true);

    public LifecycleTransition ReadinessPassed(int restartCount) => new(RuntimeState.Running, restartCount, null, false);

    public LifecycleTransition StopRequested() => new(RuntimeState.Stopping, 0, null, false);

    public LifecycleTransition Stopped() => new(RuntimeState.Stopped, 0, null, false);

    public LifecycleTransition ProcessExited(int exitCode, int restartCount, TimeSpan runningDuration, RestartSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var effectiveRestartCount = runningDuration >= settings.StableRunningThreshold ? 0 : restartCount;
        var shouldRestart = settings.Policy == ManagedAppRestartPolicy.Always ||
            (settings.Policy == ManagedAppRestartPolicy.OnFailure && exitCode != 0);
        if (!shouldRestart)
        {
            return Stopped();
        }

        if (effectiveRestartCount >= settings.MaxRestarts)
        {
            return new LifecycleTransition(RuntimeState.Failed, effectiveRestartCount, null, false);
        }

        var delay = ComputeBackoffDelay(effectiveRestartCount, settings);
        return new LifecycleTransition(RuntimeState.Backoff, effectiveRestartCount + 1, delay, false);
    }

    public LifecycleTransition BackoffElapsed(int restartCount) => new(RuntimeState.Starting, restartCount, null, true);

    public static TimeSpan ComputeBackoffDelay(int restartCount, RestartSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (restartCount < 0 || settings.BaseDelayMilliseconds < 1 || settings.MaximumDelayMilliseconds < settings.BaseDelayMilliseconds)
        {
            throw new ArgumentOutOfRangeException(nameof(settings));
        }

        var multiplier = Math.Pow(2, Math.Min(restartCount, 30));
        var delay = Math.Min(settings.BaseDelayMilliseconds * multiplier, settings.MaximumDelayMilliseconds);
        return TimeSpan.FromMilliseconds(delay);
    }
}

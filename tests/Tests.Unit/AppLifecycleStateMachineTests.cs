using CnetPanel.Supervisor.Daemon.Control;
using CnetPanel.Supervisor.Daemon.Data;

namespace Tests.Unit;

public sealed class AppLifecycleStateMachineTests
{
    private static readonly RestartSettings Settings = new(
        ManagedAppRestartPolicy.OnFailure,
        MaxRestarts: 3,
        BaseDelayMilliseconds: 1000,
        MaximumDelayMilliseconds: 60000,
        StableRunningThreshold: TimeSpan.FromMinutes(1));

    [Fact]
    public void FailedProcess_EntersBackoffWithExponentialDelay()
    {
        var transition = new AppLifecycleStateMachine().ProcessExited(1, 2, TimeSpan.FromSeconds(10), Settings);

        Assert.Equal(RuntimeState.Backoff, transition.State);
        Assert.Equal(3, transition.RestartCount);
        Assert.Equal(TimeSpan.FromSeconds(4), transition.RestartDelay);
    }

    [Fact]
    public void StableProcess_ResetsRestartCounter()
    {
        var transition = new AppLifecycleStateMachine().ProcessExited(1, 2, TimeSpan.FromMinutes(2), Settings);

        Assert.Equal(RuntimeState.Backoff, transition.State);
        Assert.Equal(1, transition.RestartCount);
        Assert.Equal(TimeSpan.FromSeconds(1), transition.RestartDelay);
    }

    [Fact]
    public void RestartLimit_EntersFailedState()
    {
        var transition = new AppLifecycleStateMachine().ProcessExited(1, 3, TimeSpan.Zero, Settings);

        Assert.Equal(RuntimeState.Failed, transition.State);
        Assert.False(transition.ShouldStart);
    }

    [Fact]
    public void SuccessfulExit_WithOnFailurePolicyStops()
    {
        var transition = new AppLifecycleStateMachine().ProcessExited(0, 0, TimeSpan.Zero, Settings);

        Assert.Equal(RuntimeState.Stopped, transition.State);
    }
}

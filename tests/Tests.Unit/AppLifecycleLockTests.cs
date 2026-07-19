using CnetPanel.Supervisor.Daemon.Control;

namespace Tests.Unit;

public sealed class AppLifecycleLockTests
{
    [Fact]
    public async Task Acquire_SerializesSameApplication()
    {
        var lifecycleLock = new AppLifecycleLock();
        var appId = Guid.NewGuid();
        var first = await lifecycleLock.AcquireAsync(appId, CancellationToken.None);
        var entered = false;
        var waiting = Task.Run(async () =>
        {
            await using var second = await lifecycleLock.AcquireAsync(appId, CancellationToken.None);
            entered = true;
        });

        await Task.Delay(50);
        Assert.False(entered);
        await first.DisposeAsync();
        await waiting;
        Assert.True(entered);
    }

    [Fact]
    public async Task Acquire_CancelsWhileWaitingWithoutReleasingHolder()
    {
        var lifecycleLock = new AppLifecycleLock();
        var appId = Guid.NewGuid();
        await using var held = await lifecycleLock.AcquireAsync(appId, CancellationToken.None);
        using var cancellation = new CancellationTokenSource();
        var waiting = lifecycleLock.AcquireAsync(appId, cancellation.Token);

        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await waiting);
        Assert.Equal(1, lifecycleLock.EntryCount);
    }

    [Fact]
    public async Task Acquire_AllowsDifferentApplicationsInParallel()
    {
        var lifecycleLock = new AppLifecycleLock();
        await using var first = await lifecycleLock.AcquireAsync(Guid.NewGuid(), CancellationToken.None);

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(1));
        await using var second = await lifecycleLock.AcquireAsync(Guid.NewGuid(), timeout.Token);
    }

    [Fact]
    public async Task Acquire_RemovesEntryAfterRelease()
    {
        var lifecycleLock = new AppLifecycleLock();
        await using (await lifecycleLock.AcquireAsync(Guid.NewGuid(), CancellationToken.None))
        {
            Assert.Equal(1, lifecycleLock.EntryCount);
        }

        Assert.Equal(0, lifecycleLock.EntryCount);
    }
}

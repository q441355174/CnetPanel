using System.Collections.Concurrent;

namespace CnetPanel.Supervisor.Daemon.Control;

public sealed class AppLifecycleLock
{
    private readonly ConcurrentDictionary<Guid, Entry> entries = new();

    public async Task<IAsyncDisposable> AcquireAsync(Guid appId, CancellationToken cancellationToken)
    {
        var entry = entries.GetOrAdd(appId, static _ => new Entry());
        Interlocked.Increment(ref entry.ReferenceCount);
        try
        {
            await entry.Semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
            return new Releaser(this, appId, entry);
        }
        catch
        {
            ReleaseReference(appId, entry);
            throw;
        }
    }

    public int EntryCount => entries.Count;

    private void Release(Guid appId, Entry entry)
    {
        entry.Semaphore.Release();
        ReleaseReference(appId, entry);
    }

    private void ReleaseReference(Guid appId, Entry entry)
    {
        if (Interlocked.Decrement(ref entry.ReferenceCount) == 0)
        {
            entries.TryRemove(new KeyValuePair<Guid, Entry>(appId, entry));
        }
    }

    private sealed class Entry
    {
        internal SemaphoreSlim Semaphore { get; } = new(1, 1);
        internal int ReferenceCount;
    }

    private sealed class Releaser(AppLifecycleLock owner, Guid appId, Entry entry) : IAsyncDisposable
    {
        private AppLifecycleLock? owner = owner;

        public ValueTask DisposeAsync()
        {
            Interlocked.Exchange(ref owner, null)?.Release(appId, entry);
            return ValueTask.CompletedTask;
        }
    }
}

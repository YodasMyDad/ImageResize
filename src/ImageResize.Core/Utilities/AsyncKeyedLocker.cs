namespace ImageResize.Core.Utilities;

/// <summary>
/// Reference-counted asynchronous per-key locker preventing concurrent work on the same key
/// without races, leaks, or premature eviction while waiters are queued.
/// </summary>
internal sealed class AsyncKeyedLocker
{
    private readonly Dictionary<string, RefCountedLock> _locks = new(StringComparer.Ordinal);
    private readonly Lock _gate = new();

    /// <summary>
    /// Acquires exclusive asynchronous access for <paramref name="key"/>.
    /// </summary>
    public async Task<Releaser> LockAsync(string key, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(key);

        RefCountedLock entry;
        lock (_gate)
        {
            if (!_locks.TryGetValue(key, out entry!))
            {
                entry = new RefCountedLock();
                _locks[key] = entry;
            }

            entry.RefCount++;
        }

        try
        {
            await entry.Semaphore.WaitAsync(ct).ConfigureAwait(false);
        }
        catch
        {
            DecrementAndMaybeRemove(key, entry);
            throw;
        }

        return new Releaser(this, key, entry);
    }

    /// <summary>Current number of active tracked keys (intended for diagnostics/tests).</summary>
    internal int ActiveKeyCount
    {
        get
        {
            lock (_gate)
            {
                return _locks.Count;
            }
        }
    }

    private void Release(string key, RefCountedLock entry)
    {
        entry.Semaphore.Release();
        DecrementAndMaybeRemove(key, entry);
    }

    private void DecrementAndMaybeRemove(string key, RefCountedLock entry)
    {
        var shouldDispose = false;
        lock (_gate)
        {
            entry.RefCount--;
            if (entry.RefCount == 0)
            {
                _locks.Remove(key);
                shouldDispose = true;
            }
        }

        if (shouldDispose)
            entry.Semaphore.Dispose();
    }

    internal sealed class Releaser(AsyncKeyedLocker owner, string key, RefCountedLock entry)
        : IDisposable, IAsyncDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
                owner.Release(key, entry);
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }

    internal sealed class RefCountedLock
    {
        public SemaphoreSlim Semaphore { get; } = new(1, 1);
        public int RefCount { get; set; }
    }
}

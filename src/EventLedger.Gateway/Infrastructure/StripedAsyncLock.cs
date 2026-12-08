namespace EventLedger.Gateway.Infrastructure;

/// <summary>
/// Serialises work per key without unbounded memory growth: keys hash onto a fixed set of semaphores.
/// Used so concurrent submissions of the same eventId are processed one at a time (the duplicate then
/// observes the winner's committed result). The database primary key remains the final safety net.
/// </summary>
public sealed class StripedAsyncLock
{
    private readonly SemaphoreSlim[] _stripes;

    public StripedAsyncLock(int stripes = 256)
    {
        _stripes = Enumerable.Range(0, stripes).Select(_ => new SemaphoreSlim(1, 1)).ToArray();
    }

    public async Task<IDisposable> AcquireAsync(string key, CancellationToken ct)
    {
        var index = (uint)StringComparer.Ordinal.GetHashCode(key) % (uint)_stripes.Length;
        var semaphore = _stripes[index];
        await semaphore.WaitAsync(ct).ConfigureAwait(false);
        return new Releaser(semaphore);
    }

    private sealed class Releaser(SemaphoreSlim semaphore) : IDisposable
    {
        private int _released;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0)
            {
                semaphore.Release();
            }
        }
    }
}

using Microsoft.Extensions.Caching.Distributed;

namespace Booking.Infrastructure.Caching;

/// <summary>
/// HybridCache's L2: every Redis error becomes a miss (reads) or a no-op (writes), and the shared
/// <see cref="RedisCircuit"/> skips Redis while it is open, so a Redis outage costs speed, never a search (P5).
/// </summary>
public sealed class ResilientDistributedCache(IDistributedCache inner, RedisCircuit circuit, CacheMetrics metrics) : IDistributedCache, IDisposable
{
    public byte[]? Get(string key) => Run(() => inner.Get(key), "get");

    public async Task<byte[]?> GetAsync(string key, CancellationToken token = default) =>
        await RunAsync(async () => await inner.GetAsync(key, token), "get");

    public void Set(string key, byte[] value, DistributedCacheEntryOptions options) =>
        Run(() => { inner.Set(key, value, options); return true; }, "set");

    public Task SetAsync(string key, byte[] value, DistributedCacheEntryOptions options, CancellationToken token = default) =>
        RunAsync(async () => { await inner.SetAsync(key, value, options, token); return true; }, "set");

    public void Refresh(string key) => Run(() => { inner.Refresh(key); return true; }, "refresh");

    public Task RefreshAsync(string key, CancellationToken token = default) =>
        RunAsync(async () => { await inner.RefreshAsync(key, token); return true; }, "refresh");

    public void Remove(string key) => Run(() => { inner.Remove(key); return true; }, "remove");

    public Task RemoveAsync(string key, CancellationToken token = default) =>
        RunAsync(async () => { await inner.RemoveAsync(key, token); return true; }, "remove");

    public void Dispose() => (inner as IDisposable)?.Dispose();

    private T? Run<T>(Func<T> operation, string name)
    {
        if (circuit.IsOpen)
        {
            return default;
        }

        try
        {
            var result = operation();
            circuit.Success();
            return result;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            circuit.Failure();
            metrics.Error(name);
            return default;
        }
    }

    private async Task<T?> RunAsync<T>(Func<Task<T>> operation, string name)
    {
        if (circuit.IsOpen)
        {
            return default;
        }

        try
        {
            var result = await operation();
            circuit.Success();
            return result;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            circuit.Failure();
            metrics.Error(name);
            return default;
        }
    }
}

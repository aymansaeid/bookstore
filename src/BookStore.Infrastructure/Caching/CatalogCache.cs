using System.Collections.Concurrent;
using Microsoft.Extensions.Caching.Memory;

namespace BookStore.Infrastructure.Caching;

/// In-memory cache for the catalog's expensive, shared reads: filter counts,
/// category counts, browse pages.
///
/// - One computation per key at a time: when an entry expires during a busy
///   hour, one request recomputes it and the rest wait for that result.
/// - An admin edit empties it at once (see CatalogCacheInvalidator).
/// - Bounded: endless different searches can't fill the server's memory.
///
/// Stock levels may be up to the lifetime old. That only affects what is
/// DISPLAYED; checkout always reserves against the database.
public sealed class CatalogCache : IDisposable
{
    public static readonly TimeSpan CountsLifetime = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan BooksLifetime = TimeSpan.FromMinutes(1);

    /// In units of one book or one set of counts. A book with its description is
    /// a few KB, so a full cache stays well under 100 MB.
    private const int Capacity = 10_000;

    private readonly MemoryCache _cache = new(new MemoryCacheOptions { SizeLimit = Capacity });
    private readonly ConcurrentDictionary<string, Lazy<Task<object>>> _running = new(StringComparer.Ordinal);
    private long _generation;

    /// `compute` runs detached from the caller's request: if that visitor closes
    /// the page, the others waiting for the same result still get it. It must
    /// therefore use its own DI scope, never the caller's DbContext.
    public async Task<T> GetOrCreateAsync<T>(
        string key, TimeSpan lifetime, Func<Task<T>> compute, CancellationToken ct = default,
        Func<T, int>? sizeOf = null) where T : notnull
    {
        // The generation is part of the key: a result computed from data that
        // was edited meanwhile lands under the old key and is never served.
        var fullKey = $"{Interlocked.Read(ref _generation)}|{key}";

        if (_cache.TryGetValue(fullKey, out var cached))
            return (T)cached!;

        var running = _running.GetOrAdd(fullKey, k => new Lazy<Task<object>>(() => ComputeAsync(k, lifetime, compute, sizeOf)));
        return (T)await running.Value.WaitAsync(ct);
    }

    public void Clear() => Interlocked.Increment(ref _generation);

    public void Dispose() => _cache.Dispose();

    private async Task<object> ComputeAsync<T>(
        string fullKey, TimeSpan lifetime, Func<Task<T>> compute, Func<T, int>? sizeOf) where T : notnull
    {
        // Leave the caller's thread first, so GetOrAdd has stored this task
        // before the finally below can remove it.
        await Task.Yield();

        try
        {
            var value = await compute();
            _cache.Set(fullKey, value, new MemoryCacheEntryOptions
            {
                AbsoluteExpirationRelativeToNow = lifetime,
                Size = Math.Max(1, sizeOf?.Invoke(value) ?? 1)
            });
            return value;
        }
        finally
        {
            // Failures are never cached: the next request tries again.
            _running.TryRemove(fullKey, out _);
        }
    }
}

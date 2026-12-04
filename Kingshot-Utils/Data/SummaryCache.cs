using System.Collections.Concurrent;

namespace Kingshot_Utils.Data;

/// <summary>
/// Short-lived cache for expensive summary queries. Concurrent callers for the same key share one in-flight factory
/// call, a factory that throws caches nothing, and the cache holds at most <see cref="MaxEntries"/> keys (oldest
/// inserted is dropped first) so a flood of distinct query shapes cannot grow memory without bound.
/// </summary>
public sealed class SummaryCache(TimeProvider time)
{
    public const int MaxEntries = 200;

    private sealed record Entry(DateTimeOffset Expires, long Seq, Lazy<Task<object?>> Task);

    private readonly ConcurrentDictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private readonly Lock _gate = new();
    private long _seq;

    public async Task<T> GetOrAddAsync<T>(string key, TimeSpan ttl, Func<Task<T>> factory, CancellationToken waitCancellation = default)
    {
        waitCancellation.ThrowIfCancellationRequested();
        if (ttl <= TimeSpan.Zero)
            return await factory().WaitAsync(waitCancellation);

        Entry entry;
        lock (_gate)
        {
            var now = time.GetUtcNow();
            if (!_entries.TryGetValue(key, out entry!) || entry.Expires <= now)
            {
                Evict(now);
                entry = new Entry(
                    now + ttl,
                    ++_seq,
                    new Lazy<Task<object?>>(() => LoadAsync(factory, key, entry), LazyThreadSafetyMode.ExecutionAndPublication)
                );
                _entries[key] = entry;
            }
        }

        return (T)(await entry.Task.Value.WaitAsync(waitCancellation))!;
    }

    /// <summary>Drops a cached value so the next caller loads it afresh (the data behind it just changed).</summary>
    public void Remove(string key) => _entries.TryRemove(key, out _);

    // Failed loads remove themselves even if all callers have stopped waiting.
    private async Task<object?> LoadAsync<T>(Func<Task<T>> factory, string key, Entry entry)
    {
        try
        {
            return await factory();
        }
        catch
        {
            _entries.TryRemove(new KeyValuePair<string, Entry>(key, entry));
            throw;
        }
    }

    // Caller holds _gate. Drops expired entries, then the oldest, until there is room for one more.
    private void Evict(DateTimeOffset now)
    {
        foreach (var (key, entry) in _entries)
            if (entry.Expires <= now)
                _entries.TryRemove(new KeyValuePair<string, Entry>(key, entry));

        while (_entries.Count >= MaxEntries)
        {
            var oldest = _entries.MinBy(pair => pair.Value.Seq);
            _entries.TryRemove(oldest);
        }
    }
}

using System.Collections.Concurrent;

namespace Kingshot_Utils.MightPulse;

/// <summary>
/// In-memory store of MightPulse results. Each entry is "fresh" for a per-call TTL and kept as a stale fallback
/// for <see cref="StaleRetention"/>. Memory is bounded: <see cref="Set{T}"/> sweeps expired entries at most once
/// every <see cref="SweepInterval"/>, and past <c>maxEntries</c> the oldest entries are evicted. Time comes from
/// <see cref="TimeProvider"/>.
/// </summary>
public sealed class MightPulseCache
{
    public const int DefaultMaxEntries = 20_000;
    public static readonly TimeSpan StaleRetention = TimeSpan.FromHours(24);
    public static readonly TimeSpan SweepInterval = TimeSpan.FromMinutes(10);

    private sealed record Entry(object Value, DateTimeOffset StoredAt);

    private readonly ConcurrentDictionary<string, Entry> _entries = new();
    private readonly TimeProvider _time;
    private readonly int _maxEntries;
    private readonly object _maintenance = new();
    private DateTimeOffset _lastSweep;

    public MightPulseCache(TimeProvider time, int maxEntries = DefaultMaxEntries)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxEntries, 1);
        _time = time;
        _maxEntries = maxEntries;
        _lastSweep = time.GetUtcNow();
    }

    public int Count => _entries.Count;

    public void Set<T>(string key, MightPulseResult<T> result)
    {
        var now = _time.GetUtcNow();
        _entries[key] = new Entry(result, now);
        Maintain(now);
    }

    /// <summary>Amortised upkeep: one sweep per interval, and an eviction pass only when over the cap.</summary>
    private void Maintain(DateTimeOffset now)
    {
        var sweepDue = now - _lastSweep >= SweepInterval;
        if (!sweepDue && _entries.Count <= _maxEntries)
            return;
        if (!Monitor.TryEnter(_maintenance))
            return; // another thread is already doing it
        try
        {
            if (now - _lastSweep >= SweepInterval)
            {
                _lastSweep = now;
                foreach (var kv in _entries)
                {
                    if (now - kv.Value.StoredAt > StaleRetention)
                        _entries.TryRemove(kv);
                }
            }

            var over = _entries.Count - _maxEntries;
            if (over > 0)
            {
                // Evict down to 90% of the cap so a full cache does not sort on every Set.
                var evict = over + _maxEntries / 10;
                foreach (var kv in _entries.ToArray().OrderBy(kv => kv.Value.StoredAt).Take(evict))
                {
                    _entries.TryRemove(kv);
                }
            }
        }
        finally
        {
            Monitor.Exit(_maintenance);
        }
    }

    /// <summary>The stored result and its age, or null when nothing (or only an expired copy) is stored.</summary>
    public (MightPulseResult<T> Result, TimeSpan Age)? Get<T>(string key)
    {
        if (!_entries.TryGetValue(key, out var e) || e.Value is not MightPulseResult<T> r)
            return null;
        var age = _time.GetUtcNow() - e.StoredAt;
        if (age > StaleRetention)
        {
            _entries.TryRemove(new KeyValuePair<string, Entry>(key, e));
            return null;
        }
        return (r, age < TimeSpan.Zero ? TimeSpan.Zero : age);
    }

    /// <summary>How long ago <paramref name="key"/> was stored under any result type, or null when nothing (or only an expired copy) is stored. Read-only.</summary>
    public TimeSpan? AgeOf(string key)
    {
        if (!_entries.TryGetValue(key, out var e))
            return null;
        var age = _time.GetUtcNow() - e.StoredAt;
        return age > StaleRetention ? null : age < TimeSpan.Zero ? TimeSpan.Zero : age;
    }

    public void Remove(string key) => _entries.TryRemove(key, out _);

    public void Clear() => _entries.Clear();
}

using System.Collections.Concurrent;

namespace Kingshot_Utils.MightPulse;

/// <summary>
/// In-memory store of successful MightPulse results. Each entry is "fresh" for a per-call TTL and
/// kept as a stale fallback for <see cref="StaleRetention"/>. Time comes from <see cref="TimeProvider"/>.
/// </summary>
public sealed class MightPulseCache(TimeProvider time)
{
    public static readonly TimeSpan StaleRetention = TimeSpan.FromHours(24);

    private sealed record Entry(object Value, DateTimeOffset StoredAt);

    private readonly ConcurrentDictionary<string, Entry> _entries = new();

    public int Count => _entries.Count;

    public void Set<T>(string key, MightPulseResult<T> result) =>
        _entries[key] = new Entry(result, time.GetUtcNow());

    /// <summary>The stored result and its age, or null when nothing (or only an expired copy) is stored.</summary>
    public (MightPulseResult<T> Result, TimeSpan Age)? Get<T>(string key)
    {
        if (!_entries.TryGetValue(key, out var e) || e.Value is not MightPulseResult<T> r) return null;
        var age = time.GetUtcNow() - e.StoredAt;
        if (age > StaleRetention)
        {
            _entries.TryRemove(new KeyValuePair<string, Entry>(key, e));
            return null;
        }
        return (r, age < TimeSpan.Zero ? TimeSpan.Zero : age);
    }

    public void Clear() => _entries.Clear();
}

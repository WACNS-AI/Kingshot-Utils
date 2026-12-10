using System.Collections.Concurrent;

namespace Kingshot_Utils.Features.Notifications.Push;

/// <summary>
/// A small per-key allowance for the push endpoints (subscribe and renew per visitor, the test push per user). Kept in memory: the limits
/// are settings (<c>notify.push.subscribe_per_hour</c>, <c>notify.push.test_cooldown_seconds</c>), so they need no limiter policy of their own.
/// </summary>
public sealed class PushRateGate(TimeProvider time)
{
    private readonly ConcurrentDictionary<string, Queue<DateTime>> _hits = new(StringComparer.Ordinal);

    /// <summary>Counts one use and returns true when the key has not used up <paramref name="limit"/> uses within <paramref name="window"/>.</summary>
    public bool TryTake(string key, int limit, TimeSpan window)
    {
        if (limit <= 0)
            return true;
        var now = time.GetUtcNow().UtcDateTime;
        if (_hits.Count > 20000)
            Sweep(now - window);
        var queue = _hits.GetOrAdd(key, _ => new Queue<DateTime>());
        lock (queue)
        {
            while (queue.Count > 0 && queue.Peek() <= now - window)
                queue.Dequeue();
            if (queue.Count >= limit)
                return false;
            queue.Enqueue(now);
            return true;
        }
    }

    private void Sweep(DateTime oldest)
    {
        foreach (var (key, queue) in _hits)
            lock (queue)
                if (queue.Count == 0 || queue.Peek() <= oldest && queue.All(t => t <= oldest))
                    _hits.TryRemove(key, out _);
    }
}

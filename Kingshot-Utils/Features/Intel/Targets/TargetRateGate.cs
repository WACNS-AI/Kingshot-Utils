using System.Collections.Concurrent;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Intel.Targets;

/// <summary>
/// The per-user limit on target changes (add, edit, move, remove, groups): at most <c>targets.changes_per_hour</c> in any rolling hour. Kept in memory
/// (a restart forgets it, which only ever lets a user do more for a moment). Each user has their own window, so one user cannot use up another's.
/// </summary>
public sealed class TargetRateGate(ISettings settings, TimeProvider time)
{
    private readonly ConcurrentDictionary<long, Queue<DateTimeOffset>> _windows = new();

    /// <summary>True and counts the change when the user is under the limit; false when this change would be over it.</summary>
    public bool TryTake(long userId)
    {
        var limit = settings.Current(TargetSettings.ChangesPerHour);
        var now = time.GetUtcNow();
        var queue = _windows.GetOrAdd(userId, _ => new Queue<DateTimeOffset>());
        lock (queue)
        {
            while (queue.Count > 0 && now - queue.Peek() >= TimeSpan.FromHours(1))
                queue.Dequeue();
            if (queue.Count >= limit)
                return false;
            queue.Enqueue(now);
            return true;
        }
    }
}

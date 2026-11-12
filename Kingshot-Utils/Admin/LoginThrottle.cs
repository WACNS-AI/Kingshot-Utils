using System.Collections.Concurrent;

namespace Kingshot_Utils.Admin;

/// <summary>Per-IP brute-force guard for the owner login: 5 failures lock that IP out for 5 minutes.</summary>
public sealed class LoginThrottle(TimeProvider time)
{
    public const int MaxFailures = 5;
    public static readonly TimeSpan LockDuration = TimeSpan.FromMinutes(5);

    private sealed class Entry
    {
        public int Failures;
        public DateTimeOffset? LockedUntil;
    }

    private readonly ConcurrentDictionary<string, Entry> _entries = new(StringComparer.Ordinal);

    public bool IsLockedOut(string ip)
    {
        if (!_entries.TryGetValue(ip, out var entry))
        {
            return false;
        }

        lock (entry)
        {
            if (entry.LockedUntil is not { } until)
            {
                return false;
            }

            if (time.GetUtcNow() < until)
            {
                return true;
            }

            // Lock lapsed: start counting afresh and drop the idle entry.
            _entries.TryRemove(ip, out _);
            return false;
        }
    }

    public void RecordFailure(string ip)
    {
        var entry = _entries.GetOrAdd(ip, _ => new Entry());
        lock (entry)
        {
            var now = time.GetUtcNow();
            if (entry.LockedUntil is { } until)
            {
                if (now < until)
                {
                    return;
                }

                entry.LockedUntil = null;
                entry.Failures = 0;
            }

            if (++entry.Failures >= MaxFailures)
            {
                entry.LockedUntil = now + LockDuration;
            }
        }
    }

    public void Reset(string ip) => _entries.TryRemove(ip, out _);
}

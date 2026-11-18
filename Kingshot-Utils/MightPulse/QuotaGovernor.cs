namespace Kingshot_Utils.MightPulse;

/// <summary>
/// Decides whether another MightPulse call may be spent, from the last observed rate-limit
/// headers and any Retry-After block. Thread-safe singleton.
/// </summary>
public sealed class QuotaGovernor(TimeProvider time)
{
    private readonly object _gate = new();
    private RateLimitSnapshot? _latest;
    private DateTimeOffset _blockedUntil = DateTimeOffset.MinValue;
    private readonly Dictionary<long, DateTimeOffset> _minuteStarts = new();
    private readonly HashSet<long> _inFlight = [];
    private long _nextReservation;

    public RateLimitSnapshot? Latest
    {
        get
        {
            lock (_gate)
                return _latest;
        }
    }

    /// <summary>When a Retry-After block ends, or null when the key is not blocked.</summary>
    public DateTimeOffset? BlockedUntil
    {
        get
        {
            var now = time.GetUtcNow();
            lock (_gate)
                return now < _blockedUntil ? _blockedUntil : null;
        }
    }

    public void Observe(RateLimitSnapshot s)
    {
        lock (_gate)
            _latest = s;
    }

    /// <summary>Refuse all calls for <paramref name="retryAfter"/>. Never shortens an existing block.</summary>
    public void Block(TimeSpan retryAfter)
    {
        var until = time.GetUtcNow() + retryAfter;
        lock (_gate)
        {
            if (until > _blockedUntil)
                _blockedUntil = until;
        }
    }

    public bool CanSpend(CallPriority p, int interactiveDailyReserve)
    {
        var now = time.GetUtcNow();
        lock (_gate)
            return CanSpendLocked(p, interactiveDailyReserve, now);
    }

    /// <summary>Atomically reserves a local minute slot and a concurrent call slot for one key.</summary>
    public long? TryReserve(CallPriority priority, int maxConcurrent, int minuteSharePercent)
    {
        var now = time.GetUtcNow();
        lock (_gate)
        {
            if (!CanSpendLocked(priority, 0, now) || _inFlight.Count >= Math.Max(1, maxConcurrent))
                return null;
            foreach (var (id, started) in _minuteStarts.ToArray())
                if (now - started >= TimeSpan.FromMinutes(1))
                    _minuteStarts.Remove(id);
            var limit = _latest?.LimitMinute is > 0 ? _latest.LimitMinute.Value : 60;
            var share = priority == CallPriority.Background ? Math.Clamp(minuteSharePercent, 1, 100) : 100;
            if (_minuteStarts.Count >= Math.Max(1, limit * share / 100))
                return null;
            var reservation = ++_nextReservation;
            _minuteStarts[reservation] = now;
            _inFlight.Add(reservation);
            return reservation;
        }
    }

    /// <summary>Ends a call. Only a confirmed free response returns its minute slot.</summary>
    public void Complete(long reservation, bool freeCall = false)
    {
        if (reservation == 0)
            return;
        lock (_gate)
        {
            _inFlight.Remove(reservation);
            if (freeCall)
                _minuteStarts.Remove(reservation);
        }
    }

    private bool CanSpendLocked(CallPriority p, int interactiveDailyReserve, DateTimeOffset now)
    {
        if (now < _blockedUntil)
            return false;
        var s = _latest;
        if (s is null)
            return true;
        if (s.RemainingMinute is <= 0 && (s.ResetMinute is null || now < s.ResetMinute))
            return false;
        var remainingDay = s.ResetDay is { } reset && now >= reset ? s.LimitDay : s.RemainingDay;
        if (remainingDay is <= 0)
            return false;
        return p != CallPriority.Background || remainingDay > interactiveDailyReserve || remainingDay is null;
    }
}

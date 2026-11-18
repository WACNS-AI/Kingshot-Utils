namespace Kingshot_Utils.MightPulse;

/// <summary>
/// Decides whether another MightPulse call may be spent, from the last observed rate-limit
/// headers and any Retry-After block. Thread-safe per-account-group state.
/// </summary>
public sealed class QuotaGovernor(TimeProvider time)
{
    private readonly object _gate = new();
    private RateLimitSnapshot? _latest;
    private DateTimeOffset _blockedUntil = DateTimeOffset.MinValue;
    private readonly Dictionary<long, DateTimeOffset> _minuteStarts = new();
    private readonly HashSet<long> _inFlight = [];
    private readonly Dictionary<(QuotaGovernor Source, long Reservation), long> _importedMinuteStarts = new();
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

    /// <summary>Carry the stricter quota, block and minute reservations across an account-group edit.</summary>
    public void MergeStateFrom(QuotaGovernor source)
    {
        if (ReferenceEquals(this, source))
            return;
        RateLimitSnapshot? latest;
        DateTimeOffset blockedUntil;
        KeyValuePair<long, DateTimeOffset>[] minuteStarts;
        lock (source._gate)
        {
            latest = source._latest;
            blockedUntil = source._blockedUntil;
            minuteStarts = source._minuteStarts.ToArray();
        }

        lock (_gate)
        {
            _latest = Stricter(_latest, latest);
            if (blockedUntil > _blockedUntil)
                _blockedUntil = blockedUntil;
            foreach (var (reservation, started) in minuteStarts)
            {
                var key = (source, reservation);
                if (!_importedMinuteStarts.ContainsKey(key))
                {
                    var imported = ++_nextReservation;
                    _importedMinuteStarts[key] = imported;
                    _minuteStarts[imported] = started;
                }
            }
        }
    }

    private static RateLimitSnapshot? Stricter(RateLimitSnapshot? current, RateLimitSnapshot? incoming)
    {
        if (current is null) return incoming;
        if (incoming is null) return current;
        static int? Lower(int? a, int? b) => a is null ? b : b is null ? a : Math.Min(a.Value, b.Value);
        static DateTimeOffset? Later(DateTimeOffset? a, DateTimeOffset? b) => a is null ? b : b is null ? a : a > b ? a : b;
        return new RateLimitSnapshot(
            Lower(current.LimitMinute, incoming.LimitMinute),
            Lower(current.RemainingMinute, incoming.RemainingMinute),
            Later(current.ResetMinute, incoming.ResetMinute),
            Lower(current.LimitDay, incoming.LimitDay),
            Lower(current.RemainingDay, incoming.RemainingDay),
            Later(current.ResetDay, incoming.ResetDay)
        );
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
            foreach (var (key, imported) in _importedMinuteStarts.ToArray())
                if (!_minuteStarts.ContainsKey(imported))
                    _importedMinuteStarts.Remove(key);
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

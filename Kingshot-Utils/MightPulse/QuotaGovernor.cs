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
    // Keep the original reservation identity when state moves between groups, so a split and merge cannot count it twice.
    private readonly Dictionary<(QuotaGovernor Origin, long Reservation), DateTimeOffset> _minuteStarts = new();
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
            _latest = s is { RemainingMinute: <= 0, ResetMinute: null }
                ? s with { ResetMinute = time.GetUtcNow().AddMinutes(1) }
                : s;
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
        KeyValuePair<(QuotaGovernor Origin, long Reservation), DateTimeOffset>[] minuteStarts;
        lock (source._gate)
        {
            latest = source._latest;
            blockedUntil = source._blockedUntil;
            minuteStarts = source._minuteStarts.ToArray();
        }

        lock (_gate)
        {
            _latest = Stricter(_latest, latest, time.GetUtcNow());
            if (blockedUntil > _blockedUntil)
                _blockedUntil = blockedUntil;
            foreach (var (identity, started) in minuteStarts)
                _minuteStarts.TryAdd(identity, started);
        }
    }

    /// <summary>Return a confirmed free call's copied minute slot after its key moved to this group.</summary>
    public void ReturnImportedFreeCall(QuotaGovernor origin, long reservation)
    {
        lock (_gate)
            _minuteStarts.Remove((origin, reservation));
    }

    private static RateLimitSnapshot? Stricter(RateLimitSnapshot? current, RateLimitSnapshot? incoming, DateTimeOffset now)
    {
        static RateLimitSnapshot? Normalize(RateLimitSnapshot? snapshot, DateTimeOffset now) => snapshot is null ? null : snapshot with
        {
            RemainingMinute = snapshot.ResetMinute is { } minuteReset && minuteReset <= now
                ? snapshot.LimitMinute : snapshot.RemainingMinute,
            ResetMinute = snapshot.ResetMinute is { } minuteResetForClear && minuteResetForClear <= now ? null : snapshot.ResetMinute,
            RemainingDay = snapshot.ResetDay is { } dayReset && dayReset <= now
                ? snapshot.LimitDay : snapshot.RemainingDay,
            ResetDay = snapshot.ResetDay is { } dayResetForClear && dayResetForClear <= now ? null : snapshot.ResetDay,
        };
        current = Normalize(current, now);
        incoming = Normalize(incoming, now);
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

    /// <summary>Atomically reserves local minute and concurrent slots while protecting the account’s daily reserve.</summary>
    public long? TryReserve(CallPriority priority, int maxConcurrent, int minuteSharePercent, int interactiveDailyReserve = 0)
    {
        var now = time.GetUtcNow();
        lock (_gate)
        {
            if (!CanSpendLocked(priority, interactiveDailyReserve, now) || _inFlight.Count >= Math.Max(1, maxConcurrent))
                return null;
            if (priority == CallPriority.Background && _latest?.RemainingDailyAt(now) is { } remaining
                && (long)remaining - _inFlight.Count <= interactiveDailyReserve)
                return null;
            foreach (var (id, started) in _minuteStarts.ToArray())
                if (now - started >= TimeSpan.FromMinutes(1))
                    _minuteStarts.Remove(id);
            var limit = _latest?.LimitMinute is > 0 ? _latest.LimitMinute.Value : 60;
            var share = priority == CallPriority.Background ? Math.Clamp(minuteSharePercent, 1, 100) : 100;
            if (_minuteStarts.Count >= Math.Max(1, limit * share / 100))
                return null;
            var reservation = ++_nextReservation;
            _minuteStarts[(this, reservation)] = now;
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
                _minuteStarts.Remove((this, reservation));
        }
    }

    private bool CanSpendLocked(CallPriority p, int interactiveDailyReserve, DateTimeOffset now)
    {
        if (now < _blockedUntil)
            return false;
        var s = _latest;
        if (s is null)
            return true;
        if (s.RemainingMinute is <= 0 && s.ResetMinute > now)
            return false;
        var remainingDay = s.RemainingDailyAt(now);
        if (remainingDay is <= 0)
            return false;
        return p != CallPriority.Background || remainingDay > interactiveDailyReserve || remainingDay is null;
    }
}

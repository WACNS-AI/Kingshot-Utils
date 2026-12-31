namespace Kingshot_Utils.MightPulse;

/// <summary>
/// Decides whether another MightPulse call may be spent, from the last observed rate-limit
/// headers and any Retry-After block. Thread-safe per-account-group state.
/// </summary>
public sealed class QuotaGovernor(TimeProvider time)
{
    /// <summary>One call's share of the local minute count: what it cost, until when it counts, and how many answers had been seen when it began.</summary>
    private readonly record struct MinuteSlot(RequestCost Cost, DateTimeOffset Until, long SeenAnswers);

    private readonly object _gate = new();
    private RateLimitSnapshot? _latest;
    private DateTimeOffset _blockedUntil = DateTimeOffset.MinValue;
    // Keep the original reservation identity when state moves between groups, so a split and merge cannot count it twice.
    private readonly Dictionary<(QuotaGovernor Origin, long Reservation), MinuteSlot> _minuteSlots = new();
    private readonly Dictionary<long, int> _inFlight = new(); // the requests each running call costs
    private long _nextReservation;
    private long _seenAnswers;
    private long _latestAnswered; // the call _latest came with; 0 when that is not known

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

    public void Observe(RateLimitSnapshot s) => Observe(s, 0);

    /// <summary>Keeps the rate-limit headers that came with the answer to the call <paramref name="answered"/>.</summary>
    public void Observe(RateLimitSnapshot s, long answered)
    {
        lock (_gate)
        {
            _seenAnswers++;
            _latestAnswered = answered;
            _latest = s is { RemainingMinute: <= 0, ResetMinute: null }
                ? s with { ResetMinute = time.GetUtcNow().AddMinutes(1) }
                : s;
        }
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
        KeyValuePair<(QuotaGovernor Origin, long Reservation), MinuteSlot>[] minuteSlots;
        lock (source._gate)
        {
            latest = source._latest;
            blockedUntil = source._blockedUntil;
            minuteSlots = source._minuteSlots.ToArray();
        }

        lock (_gate)
        {
            _latest = Stricter(_latest, latest, time.GetUtcNow());
            _latestAnswered = 0; // two accounts' counts in one: nothing on its way is known to be in it
            if (blockedUntil > _blockedUntil)
                _blockedUntil = blockedUntil;
            foreach (var (identity, slot) in minuteSlots)
                _minuteSlots.TryAdd(identity, slot);
        }
    }

    /// <summary>Return a confirmed free call's copied minute slot after its key moved to this group.</summary>
    public void ReturnImportedFreeCall(QuotaGovernor origin, long reservation)
    {
        lock (_gate)
            _minuteSlots.Remove((origin, reservation));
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

    /// <summary>
    /// Whether this caller still has requests today, so a call refused now can go out within about a minute. A longer Retry-After
    /// (the day's limit) counts as no.
    /// </summary>
    public bool HasRoomToday(CallPriority p, int interactiveDailyReserve)
    {
        var now = time.GetUtcNow();
        lock (_gate)
            return _blockedUntil <= now.AddMinutes(1) && HasDailyRoomLocked(p, interactiveDailyReserve, now);
    }

    /// <summary>
    /// Atomically reserves what a call costs in the local minute count, and a concurrent slot, while protecting the account’s daily
    /// reserve. A call the account has no room for is refused here: MightPulse would answer 429, which blocks every key of the account.
    /// </summary>
    public long? TryReserve(
        CallPriority priority,
        int maxConcurrent,
        int minuteSharePercent,
        int interactiveDailyReserve = 0,
        RequestCost? cost = null
    )
    {
        var now = time.GetUtcNow();
        var price = cost ?? RequestCost.One;
        var requests = Math.Max(1, price.Requests);
        lock (_gate)
        {
            if (!CanSpendLocked(priority, interactiveDailyReserve, now) || _inFlight.Count >= Math.Max(1, maxConcurrent))
                return null;
            if (_latest?.RemainingDailyAt(now) is { } remaining)
            {
                if (requests > remaining)
                    return null;
                if (priority == CallPriority.Background
                    && (long)remaining - _inFlight.Values.Sum(v => (long)v) - requests < interactiveDailyReserve)
                    return null;
            }
            foreach (var (id, slot) in _minuteSlots.ToArray())
                if (slot.Until <= now)
                    _minuteSlots.Remove(id);
            if (_minuteSlots.Values.Any(slot => slot.Cost.UsesUpMinute))
                return null; // nothing is left of this minute until that call has answered or the minute is over
            // The account's own count of what is left, less the running calls its last answer did not know about: those that began
            // after the one it answered (visitors are not held back by them). A call that uses up the minute takes the rest, however
            // little that is.
            var minuteReset = _latest?.ResetMinute is { } reset && reset > now ? reset : (DateTimeOffset?)null;
            var onTheirWay = priority == CallPriority.Background ? _inFlight.Where(c => c.Key > _latestAnswered).Sum(c => (long)c.Value) : 0;
            if (!price.UsesUpMinute && minuteReset is not null && requests + onTheirWay > _latest?.RemainingMinute)
                return null;
            var limit = _latest?.LimitMinute is > 0 ? _latest.LimitMinute.Value : 60;
            var share = priority == CallPriority.Background ? Math.Clamp(minuteSharePercent, 1, 100) : 100;
            // One call larger than the whole share still goes out when nothing else used the minute; it could never run otherwise.
            var used = _minuteSlots.Values.Sum(slot => (long)Math.Max(1, slot.Cost.Requests));
            if (used > 0 && used + requests > Math.Max(1, limit * share / 100))
                return null;
            var reservation = ++_nextReservation;
            var until = price.UsesUpMinute ? minuteReset ?? NextMinute(now) : now.AddMinutes(1);
            _minuteSlots[(this, reservation)] = new MinuteSlot(price, until, _seenAnswers);
            _inFlight[reservation] = requests;
            return reservation;
        }
    }

    /// <summary>
    /// Ends a call. A confirmed free response returns its minute slot. So does an answered call that was expected to use up the
    /// minute: its rate-limit headers now say what is really left.
    /// </summary>
    public void Complete(long reservation, bool freeCall = false)
    {
        if (reservation == 0)
            return;
        lock (_gate)
        {
            _inFlight.Remove(reservation);
            if (freeCall
                || (_minuteSlots.TryGetValue((this, reservation), out var slot) && slot.Cost.UsesUpMinute && _seenAnswers > slot.SeenAnswers))
                _minuteSlots.Remove((this, reservation));
        }
    }

    /// <summary>MightPulse counts by the clock minute.</summary>
    private static DateTimeOffset NextMinute(DateTimeOffset now) =>
        new DateTimeOffset(now.UtcTicks - now.UtcTicks % TimeSpan.TicksPerMinute, TimeSpan.Zero).AddMinutes(1);

    private bool CanSpendLocked(CallPriority p, int interactiveDailyReserve, DateTimeOffset now)
    {
        if (now < _blockedUntil)
            return false;
        var s = _latest;
        if (s is null)
            return true;
        return !(s.RemainingMinute is <= 0 && s.ResetMinute > now) && HasDailyRoomLocked(p, interactiveDailyReserve, now);
    }

    private bool HasDailyRoomLocked(CallPriority p, int interactiveDailyReserve, DateTimeOffset now)
    {
        var remainingDay = _latest?.RemainingDailyAt(now);
        if (remainingDay is <= 0)
            return false;
        return p != CallPriority.Background || remainingDay > interactiveDailyReserve || remainingDay is null;
    }
}

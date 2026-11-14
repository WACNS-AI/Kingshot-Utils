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
        {
            if (now < _blockedUntil)
                return false;
            var s = _latest;
            if (s is null)
                return true;
            if (s.RemainingMinute == 0 && s.ResetMinute is { } rm && now < rm)
                return false;
            if (s.RemainingDay == 0 && s.ResetDay is { } rd && now < rd)
                return false;
            if (p == CallPriority.Background && s.RemainingDay <= interactiveDailyReserve)
                return false;
            return true;
        }
    }
}

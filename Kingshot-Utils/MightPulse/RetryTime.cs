namespace Kingshot_Utils.MightPulse;

/// <summary>When a key can be used again, for the "Try again after" next step.</summary>
public static class RetryTime
{
    /// <summary>
    /// One key: the later of its active Retry-After block and its exhausted quota's reset (the day reset when the day is used up,
    /// else the minute reset), since every limit that applies must have passed. Null when nothing is holding the key back.
    /// </summary>
    public static DateTimeOffset? ForKey(DateTimeOffset? blockedUntil, RateLimitSnapshot? latest, DateTimeOffset now)
    {
        DateTimeOffset? quota = latest switch
        {
            { RemainingDay: <= 0 } d => d.ResetDay,
            { RemainingMinute: <= 0 } m => m.ResetMinute,
            _ => null,
        };
        var times = new[] { blockedUntil, quota }.Where(t => t is { } at && at > now).Select(t => t!.Value).ToArray();
        return times.Length == 0 ? null : times.Max();
    }

    /// <summary>The soonest a request can succeed across keys: the earliest of the per-key times.</summary>
    public static DateTimeOffset? Earliest(IEnumerable<DateTimeOffset?> perKey) => perKey.Where(t => t is not null).Min();
}

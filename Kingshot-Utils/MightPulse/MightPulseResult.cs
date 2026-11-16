namespace Kingshot_Utils.MightPulse;

public enum CallPriority
{
    Interactive,
    Background,
}

public enum MightPulseStatus
{
    Ok,
    Pending,
    NotFound,
    LookupFailed,
    Forbidden,
    Unauthorized,
    InvalidRequest,
    QuotaExhausted,
    Unavailable,
}

public sealed record MightPulseResult<T>(
    MightPulseStatus Status,
    T? Value = default,
    bool IsStale = false,
    int? AgeSeconds = null,
    TimeSpan? RetryAfter = null,
    string? ErrorCode = null,
    string? ResourceKey = null,
    DateTimeOffset? DataTime = null,
    bool UpdateQueued = false,
    bool FreeCall = false
)
{
    // UpdateQueued: MightPulse answered with an older copy ("fresh": false) and is updating it now; the next call for the
    // same player or alliance within 10 minutes returns the update and is free. FreeCall: this answer was that free
    // follow-up (X-Free-Followup: 1), so it did not count against the key's limits.

    public bool IsOk => Status == MightPulseStatus.Ok && Value is not null;
}

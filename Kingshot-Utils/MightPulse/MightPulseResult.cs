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
    DateTimeOffset? DataTime = null
)
{
    public bool IsOk => Status == MightPulseStatus.Ok && Value is not null;
}

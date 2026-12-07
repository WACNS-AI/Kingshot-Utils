using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Storage;

namespace Kingshot_Utils.Features;

/// <summary>
/// What a feature service hands its view: the outcome of the MightPulse call, the mapped view model (null when
/// there is nothing to show), and how old the data is. Every feature service returns this.
/// </summary>
public sealed record PageResult<T>(
    MightPulseStatus Status,
    T? Model,
    bool IsStale,
    int? AgeSeconds,
    TimeSpan? RetryAfter,
    string? ResourceKey = null,
    DateTimeOffset? DataTime = null,
    string? ErrorCode = null
)
{
    /// <summary>Reload delay used for Pending when the API gave no Retry-After.</summary>
    public const int DefaultRetrySeconds = 5;

    /// <summary>
    /// The resource key a visitor's page can poll <c>/refresh/status</c> for: set only while the fetch runs in the background
    /// (the <c>"fetching"</c> result of the visitor lane), not for any other Pending answer.
    /// </summary>
    public string? FetchingKey => Status == MightPulseStatus.Pending && ErrorCode == LaneOutcome.FetchingCode ? ResourceKey : null;

    /// <summary>Whole seconds for <c>&lt;meta name="retry-after"&gt;</c>: RetryAfter rounded up, clamped to 1–300, default 5.</summary>
    public int RetryAfterSeconds => PageResult.RetrySeconds(RetryAfter);

    /// <summary>What the <c>_DataStatus</c> partial takes: age, absolute data time and the resource it can refresh.</summary>
    public DataStatusVm DataStatus => new(IsStale, DataTime, ResourceKey, null, AgeSeconds, ErrorCode);
}

/// <summary>
/// A secondary resource of a page (the ranks behind a kingdom's concentration, a kingdom behind a KvK head-to-head) that the visitor
/// lane is still fetching while the page's main data is ready. The page renders what it has and shows the fetching notice for
/// <see cref="Key"/> where the missing section belongs; the same poller as for a page-level fetch swaps the page in when it is ready.
/// A secondary resource that failed for good is not this: its section is simply absent.
/// </summary>
public sealed record SecondaryFetching(string Key, int RetryAfterSeconds)
{
    /// <summary>Set only for the lane's <c>"fetching"</c> answer, never for any other Pending or failure.</summary>
    public static SecondaryFetching? From<T>(MightPulseResult<T> result) =>
        result.Status == MightPulseStatus.Pending && result.ErrorCode == LaneOutcome.FetchingCode && result.ResourceKey is { Length: > 0 } key
            ? new SecondaryFetching(key, PageResult.RetrySeconds(result.RetryAfter))
            : null;
}

public static class PageResult
{
    /// <summary>Whole seconds for a reload delay: <paramref name="retryAfter"/> rounded up, clamped to 1-300, <see cref="PageResult{T}.DefaultRetrySeconds"/> when none.</summary>
    public static int RetrySeconds(TimeSpan? retryAfter) =>
        retryAfter is { } r ? (int)Math.Clamp(Math.Ceiling(r.TotalSeconds), 1, 300) : PageResult<object>.DefaultRetrySeconds;

    /// <summary>
    /// Maps an API result. The model is built only from an Ok result with a value; when <paramref name="map"/>
    /// returns null (an Ok body without the entity) the status becomes NotFound.
    /// </summary>
    public static PageResult<T> From<TSource, T>(MightPulseResult<TSource> result, Func<TSource, T?> map)
        where T : class
    {
        if (result.Status != MightPulseStatus.Ok || result.Value is null)
        {
            var status = result.Status == MightPulseStatus.Ok ? MightPulseStatus.NotFound : result.Status;
            return new(status, null, result.IsStale, result.AgeSeconds, result.RetryAfter, result.ResourceKey, result.DataTime, result.ErrorCode);
        }

        var model = map(result.Value);
        return model is null
            ? new(
                MightPulseStatus.NotFound,
                null,
                result.IsStale,
                result.AgeSeconds,
                result.RetryAfter,
                result.ResourceKey,
                result.DataTime,
                result.ErrorCode
            )
            : new(MightPulseStatus.Ok, model, result.IsStale, result.AgeSeconds, result.RetryAfter, result.ResourceKey, result.DataTime, result.ErrorCode);
    }

    /// <summary>A result for input rejected before any API call.</summary>
    public static PageResult<T> Invalid<T>() => new(MightPulseStatus.InvalidRequest, default, false, null, null);
}

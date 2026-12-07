using Kingshot_Utils.Settings;

namespace Kingshot_Utils.MightPulse;

/// <summary>
/// One place that decides how a saved copy stands in for live data that cannot run (design critique plan, 2.8). Both paths use it:
/// a stored or memory copy served while the site is in fallback, and a failure answer for which a stored copy exists. The result
/// carries <c>ErrorCode = "saved:" + reason</c> (<see cref="Limit"/>, <see cref="Paused"/>, <see cref="Busy"/>, <see cref="Slow"/>),
/// or <c>saved:too-old</c> with no value when the copy is older than the owner's limit. It never makes a call.
/// </summary>
public static class SavedCopyPolicy
{
    public const string Prefix = "saved:";
    public const string Limit = "limit";
    public const string Paused = "paused";
    public const string Busy = "busy";
    public const string Slow = "slow";
    public const string TooOld = "too-old";

    /// <summary>The reason after "saved:" for a result code, or null when the code is not a saved-copy result.</summary>
    public static string? ReasonOf(string? errorCode) =>
        errorCode is { } c && c.StartsWith(Prefix, StringComparison.Ordinal) ? c[Prefix.Length..] : null;

    /// <summary>
    /// For a page built from several results: the saved-copy code of the oldest input that carries one (the oldest copy is the
    /// one the page is as stale as), or null when none is a saved copy.
    /// </summary>
    public static string? OldestCode(params (string? Code, int? AgeSeconds)[] inputs) =>
        inputs
            .Where(i => ReasonOf(i.Code) is { } r && r != TooOld)
            .OrderByDescending(i => i.AgeSeconds ?? 0)
            .Select(i => i.Code)
            .FirstOrDefault();

    /// <summary>
    /// The saved-copy reason for a failed live answer, or null when a saved copy must not stand in for it (found, not found, bad
    /// request, still fetching, a bot refused on purpose, a refused or unauthorized call, a stored-only page).
    /// </summary>
    public static string? ReasonFor(MightPulseStatus status, string? errorCode)
    {
        switch (status)
        {
            // A refusal (403, such as mighty_required, or a local refusal) or a rejected key is a real problem to show, not a busy server.
            case MightPulseStatus.Ok
            or MightPulseStatus.Pending
            or MightPulseStatus.NotFound
            or MightPulseStatus.InvalidRequest
            or MightPulseStatus.Forbidden
            or MightPulseStatus.Unauthorized:
                return null;
        }

        return errorCode switch
        {
            "bot" or StoredOnly.Code => null,
            { } c when c.StartsWith(Prefix, StringComparison.Ordinal) => null,
            "cached_only" or "api_off" => Paused,
            "no_key" => Limit,
            "timeout" => Slow,
            "circuit_open" or "busy" => Busy,
            _ => status == MightPulseStatus.QuotaExhausted ? Limit : Busy,
        };
    }

    /// <summary>
    /// Marks a copy as saved for <paramref name="reason"/>. Off in settings: the copy is returned as before (stale, no code). A copy
    /// older than the limit becomes Unavailable with <c>saved:too-old</c> so the page shows its next step instead of very old data.
    /// </summary>
    public static MightPulseResult<T> Apply<T>(MightPulseResult<T> copy, string reason, SiteSettings settings, DateTimeOffset now)
    {
        if (!settings.SavedCopyFallback)
            return copy with { IsStale = true };

        var age = copy.DataTime is { } at ? (int)Math.Clamp((now - at).TotalSeconds, 0, int.MaxValue) : copy.AgeSeconds ?? 0;
        if (age > settings.SavedCopyMaxAgeDays * 86400L)
            return new MightPulseResult<T>(MightPulseStatus.Unavailable, ErrorCode: Prefix + TooOld, ResourceKey: copy.ResourceKey);

        return copy with { IsStale = true, AgeSeconds = age, ErrorCode = Prefix + reason };
    }
}

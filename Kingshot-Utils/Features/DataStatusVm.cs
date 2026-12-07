using Kingshot_Utils.MightPulse.Storage;

namespace Kingshot_Utils.Features;

/// <summary>
/// What the <c>_DataStatus</c> partial shows for one data block: how old the data is (relative, from
/// <paramref name="AgeSeconds"/>, and absolute, from <paramref name="DataTime"/>), whether it is a stale fallback, and the
/// refresh control for <paramref name="ResourceKey"/>. <paramref name="Refresh"/> is normally left null: the partial then asks
/// <see cref="RefreshService"/> for the viewer's decision. No <paramref name="ResourceKey"/> means no refresh control.
/// <see cref="ErrorCode"/> carries <c>saved:*</c> when a saved copy stands in for live data (the partial then shows the saved line).
/// </summary>
public sealed record DataStatusVm(
    bool IsStale,
    DateTimeOffset? DataTime,
    string? ResourceKey,
    RefreshDecision? Refresh,
    int? AgeSeconds = null,
    string? ErrorCode = null
);

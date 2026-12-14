using Kingshot_Utils.MightPulse.Keys;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.MightPulse;

/// <summary>
/// The one place that says whether live data can run and, when it cannot, why. The saved-copy lines on data blocks and the
/// site-wide status line both ask it, so they can never disagree.
/// </summary>
public static class SourceHealth
{
    /// <summary>True when there is at least one key and every key's breaker is open.</summary>
    public static bool AllBreakersOpen(IReadOnlyList<ApiKeyHealth> keys) => keys.Count > 0 && keys.All(h => h.BreakerOpen);

    /// <summary>
    /// Null when live data can run; otherwise the saved-copy reason: <see cref="SavedCopyPolicy.Paused"/> (cached-only mode or the API
    /// switched off), <see cref="SavedCopyPolicy.Busy"/> (every breaker open) or <see cref="SavedCopyPolicy.Limit"/> (no key has room).
    /// </summary>
    public static string? FallbackReason(SiteSettings s, IReadOnlyList<ApiKeyHealth> keys, bool anyKeyAvailable)
    {
        if (s.CachedOnlyMode || !s.MightPulseApiEnabled)
            return SavedCopyPolicy.Paused;
        if (anyKeyAvailable)
            return null;
        return AllBreakersOpen(keys) ? SavedCopyPolicy.Busy : SavedCopyPolicy.Limit;
    }
}

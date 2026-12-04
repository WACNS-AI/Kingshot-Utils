using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.GiftCodes.Redeem;

/// <summary>The bounds of the auto-redeem concurrency settings. Stored values are clamped to these when used.</summary>
public static class RedeemLimits
{
    public const int ParallelMin = 1;
    public const int ParallelMax = 64;
    public const int MaxRestMin = 1;
    public const int MaxRestMax = 1440;

    /// <summary>Redemption calls allowed in flight at once.</summary>
    public static int Parallel(SiteSettings s) => Math.Clamp(s.GiftRedeemParallelCalls, ParallelMin, ParallelMax);

    /// <summary>The longest rest for a failing connection.</summary>
    public static TimeSpan MaxRest(SiteSettings s) =>
        TimeSpan.FromMinutes(Math.Clamp(s.GiftRedeemProxyMaxRestMinutes, MaxRestMin, MaxRestMax));
}

using Kingshot_Utils.MightPulse.Keys;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Crawler;

/// <summary>
/// What the crawler may spend when it scales with the key pool (<see cref="SiteSettings.CrawlerAutoScale"/>): every
/// usable key adds its per-minute limit (times <see cref="SiteSettings.CrawlerKeySharePercent"/>, leaving the rest for
/// visitors) and what it has left today above the visitors' reserve. Adding a key in Admin → Keys speeds the crawler up
/// at once; a key that is blocked, tripped or out for the day adds nothing.
/// </summary>
public sealed record CrawlerCapacity(int Keys, int PerMinute, int LeftToday, int Parallelism)
{
    /// <summary>Assumed for a key that has not answered yet (MightPulse's free plan: 60 a minute, 5,000 a day).</summary>
    public const int DefaultPerMinute = 60;

    public const int DefaultPerDay = 5000;

    public static CrawlerCapacity From(IReadOnlyList<ApiKeyHealth> keys, SiteSettings s, DateTimeOffset now)
    {
        var share = Math.Clamp(s.CrawlerKeySharePercent, 1, 100) / 100.0;
        var reserve = Math.Max(0, s.InteractiveDailyReserve);
        int count = 0,
            perMinute = 0;
        long leftToday = 0;
        foreach (var k in keys)
        {
            if (!k.Enabled || k.Invalid || k.BreakerOpen || k.BlockedUntil is { } until && until > now)
                continue;
            var latest = k.Latest;
            var dayReset = latest?.ResetDay is { } rd && rd <= now; // a new UTC day: the key is full again
            var left = dayReset ? latest?.LimitDay ?? DefaultPerDay : latest?.RemainingDay ?? latest?.LimitDay ?? DefaultPerDay;
            if (left <= 0)
                continue;
            count++;
            leftToday += left;
            perMinute += Math.Max(1, (int)Math.Floor((latest?.LimitMinute ?? DefaultPerMinute) * share));
        }

        if (leftToday <= reserve)
            return new CrawlerCapacity(0, 0, 0, 1);
        var parallel = Math.Clamp(count * Math.Clamp(s.CrawlerParallelPerKey, 1, CrawlerJob.MaxParallelism), 1, CrawlerJob.MaxAutoParallelism);
        return new CrawlerCapacity(count, perMinute, (int)Math.Min(int.MaxValue, Math.Max(0, leftToday - reserve)), parallel);
    }
}

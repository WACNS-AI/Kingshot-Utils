using Kingshot_Utils.MightPulse.Keys;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Crawler;

/// <summary>
/// What the crawler may spend when it scales with the key pool (<see cref="SiteSettings.CrawlerAutoScale"/>): every
/// usable key can serve calls. Keys in the same configured account group share a quota; separate groups add capacity.
/// The crawler uses a fraction of each group's minute allowance and leaves the daily reserve for visitors.
/// </summary>
/// <param name="PerMinute">Requests a minute, as MightPulse counts them (a list of players is one per ID).</param>
/// <param name="LeftToday">Requests left today above the visitors' reserve.</param>
/// <param name="PlayersPerCall">The longest list of players worth sending in one call, see <see cref="BatchSize"/>.</param>
public sealed record CrawlerCapacity(int Keys, int PerMinute, int LeftToday, int Parallelism, int PlayersPerCall = CrawlerJob.PlayerBatchSize)
{
    /// <summary>Assumed before the account has answered (MightPulse's free plan).</summary>
    public const int DefaultPerMinute = 60;

    public const int DefaultPerDay = 5000;

    public static CrawlerCapacity From(IReadOnlyList<ApiKeyHealth> keys, SiteSettings s, DateTimeOffset now)
    {
        var share = Math.Clamp(s.CrawlerKeySharePercent, 1, 100) / 100.0;
        var reserve = Math.Max(0, s.InteractiveDailyReserve);
        var usable = keys.Where(k => k.Enabled && !k.Invalid && !k.BreakerOpen && !(k.BlockedUntil is { } until && until > now)).ToArray();
        if (usable.Length == 0)
            return new CrawlerCapacity(0, 0, 0, 1);
        long leftToday = 0;
        int perMinute = 0;
        var smallest = int.MaxValue;
        foreach (var group in usable.GroupBy(k => k.AccountGroup, StringComparer.OrdinalIgnoreCase))
        {
            var latest = group.Select(k => k.Latest).FirstOrDefault(snapshot => snapshot is not null);
            var dayReset = latest?.ResetDay is { } rd && rd <= now;
            var left = dayReset ? latest?.LimitDay ?? DefaultPerDay : latest?.RemainingDay ?? latest?.LimitDay ?? DefaultPerDay;
            if (left <= reserve)
                continue;
            leftToday += left - reserve;
            var groupMinute = Math.Max(1, (int)Math.Floor((latest?.LimitMinute ?? DefaultPerMinute) * share));
            perMinute += groupMinute;
            smallest = Math.Min(smallest, groupMinute);
        }
        if (leftToday == 0)
            return new CrawlerCapacity(0, 0, 0, 1);
        var parallel = Math.Clamp(usable.Length * Math.Clamp(s.CrawlerParallelPerKey, 1, CrawlerJob.MaxParallelism), 1, CrawlerJob.MaxAutoParallelism);
        return new CrawlerCapacity(usable.Length, perMinute, (int)Math.Min(int.MaxValue, leftToday), parallel, BatchSize(smallest));
    }

    /// <summary>
    /// A quarter of the smallest account's minute, at most 50. A list costs the same whole or in parts, and a list longer than what
    /// one account has left this minute cannot be sent at all, so short lists use a small allowance up better.
    /// </summary>
    private static int BatchSize(int perMinute) => Math.Clamp(perMinute / 4, 1, CrawlerJob.PlayerBatchSize);
}

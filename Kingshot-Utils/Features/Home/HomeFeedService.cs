using System.Globalization;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.History;
using Kingshot_Utils.Settings;
using Microsoft.Extensions.Caching.Memory;

namespace Kingshot_Utils.Features.Home;

/// <summary>
/// Home's Kingdom watch (S9 section 4.5): the owner's Featured players and alliances whose 7-day power moved. A signed-in member's movers are their
/// Alerts from my targets, and gift codes live on the gift card, so this carries nothing else. Cached for <see cref="SiteSettings.HomeFeedCacheMinutes"/>;
/// a failing source contributes nothing and is logged, and the feed never throws into the page.
/// </summary>
public sealed class HomeFeedService(
    WatchlistStore watchlist,
    HistoryService history,
    IAccessService access,
    ISiteSettingsService settings,
    IMemoryCache cache,
    TimeProvider time,
    ILogger<HomeFeedService> logger
)
{
    private const string WatchSource = "HomeKc.Feed.Source.Watchlist";

    private sealed record CachedRows(DateTimeOffset At, IReadOnlyList<FeedItemVm> Rows);

    public async Task<IReadOnlyList<FeedItemVm>> GetAsync(HomeChoice home, CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);

        if (!await AllowedAsync(HistoryFeatures.Watchlist, ct))
            return [];

        var rows = await WatchRowsCachedAsync(home, s, ct);
        return rows.OrderBy(r => r.WhenUtc is null)
            .ThenByDescending(r => r.WhenUtc)
            .ThenBy(r => (int)r.Kind)
            .Take(s.HomeFeedItems)
            .ToList();
    }

    /// <summary>
    /// Whether this visitor may see the source right now. Only an allowed gate counts: a visitor who would be asked to sign
    /// in or to hold a plan gets no rows from it, the same as a hidden feature.
    /// </summary>
    private async Task<bool> AllowedAsync(string feature, CancellationToken ct)
    {
        try
        {
            return await access.CanAsync(feature, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Home feed: reading the access setting for {Feature} failed", feature);
            return false;
        }
    }

    /// <summary>The watch rows, from the cache when it is fresh. Only a complete read is cached.</summary>
    private async Task<IReadOnlyList<FeedItemVm>> WatchRowsCachedAsync(HomeChoice home, SiteSettings s, CancellationToken ct)
    {
        var minutes = s.HomeFeedCacheMinutes;
        var key = $"home-feed:{home.Kid}:{home.Tag}:w";
        var now = time.GetUtcNow();
        if (minutes > 0 && cache.TryGetValue(key, out CachedRows? hit) && hit is not null && now - hit.At < TimeSpan.FromMinutes(minutes))
            return hit.Rows;

        if (await SourceAsync("watchlist", () => WatchRowsAsync(s, ct)) is not { } rows)
            return [];
        if (minutes > 0)
            cache.Set(key, new CachedRows(now, rows), TimeSpan.FromMinutes(minutes));
        return rows;
    }

    private async Task<IReadOnlyList<FeedItemVm>> WatchRowsAsync(SiteSettings s, CancellationToken ct)
    {
        var rows = new List<FeedItemVm>();
        var entries = await watchlist.RecentAsync(s.HomeFeedWatchScan, ct);
        // Read all the history at once so the cost does not grow with the number of watched entries.
        var players = entries.Where(e => e.Kind == WatchKind.Player && e.GovernorId is not null).Select(e => (e.GovernorId!.Value, e.Uid)).ToList();
        var alliances = entries
            .Where(e => e.Kind == WatchKind.Alliance && e.Kid is not null && e.Tag is not null)
            .Select(e => (e.Kid!.Value, e.Tag!, e.Aid))
            .ToList();
        var playerChanges = await history.WatchedPlayerChangesAsync(players, ct);
        var allianceChanges = await history.WatchedAllianceChangesAsync(alliances, ct);
        foreach (var e in entries)
        {
            FeedItemVm? row = null;
            if (e.Kind == WatchKind.Player && e.GovernorId is { } gid)
            {
                var change = playerChanges[gid];
                var label = string.IsNullOrWhiteSpace(change.Name) ? gid.ToString(CultureInfo.InvariantCulture) : change.Name;
                row = ChangeRow(s, change, label, $"/players/{gid}");
            }
            else if (e.Kind == WatchKind.Alliance && e.Kid is { } kid && e.Tag is { } tag)
            {
                var change = allianceChanges[(kid, tag)];
                var label = string.IsNullOrWhiteSpace(change.Name) ? $"[{tag}]" : $"[{tag}] {change.Name}";
                row = ChangeRow(s, change, label, $"/alliances/{kid}/{Uri.EscapeDataString(tag)}");
            }

            if (row is not null)
                rows.Add(row);
        }

        return rows;
    }

    /// <summary>A watched change as a row, or null when it has no baseline or moved less than the owner's threshold.</summary>
    private static FeedItemVm? ChangeRow(SiteSettings s, WatchedChange c, string label, string href)
    {
        if (c.Power is not { } power || c.Change7d is not { } change || c.LatestDay is not { } day)
            return null;
        var before = power - change;
        if (before <= 0)
            return null;
        var pct = (double)change / before * 100;
        if (Math.Abs(pct) < s.HomeFeedMinChangePercent)
            return null;
        var signed = pct.ToString("+0.#;-0.#;0", CultureInfo.InvariantCulture) + "%";
        return new FeedItemVm(FeedKind.Watch, FeedTone.Ember, "HomeKc.Feed.Watch", [label, signed], href, Midnight(day), WatchSource);
    }

    /// <summary>A source's rows, or null when it failed (logged). Cancellation still propagates.</summary>
    private async Task<IReadOnlyList<FeedItemVm>?> SourceAsync(string name, Func<Task<IReadOnlyList<FeedItemVm>>> load)
    {
        try
        {
            return await load();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Home feed: the {Source} source failed", name);
            return null;
        }
    }

    private static DateTime Midnight(DateOnly day) => day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
}

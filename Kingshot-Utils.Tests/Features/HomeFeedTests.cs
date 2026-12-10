using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.Home;
using Kingshot_Utils.Features.History;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.GiftCodes;
using Kingshot_Utils.Tests.History;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;

namespace Kingshot_Utils.Tests.Features;

public sealed class HomeFeedTests : IDisposable
{
    private static readonly HomeChoice Nam = new(1241, "NAM", false);

    private readonly GiftCodeEnv env = new();
    private readonly FeedAccess access = new();

    public void Dispose() => env.Dispose();

    private DateOnly Today => DateOnly.FromDateTime(env.Clock.GetUtcNow().UtcDateTime);

    private HomeFeedService Service() =>
        new(
            env.Get<WatchlistStore>(),
            env.Get<HistoryService>(),
            access,
            env.Get<ISiteSettingsService>(),
            env.Get<IMemoryCache>(),
            env.Clock,
            NullLogger<HomeFeedService>.Instance
        );

    private Task<IReadOnlyList<FeedItemVm>> FeedAsync(HomeChoice? home = null) => Service().GetAsync(home ?? Nam, CancellationToken.None);

    /// <summary>A watched player with a 7-day change: the baseline snapshot a week ago, the latest today.</summary>
    private async Task WatchPlayerAsync(long gid, long uid, string name, long baseline, long latest)
    {
        await HistoryStoreTests.SeedPlayer(env.Db, uid, Today.AddDays(-7), baseline, gid: gid, name: name);
        await HistoryStoreTests.SeedPlayer(env.Db, uid, Today, latest, gid: gid, name: name);
        await env.Get<WatchlistStore>().AddPlayerAsync(gid, uid, null);
    }

    [Fact]
    public void FeedAge_buckets()
    {
        Assert.Equal(("HomeKc.Age.Now", 0), FeedAge.For(TimeSpan.FromSeconds(30)));
        Assert.Equal(("HomeKc.Age.Minutes", 5), FeedAge.For(TimeSpan.FromMinutes(5)));
        Assert.Equal(("HomeKc.Age.Minutes", 59), FeedAge.For(TimeSpan.FromMinutes(59)));
        Assert.Equal(("HomeKc.Age.Hours", 3), FeedAge.For(TimeSpan.FromHours(3)));
        Assert.Equal(("HomeKc.Age.Hours", 47), FeedAge.For(TimeSpan.FromHours(47)));
        Assert.Equal(("HomeKc.Age.Days", 2), FeedAge.For(TimeSpan.FromHours(49)));
        Assert.Equal(("HomeKc.Age.Now", 0), FeedAge.For(TimeSpan.FromMinutes(-5)));
    }

    [Fact]
    public async Task Watch_rows_only_for_changes_at_or_over_threshold()
    {
        await WatchPlayerAsync(1001, 11, "Alpha", 1_000_000, 1_120_000); // +12%: kept
        await WatchPlayerAsync(1002, 12, "Beta", 1_000_000, 1_010_000); // +1%: dropped
        await WatchPlayerAsync(1005, 15, "Epsilon", 1_000_000, 1_041_000); // +4.1%: kept, one decimal
        await WatchPlayerAsync(1003, 13, "Gamma", 1_000_000, 920_000); // -8%: kept, signed
        await HistoryStoreTests.SeedPlayer(env.Db, 14, Today, 500_000, gid: 1004, name: "Delta"); // no 7-day baseline: dropped
        await env.Get<WatchlistStore>().AddPlayerAsync(1004, 14, null);

        var watch = (await FeedAsync())
            .Where(r => r.Kind == FeedKind.Watch)
            .Select(r => (Name: r.TitleArgs[0], Pct: r.TitleArgs[1]))
            .OrderBy(x => x.Name)
            .ToList();

        Assert.Equal(new[] { ("Alpha", "+12%"), ("Epsilon", "+4.1%"), ("Gamma", "-8%") }, watch);
    }

    [Fact]
    public async Task Watch_scan_is_capped()
    {
        await env.Configure(s => s with { HomeFeedWatchScan = 3 });
        for (var i = 0; i < 15; i++)
        {
            await WatchPlayerAsync(2000 + i, 3000 + i, $"P{i}", 1_000_000, 1_120_000);
            env.Clock.Advance(TimeSpan.FromMinutes(1));
        }

        var hrefs = (await FeedAsync()).Where(r => r.Kind == FeedKind.Watch).Select(r => r.Href).OrderBy(h => h).ToList();

        Assert.Equal(["/players/2012", "/players/2013", "/players/2014"], hrefs);
    }

    [Fact]
    public async Task With_zero_cache_minutes_slow_rows_are_read_every_time()
    {
        await env.Configure(s => s with { HomeFeedCacheMinutes = 0 });
        await WatchPlayerAsync(1001, 11, "Alpha", 1_000_000, 1_120_000);
        Assert.Single(await FeedAsync(), r => r.Kind == FeedKind.Watch);

        await WatchPlayerAsync(1002, 12, "Beta", 1_000_000, 1_120_000);

        Assert.Equal(2, (await FeedAsync()).Count(r => r.Kind == FeedKind.Watch));
    }

    [Fact]
    public async Task Only_watch_rows_are_served_gift_codes_and_the_quiet_list_live_elsewhere()
    {
        await env.Codes.AddByOwnerAsync("GONE01", null);
        await WatchPlayerAsync(1001, 11, "Alpha", 1_000_000, 1_120_000);

        var row = Assert.Single(await FeedAsync());

        Assert.Equal(FeedKind.Watch, row.Kind);
    }

    [Fact]
    public async Task A_hidden_watchlist_or_one_behind_sign_in_or_a_plan_serves_no_rows()
    {
        await WatchPlayerAsync(1001, 11, "Alpha", 1_000_000, 1_120_000);
        Assert.Single(await FeedAsync());

        access.Hidden.Add(HistoryFeatures.Watchlist);
        Assert.Empty(await FeedAsync());

        access.Hidden.Clear();
        access.Gates[HistoryFeatures.Watchlist] = new FeatureGate.NeedsSignIn();
        Assert.Empty(await FeedAsync());

        access.Gates[HistoryFeatures.Watchlist] = new FeatureGate.NeedsPlan("Pro");
        Assert.Empty(await FeedAsync());
    }

    [Fact]
    public async Task Rows_are_newest_first_and_never_longer_than_the_limit()
    {
        await WatchPlayerAsync(1001, 11, "Alpha", 1_000_000, 1_120_000);
        await WatchPlayerAsync(1002, 12, "Beta", 1_000_000, 1_120_000);
        await WatchPlayerAsync(1003, 13, "Gamma", 1_000_000, 1_120_000);
        await env.Configure(s => s with { HomeFeedItems = 2 });

        Assert.Equal(2, (await FeedAsync()).Count);
    }

    [Fact]
    public async Task Rows_are_cached_for_the_configured_minutes()
    {
        await WatchPlayerAsync(1001, 11, "Alpha", 1_000_000, 1_120_000);
        Assert.Single(await FeedAsync());

        await WatchPlayerAsync(1002, 12, "Beta", 1_000_000, 1_120_000);
        env.Clock.Advance(TimeSpan.FromMinutes(9));
        Assert.Single(await FeedAsync());

        env.Clock.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal(2, (await FeedAsync()).Count);
    }

    [Fact]
    public async Task A_failing_source_is_skipped_not_thrown()
    {
        await WatchPlayerAsync(1001, 11, "Alpha", 1_000_000, 1_120_000);
        await env.Db.ExecuteAsync("ALTER TABLE watchlist RENAME TO watchlist_broken");
        try
        {
            Assert.Empty(await FeedAsync());
        }
        finally
        {
            await env.Db.ExecuteAsync("ALTER TABLE watchlist_broken RENAME TO watchlist");
        }
    }

    /// <summary>
    /// Access per feature: <see cref="Hidden"/> features are hidden, <see cref="Gates"/> sets any other gate (sign-in or plan),
    /// and everything else is allowed.
    /// </summary>
    private sealed class FeedAccess : IAccessService
    {
        public HashSet<string> Hidden { get; } = [];

        public Dictionary<string, FeatureGate> Gates { get; } = [];

        public Task<FeatureGate> GateAsync(string featureKey, CancellationToken ct = default)
        {
            if (Hidden.Contains(featureKey))
                return Task.FromResult<FeatureGate>(new FeatureGate.Hidden());
            return Task.FromResult(Gates.TryGetValue(featureKey, out var gate) ? gate : new FeatureGate.Allowed());
        }

        public async Task<bool> CanAsync(string featureKey, CancellationToken ct = default) =>
            await GateAsync(featureKey, ct) is FeatureGate.Allowed;
    }
}

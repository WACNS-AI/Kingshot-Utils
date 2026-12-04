using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.Home;
using Kingshot_Utils.Features.GiftCodes;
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
    private const long Aid = 125000066;

    private readonly GiftCodeEnv env = new();
    private readonly FeedAccess access = new();

    public void Dispose() => env.Dispose();

    private DateOnly Today => DateOnly.FromDateTime(env.Clock.GetUtcNow().UtcDateTime);

    private static DateTime Midnight(DateOnly day) => day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);

    private HomeFeedService Service() =>
        new(
            env.Get<GiftCodeStore>(),
            env.Get<WatchlistStore>(),
            env.Get<HistoryService>(),
            access,
            env.Get<ISiteSettingsService>(),
            env.Get<IMemoryCache>(),
            env.Clock,
            NullLogger<HomeFeedService>.Instance
        );

    private Task<IReadOnlyList<FeedItemVm>> FeedAsync(HomeChoice? home = null) => Service().GetAsync(home ?? Nam, CancellationToken.None);

    private Task ConfigureHomeAsync(bool anyAlliance = true) =>
        env.Configure(s => s with { HomeKingdomId = 1241, HomeAllianceTag = "NAM", QuietMembersAnyAlliance = anyAlliance });

    /// <summary>A watched player with a 7-day change: the baseline snapshot a week ago, the latest today.</summary>
    private async Task WatchPlayerAsync(long gid, long uid, string name, long baseline, long latest)
    {
        await HistoryStoreTests.SeedPlayer(env.Db, uid, Today.AddDays(-7), baseline, gid: gid, name: name);
        await HistoryStoreTests.SeedPlayer(env.Db, uid, Today, latest, gid: gid, name: name);
        await env.Get<WatchlistStore>().AddPlayerAsync(gid, uid, null);
    }

    /// <summary>NAM with one member gone quiet (uid 2), one busy (uid 1) and one with too little history (uid 3).</summary>
    private async Task SeedQuietAllianceAsync()
    {
        await HistoryStoreTests.SeedAlliance(env.Db, Aid, Today, "NAM", 1);
        await HistoryStoreTests.SeedRoster(env.Db, Aid, Today, true, 1, 2, 3);
        for (var i = 8; i >= 0; i--)
        {
            var day = Today.AddDays(-i);
            await HistoryStoreTests.SeedPlayer(env.Db, 1, day, 1000 + (i == 0 ? 5 : 0), aid: Aid, tag: "NAM", gid: 101, name: "Busy");
            await HistoryStoreTests.SeedPlayer(env.Db, 2, day, 2000, aid: Aid, tag: "NAM", gid: 102, name: "Still");
        }

        await HistoryStoreTests.SeedPlayer(env.Db, 3, Today, 3000, aid: Aid, tag: "NAM", gid: 103, name: "Fresh");
    }

    private async Task AddCodeAsync(string code)
    {
        await env.Codes.AddByOwnerAsync(code, null);
        env.Clock.Advance(TimeSpan.FromMinutes(1));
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
    public async Task Gift_rows_are_capped_at_HomeFeedItems_even_with_more_codes()
    {
        await env.Configure(s => s with { HomeFeedItems = 4 });
        for (var i = 1; i <= 12; i++)
            await AddCodeAsync($"CAP{i:D2}");

        var rows = await FeedAsync();

        Assert.Equal(4, rows.Count);
        Assert.All(rows, r => Assert.Equal(FeedKind.GiftCode, r.Kind));
        Assert.Equal(["CAP12", "CAP11", "CAP10", "CAP09"], rows.Select(r => r.TitleArgs[0]));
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
    public async Task Quiet_row_appears_for_home_alliance_with_count_and_snapshot_date()
    {
        await ConfigureHomeAsync();
        await SeedQuietAllianceAsync();

        var row = Assert.Single(await FeedAsync());

        Assert.Equal(FeedKind.Quiet, row.Kind);
        Assert.Equal(FeedTone.Info, row.Tone);
        Assert.Equal("HomeKc.Feed.Quiet", row.TitleKey);
        Assert.Equal(["1", new SiteSettings().QuietMembersDays.ToString(System.Globalization.CultureInfo.InvariantCulture)], row.TitleArgs);
        Assert.Equal("/history/quiet?a=1241%2FNAM", row.Href);
        Assert.Equal(Midnight(Today), row.WhenUtc);
    }

    [Fact]
    public async Task Quiet_row_is_absent_for_a_personal_home_the_quiet_list_does_not_serve()
    {
        await ConfigureHomeAsync(anyAlliance: false);
        await SeedQuietAllianceAsync();

        var personal = await FeedAsync(new HomeChoice(1241, "OTHER", Personal: true));
        var site = await FeedAsync(Nam);

        Assert.DoesNotContain(personal, r => r.Kind == FeedKind.Quiet);
        Assert.Single(site, r => r.Kind == FeedKind.Quiet);
    }

    [Fact]
    public async Task Hidden_features_remove_their_rows()
    {
        await ConfigureHomeAsync();
        await SeedQuietAllianceAsync();
        await AddCodeAsync("HID001");
        await WatchPlayerAsync(1001, 11, "Alpha", 1_000_000, 1_120_000);
        Assert.Equal(new[] { FeedKind.GiftCode, FeedKind.Watch, FeedKind.Quiet }, (await FeedAsync()).Select(r => r.Kind));

        access.Hidden.Add(GiftCodeFeatures.List);
        Assert.Equal(new[] { FeedKind.Watch, FeedKind.Quiet }, (await FeedAsync()).Select(r => r.Kind));

        access.Hidden.Add(HistoryFeatures.Watchlist);
        Assert.Equal(new[] { FeedKind.Quiet }, (await FeedAsync()).Select(r => r.Kind));

        access.Hidden.Add(HistoryFeatures.Quiet);
        Assert.Empty(await FeedAsync());
    }

    [Fact]
    public async Task Anonymous_visitor_gets_no_rows_from_sign_in_only_sources()
    {
        await ConfigureHomeAsync();
        await SeedQuietAllianceAsync();
        await AddCodeAsync("ANON01");
        await WatchPlayerAsync(1001, 11, "Alpha", 1_000_000, 1_120_000);
        access.Gates[GiftCodeFeatures.List] = new FeatureGate.NeedsSignIn();
        access.Gates[HistoryFeatures.Watchlist] = new FeatureGate.NeedsSignIn();
        access.Gates[HistoryFeatures.Quiet] = new FeatureGate.NeedsSignIn();

        Assert.Empty(await FeedAsync());
    }

    [Fact]
    public async Task Visitor_lacking_the_required_plan_gets_no_rows_from_plan_sources()
    {
        await ConfigureHomeAsync();
        await SeedQuietAllianceAsync();
        await AddCodeAsync("PLAN01");
        await WatchPlayerAsync(1001, 11, "Alpha", 1_000_000, 1_120_000);
        access.Gates[GiftCodeFeatures.List] = new FeatureGate.NeedsPlan("Pro");
        access.Gates[HistoryFeatures.Watchlist] = new FeatureGate.NeedsPlan("Pro");
        access.Gates[HistoryFeatures.Quiet] = new FeatureGate.NeedsPlan("Pro");

        Assert.Empty(await FeedAsync());
    }

    [Fact]
    public async Task Allowed_visitor_sees_rows_from_every_source()
    {
        await ConfigureHomeAsync();
        await SeedQuietAllianceAsync();
        await AddCodeAsync("ALLOW1");
        await WatchPlayerAsync(1001, 11, "Alpha", 1_000_000, 1_120_000);
        access.Gates[GiftCodeFeatures.List] = new FeatureGate.Allowed();
        access.Gates[HistoryFeatures.Watchlist] = new FeatureGate.Allowed();
        access.Gates[HistoryFeatures.Quiet] = new FeatureGate.Allowed();

        Assert.Equal(new[] { FeedKind.GiftCode, FeedKind.Watch, FeedKind.Quiet }, (await FeedAsync()).Select(r => r.Kind));
    }

    [Fact]
    public async Task Anonymous_visitor_is_not_served_rows_cached_for_an_allowed_visitor()
    {
        await ConfigureHomeAsync();
        await SeedQuietAllianceAsync();
        await WatchPlayerAsync(1001, 11, "Alpha", 1_000_000, 1_120_000);
        Assert.Equal(new[] { FeedKind.Watch, FeedKind.Quiet }, (await FeedAsync()).Select(r => r.Kind));

        access.Gates[HistoryFeatures.Watchlist] = new FeatureGate.NeedsSignIn();
        access.Gates[HistoryFeatures.Quiet] = new FeatureGate.NeedsSignIn();

        Assert.Empty(await FeedAsync());
    }

    [Fact]
    public async Task Order_is_newest_first_and_never_longer_than_the_limit()
    {
        await ConfigureHomeAsync();
        await SeedQuietAllianceAsync();
        await AddCodeAsync("ORD001"); // first seen at 10:00 today; the quiet and watch rows are dated at midnight today
        await WatchPlayerAsync(1001, 11, "Alpha", 1_000_000, 1_120_000);

        Assert.Equal(new[] { FeedKind.GiftCode, FeedKind.Watch, FeedKind.Quiet }, (await FeedAsync()).Select(r => r.Kind));

        await env.Configure(s => s with { HomeFeedItems = 2 });
        Assert.Equal(new[] { FeedKind.GiftCode, FeedKind.Watch }, (await FeedAsync()).Select(r => r.Kind));
    }

    [Fact]
    public async Task Slow_rows_are_cached_for_the_configured_minutes_and_gift_rows_are_not()
    {
        await WatchPlayerAsync(1001, 11, "Alpha", 1_000_000, 1_120_000);
        Assert.Single(await FeedAsync(), r => r.Kind == FeedKind.Watch);

        await AddCodeAsync("NEW001");
        var afterCode = await FeedAsync();
        Assert.Single(afterCode, r => r.Kind == FeedKind.GiftCode);
        Assert.Single(afterCode, r => r.Kind == FeedKind.Watch);

        // The slow rows were read at T0 and the code add moved the clock on one minute: 8 more is T0+9, still inside 10.
        await WatchPlayerAsync(1002, 12, "Beta", 1_000_000, 1_120_000);
        env.Clock.Advance(TimeSpan.FromMinutes(8));
        Assert.Single(await FeedAsync(), r => r.Kind == FeedKind.Watch);

        env.Clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(2, (await FeedAsync()).Count(r => r.Kind == FeedKind.Watch));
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
    public async Task A_failing_source_is_skipped_not_thrown()
    {
        await AddCodeAsync("SAFE01");
        await WatchPlayerAsync(1001, 11, "Alpha", 1_000_000, 1_120_000);
        await env.Db.ExecuteAsync("ALTER TABLE watchlist RENAME TO watchlist_broken");
        try
        {
            var rows = await FeedAsync();

            var code = Assert.Single(rows);
            Assert.Equal(FeedKind.GiftCode, code.Kind);
            Assert.Equal("SAFE01", code.TitleArgs[0]);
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

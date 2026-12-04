using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.Home;
using Kingshot_Utils.Features.History;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Kingshot_Utils.Tests.Speed;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using MySqlConnector;

namespace Kingshot_Utils.Tests.History;

/// <summary>
/// The Home feed reads the watched players' and alliances' changes in a fixed number of SQL commands, however many are
/// watched, and builds the same rows in the same order as when each entry had its own lookups.
/// </summary>
public sealed class HomeFeedQueryCountTests : IDisposable
{
    private static DateOnly T => HistorySite.Today;

    private readonly SiteFactory _site = new();

    public void Dispose() => _site.Dispose();

    private T Get<T>()
        where T : notnull => _site.Services.GetRequiredService<T>();

    private sealed class AllowAll : IAccessService
    {
        public Task<FeatureGate> GateAsync(string featureKey, CancellationToken ct = default) => Task.FromResult<FeatureGate>(new FeatureGate.Allowed());

        public Task<bool> CanAsync(string featureKey, CancellationToken ct = default) => Task.FromResult(true);
    }

    // Row 0 is watched but has no history; even rows carry their uid / aid, odd rows do not (the feed must look those up).
    private async Task WatchAsync(int from, int to)
    {
        var db = Get<Kingshot_Utils.Data.IMySqlDb>();
        var store = Get<WatchlistStore>();
        for (var i = from; i < to; i++)
        {
            if (i == 0)
            {
                await store.AddPlayerAsync(9000, null, null);
                await store.AddAllianceAsync(1241, "NONE", null, null);
                continue;
            }

            await HistoryStoreTests.SeedPlayer(db, 500 + i, T.AddDays(-7), 1_000_000, gid: 100 + i, name: $"Player{i}");
            await HistoryStoreTests.SeedPlayer(db, 500 + i, T, 1_000_000 + i * 10_000, gid: 100 + i, name: $"Player{i}");
            await HistoryStoreTests.SeedAlliance(db, 700 + i, T.AddDays(-7), $"AL{i}", 100_000, name: $"Alliance{i}");
            await HistoryStoreTests.SeedAlliance(db, 700 + i, T, $"AL{i}", 100_000 + i * 2_000, name: $"Alliance{i}");
            await store.AddPlayerAsync(100 + i, i % 2 == 0 ? 500 + i : null, null);
            await store.AddAllianceAsync(1241, $"AL{i}", i % 2 == 0 ? 700 + i : null, null);
        }
    }

    private async Task<(int Queries, List<string> Rows)> FeedAsync(QueryCounter counter)
    {
        var rows = new List<string>();
        var queries = await counter.CountedAsync(
            () => Task.CompletedTask,
            async () =>
            {
                using var scope = _site.Services.CreateScope();
                var p = scope.ServiceProvider;
                var feed = new HomeFeedService(
                    p.GetRequiredService<Kingshot_Utils.Features.GiftCodes.GiftCodeStore>(),
                    p.GetRequiredService<WatchlistStore>(),
                    p.GetRequiredService<HistoryService>(),
                    new AllowAll(),
                    p.GetRequiredService<ISiteSettingsService>(),
                    p.GetRequiredService<Microsoft.Extensions.Caching.Memory.IMemoryCache>(),
                    TimeProvider.System,
                    NullLogger<HomeFeedService>.Instance
                );
                var items = await feed.GetAsync(new HomeChoice(1241, "", false), CancellationToken.None);
                rows.AddRange(items.Where(i => i.Kind == FeedKind.Watch).Select(i => $"{i.Href}|{string.Join(",", i.TitleArgs)}|{i.WhenUtc:O}"));
            }
        );
        return (queries, rows);
    }

    [Fact]
    public async Task Rows_and_order_do_not_change_and_the_query_count_does_not_grow_with_the_entries()
    {
        var settings = Get<ISiteSettingsService>();
        // Cache off so every call really queries; a wide scan and a low threshold so every watched entry can show.
        await settings.SaveAsync((await settings.GetAsync()) with { HomeFeedCacheMinutes = 0, HomeFeedWatchScan = 40, HomeFeedItems = 40, HomeFeedMinChangePercent = 0.1 });
        using var counter = QueryCounter.Start(new MySqlConnectionStringBuilder(_site.DefaultConnectionString).Database);

        await FeedAsync(counter); // the first call also loads settings; not what is measured
        await WatchAsync(0, 3);
        var (few, fewRows) = await FeedAsync(counter);
        await WatchAsync(3, 10);
        var (many, manyRows) = await FeedAsync(counter);

        Assert.Equal(4, fewRows.Count); // players 1-2 and alliances 1-2; row 0 has no history
        Assert.Equal(18, manyRows.Count);
        // All rows are from the same day and kind, so they stay in the order the feed scanned the entries: newest entry
        // first, and each step's alliance was added after its player.
        var day = T.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc).ToString("O");
        var expected = new List<string>();
        for (var i = 9; i >= 1; i--)
        {
            expected.Add($"/alliances/1241/AL{i}|[AL{i}] Alliance{i},+{2 * i}%|{day}");
            expected.Add($"/players/{100 + i}|Player{i},+{i}%|{day}");
        }

        Assert.Equal(expected, manyRows);

        Assert.Equal(few, many);
    }

    // Tags are stored case-sensitively: ABC and abc in one kingdom are two alliances, each with its own history.
    [Fact]
    public async Task Tags_that_differ_only_in_case_are_separate_alliances_in_the_feed_and_the_batches()
    {
        var db = Get<Kingshot_Utils.Data.IMySqlDb>();
        var store = Get<WatchlistStore>();
        await HistoryStoreTests.SeedAlliance(db, 801, T.AddDays(-7), "ABC", 100_000, name: "Upper");
        await HistoryStoreTests.SeedAlliance(db, 801, T, "ABC", 110_000, name: "Upper");
        await HistoryStoreTests.SeedAlliance(db, 802, T.AddDays(-7), "abc", 100_000, name: "Lower");
        await HistoryStoreTests.SeedAlliance(db, 802, T, "abc", 150_000, name: "Lower");
        await store.AddAllianceAsync(1241, "ABC", null, null); // no aid stored: looked up by the exact tag
        await store.AddAllianceAsync(1241, "abc", 802, null); // aid stored

        var history = Get<HistoryService>();
        var batch = await history.WatchedAllianceChangesAsync([(1241, "ABC", null), (1241, "abc", 802L)], CancellationToken.None);
        Assert.Equal(("Upper", 110_000L, 10_000L), (batch[(1241, "ABC")].Name, batch[(1241, "ABC")].Power, batch[(1241, "ABC")].Change7d));
        Assert.Equal(("Lower", 150_000L, 50_000L), (batch[(1241, "abc")].Name, batch[(1241, "abc")].Power, batch[(1241, "abc")].Change7d));
        // The reverse: the first entry has no aid and the second does; each keeps its own.
        var reversed = await history.WatchedAlliancesAsync([(1241, "abc", null), (1241, "ABC", 801L)], CancellationToken.None);
        Assert.Equal("Lower", reversed[(1241, "abc")].Name);
        Assert.Equal("Upper", reversed[(1241, "ABC")].Name);

        await _site.Services.GetRequiredService<ISiteSettingsService>().SaveAsync(
            (await Get<ISiteSettingsService>().GetAsync()) with { HomeFeedCacheMinutes = 0, HomeFeedMinChangePercent = 0.1 }
        );
        using var counter = QueryCounter.Start(new MySqlConnectionStringBuilder(_site.DefaultConnectionString).Database);
        var (_, rows) = await FeedAsync(counter);
        Assert.Equal(2, rows.Count);
        var day = T.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc).ToString("O");
        Assert.Contains($"/alliances/1241/ABC|[ABC] Upper,+10%|{day}", rows);
        Assert.Contains($"/alliances/1241/abc|[abc] Lower,+50%|{day}", rows);
    }
}

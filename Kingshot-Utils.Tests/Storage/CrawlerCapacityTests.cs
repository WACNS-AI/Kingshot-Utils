using System.Text.Json;
using Kingshot_Utils.Crawler;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.MightPulse.Keys;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Tests.Storage;

public class CrawlerCapacityTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 16, 12, 0, 0, TimeSpan.Zero);

    private static ApiKeyHealth Key(
        int id,
        RateLimitSnapshot? latest = null,
        bool enabled = true,
        bool invalid = false,
        bool breaker = false,
        DateTimeOffset? blockedUntil = null,
        string accountGroup = "default"
    ) => new(id, "k" + id, "1234", enabled, invalid, breaker, blockedUntil, latest, accountGroup);

    private static RateLimitSnapshot Quota(int perMinute, int perDay, int leftToday, DateTimeOffset? dayReset = null) =>
        new(perMinute, perMinute, Now.AddMinutes(1), perDay, leftToday, dayReset ?? Now.AddHours(12));

    private static readonly SiteSettings S = new()
    {
        CrawlerKeySharePercent = 50,
        InteractiveDailyReserve = 100,
        CrawlerParallelPerKey = 4,
    };

    [Fact]
    public void Multiple_keys_share_one_minute_and_daily_allowance()
    {
        var c = CrawlerCapacity.From([Key(1, Quota(60, 5_000, 1_000)), Key(2, Quota(60, 5_000, 1_000))], S, Now);
        Assert.Equal(2, c.Keys);
        Assert.Equal(30, c.PerMinute);
        Assert.Equal(1_000 - 100, c.LeftToday);
        Assert.Equal(8, c.Parallelism);
    }

    [Fact]
    public void Separate_account_groups_add_capacity()
    {
        var c = CrawlerCapacity.From(
            [Key(1, Quota(60, 5_000, 1_000), accountGroup: "a"), Key(2, Quota(60, 5_000, 2_000), accountGroup: "b")],
            S,
            Now
        );
        Assert.Equal(60, c.PerMinute);
        Assert.Equal(2_800, c.LeftToday);
    }

    [Fact]
    public void Daily_reserve_is_taken_from_one_account_allowance()
    {
        var c = CrawlerCapacity.From([Key(1, Quota(60, 5000, 80)), Key(2, Quota(60, 5000, 80))], S, Now);
        Assert.Equal(new CrawlerCapacity(0, 0, 0, 1), c);
    }

    [Fact]
    public void Lists_of_players_are_short_enough_for_the_smallest_account()
    {
        var free = Key(1, Quota(60, 5_000, 1_000), accountGroup: "a");
        var mighty = Key(2, Quota(360, 30_000, 20_000), accountGroup: "b");
        Assert.Equal(7, CrawlerCapacity.From([free, mighty], S, Now).PlayersPerCall); // a quarter of 30 a minute
        Assert.Equal(45, CrawlerCapacity.From([mighty], S, Now).PlayersPerCall);
        Assert.Equal(50, CrawlerCapacity.From([mighty], S with { CrawlerKeySharePercent = 80 }, Now).PlayersPerCall);
    }

    [Fact]
    public void A_key_that_has_not_answered_yet_counts_as_a_free_plan_key()
    {
        var c = CrawlerCapacity.From([Key(1)], S, Now);
        Assert.Equal(1, c.Keys);
        Assert.Equal(30, c.PerMinute);
        Assert.Equal(CrawlerCapacity.DefaultPerDay - 100, c.LeftToday);
    }

    [Fact]
    public void Disabled_invalid_tripped_blocked_and_spent_keys_add_nothing()
    {
        var c = CrawlerCapacity.From(
            [
                Key(1, enabled: false),
                Key(2, invalid: true),
                Key(3, breaker: true),
                Key(4, blockedUntil: Now.AddSeconds(30)),
                Key(5, Quota(60, 5_000, 100)), // at the reserve
            ],
            S,
            Now
        );
        Assert.Equal(new CrawlerCapacity(0, 0, 0, 1), c);
    }

    [Fact]
    public void A_key_spent_yesterday_is_full_again_after_the_daily_reset()
    {
        var c = CrawlerCapacity.From([Key(1, Quota(60, 5_000, 0, dayReset: Now.AddMinutes(-1)))], S, Now);
        Assert.Equal(1, c.Keys);
        Assert.Equal(4_900, c.LeftToday);
    }

    [Fact]
    public void Parallelism_is_capped()
    {
        var keys = Enumerable.Range(1, 40).Select(i => Key(i)).ToList();
        Assert.Equal(CrawlerJob.MaxAutoParallelism, CrawlerCapacity.From(keys, S, Now).Parallelism);
    }

    [Fact]
    public void Players_in_no_alliance_are_taken_from_the_player_boards_only()
    {
        var kd = JsonSerializer.Deserialize<KingdomDetailDto>(
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "kingdom_boards.json")),
            MightPulseJson.Options
        )!;
        var keys = CrawlerJob.UnaffiliatedPlayers(kd.Boards!);
        Assert.Equal(23, keys.Count); // the recorded kingdom 1241: 23 players on its boards are in no alliance
        Assert.All(keys, k => Assert.StartsWith("player:governor:", k, StringComparison.Ordinal));
        Assert.Equal(keys.Count, keys.Distinct().Count());
    }
}

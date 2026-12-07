using System.Text.Json;
using System.Text.RegularExpressions;
using Kingshot_Utils.Features.Alliances;
using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Features.History;
using Kingshot_Utils.Features.Home;
using Kingshot_Utils.Features.Kingdoms;
using Kingshot_Utils.Features.Kvk;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.Features;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Tests.Settings;

/// <summary>The settings S2-2 moved out of code: each default equals the old constant, each rule reads its setting, bad values are refused.</summary>
public class OverhaulSweepSettingsTests
{
    private static readonly DateTime Now = new(2026, 11, 12, 12, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData("home.alliance_member_cap", 100)]
    [InlineData("home.upcoming_events_shown", 5)]
    [InlineData("home.war_room.kvk_soon_hours", 0)]
    [InlineData("alliance.power_band_count", 10)]
    [InlineData("kingdom.board_rows_shown", 100)]
    [InlineData("history.trend_days", 90)]
    [InlineData("history.roster_days", 30)]
    [InlineData("history.ranking_size", 5)]
    [InlineData("kvk.live_refresh_seconds", 300)]
    [InlineData("events.signup_horizon_days", 60)]
    [InlineData("schedule.max_items", 30)]
    [InlineData("schedule.window_days_max", 60)]
    public void Number_defaults_equal_the_old_constants(string key, int expected) => Assert.Equal(expected, SettingsCatalog.Find(key).Default);

    [Fact]
    public void List_defaults_equal_the_old_constants()
    {
        Assert.Equal([20, 24, 29], AllianceSettings.TcBucketBounds.DefaultOf());
        Assert.Equal([1, 10, 20], KingdomSettings.ConcentrationCutoffs.DefaultOf());
        Assert.Equal([7, 30], HistorySettings.WindowsDays.DefaultOf());
        Assert.Equal(["infantry", "cavalry", "archer"], EventSettings.TroopTypes.DefaultOf());
        Assert.Equal(["kvk", "event", "quiet"], HomeSettings.WarRoomModeOrder.DefaultOf());
        Assert.Equal(["reset", "next", "then"], HomeSettings.WarRoomTileOrder.DefaultOf());
        Assert.Equal(["active_players", "gov_power", "kills", "troop_power", "migrant_score", "mystic_trial"], KvkSettings.HeadToHeadMetrics.DefaultOf());
        Assert.Equal("personal_power", KingdomSettings.PowerBoardSlug.DefaultOf());
    }

    [Fact]
    public void Default_board_groups_cover_every_board_once_and_need_no_other_group()
    {
        var groups = BoardGroups.Resolve(KingdomSettings.BoardGroups.DefaultOf());
        Assert.Equal(["alliances", "governors", "heroes", "trials"], groups.Select(g => g.Id));
        Assert.Equal(LeaderboardCatalog.All.Select(b => b.Slug).Order(), groups.SelectMany(g => g.Slugs).Order());
        Assert.Null(BoardGroups.Check(KingdomSettings.BoardGroups.DefaultOf()));
    }

    [Fact]
    public void A_board_in_no_group_falls_into_Other()
    {
        var json = JsonDocument.Parse("""[{"id":"a","titleKey":"Scout.Kingdom.Group.Alliances","tile":"gold","open":true,"slugs":["alliance_power"]}]""").RootElement;
        var groups = BoardGroups.Resolve(json);
        Assert.Equal(["a", BoardGroups.OtherId], groups.Select(g => g.Id));
        Assert.Equal(LeaderboardCatalog.All.Count - 1, groups[1].Slugs.Count);
        Assert.DoesNotContain("alliance_power", groups[1].Slugs);
    }

    [Theory]
    [InlineData("""[]""")]
    [InlineData("""[{"id":"a","titleKey":"x","slugs":["nope"]}]""")]
    [InlineData("""[{"id":"a","titleKey":"x","slugs":["kills"]},{"id":"b","titleKey":"x","slugs":["kills"]}]""")]
    [InlineData("""[{"id":"a","titleKey":"x","slugs":["kills"]},{"id":"a","titleKey":"x","slugs":["pet_power"]}]""")]
    [InlineData("""[{"id":"other","titleKey":"x","slugs":["kills"]}]""")]
    [InlineData("""[{"titleKey":"x","slugs":["kills"]}]""")]
    [InlineData("""{"not":"a list"}""")]
    [InlineData("""[null]""")]
    [InlineData("""[{"id":"a","titleKey":"x","slugs":[null]}]""")]
    [InlineData("""[{"id":"a","titleKey":"x","slugs":[]}]""")]
    [InlineData("""[{"id":"","titleKey":"x","slugs":["kills"]}]""")]
    public void Bad_board_groups_are_refused(string json)
    {
        var def = SettingsCatalog.Find("kingdom.board_groups");
        var (_, error) = SettingValues.Parse(def, json);
        Assert.NotNull(error);
    }

    [Theory]
    [InlineData("alliance.tc_bucket_bounds", "[24,20]")]
    [InlineData("alliance.tc_bucket_bounds", "[20,20]")]
    [InlineData("alliance.tc_bucket_bounds", "[]")]
    [InlineData("alliance.tc_bucket_bounds", "[1,2,3,4,5,6,7]")]
    [InlineData("kingdom.concentration_cutoffs", "[10,1]")]
    [InlineData("history.windows_days", "[7,14,30,60]")]
    [InlineData("history.windows_days", "[0]")]
    [InlineData("home.war_room.mode_order", """["kvk","kvk"]""")]
    [InlineData("home.war_room.mode_order", """["nope"]""")]
    [InlineData("home.war_room.tile_order", """["reset","next"]""")]
    [InlineData("kvk.head_to_head_metrics", """["power"]""")]
    [InlineData("ranking.power_board_slug", "\"alliance_power\"")]
    [InlineData("ranking.power_board_slug", "\"nope\"")]
    [InlineData("game.troop_types", """["Infantry"]""")]
    [InlineData("game.troop_types", """["archer","archer"]""")]
    public void Bad_values_are_refused(string key, string json) => Assert.NotNull(SettingValues.Parse(SettingsCatalog.Find(key), json).Error);

    [Theory]
    [InlineData("alliance.tc_bucket_bounds", "[18,26]")]
    [InlineData("kingdom.concentration_cutoffs", "[3,5,50]")]
    [InlineData("history.windows_days", "[14]")]
    [InlineData("home.war_room.mode_order", """["event","kvk"]""")]
    [InlineData("home.war_room.tile_order", """["then","reset","next"]""")]
    [InlineData("kvk.head_to_head_metrics", """["kills","gov_power"]""")]
    [InlineData("ranking.power_board_slug", "\"troop_power\"")]
    [InlineData("game.troop_types", """["infantry","cavalry","archer","siege"]""")]
    public void Good_values_are_accepted(string key, string json) => Assert.Null(SettingValues.Parse(SettingsCatalog.Find(key), json).Error);

    [Fact]
    public void Tc_buckets_follow_the_bounds()
    {
        Assert.Equal(["≤20", "21–24", "25–29", "30+"], AllianceCompare.TcBucketLabels());
        Assert.Equal(["≤18", "19–26", "27+"], AllianceCompare.TcBucketLabels([18, 26]));
        Assert.Equal(["≤30", "31+"], AllianceCompare.TcBucketLabels([30]));
        Assert.Equal(1, AllianceCompare.BucketIndex(19, [18, 26]));
        Assert.Equal(2, AllianceCompare.BucketIndex(40, [18, 26]));
        Assert.Equal("21–24", AllianceCompare.BucketFor(22));
    }

    private static AllianceDetailsVm Side(string tag, params (long? Power, int? Tc)[] members) =>
        new()
        {
            Kid = 1,
            Tag = tag,
            Aid = 1,
            Roster = members.Select((m, i) => new AllianceMemberVm((1000 + i).ToString(), $"m{i}", m.Power, m.Tc, null, 1, "R1", null)).ToList(),
        };

    [Fact]
    public void Compare_uses_the_given_bounds_and_band_count()
    {
        var vm = AllianceCompare.Build(Side("AAA", (100, 10), (50, 20), (10, 30)), Side("BBB", (5, 5)), [15, 25], 4);

        Assert.Equal(["≤15", "16–25", "26+"], vm.TcBucketLabels);
        Assert.Equal([1, 1, 1], vm.A.TcBuckets.Values);
        Assert.Equal(4, vm.PowerBandCount);
        Assert.Equal(4, vm.A.PowerBands.Count);
    }

    [Fact]
    public void Concentration_follows_the_cutoffs()
    {
        var c = PowerConcentration.Compute(1000, [100, 400, 200], [2, 3])!;

        Assert.Equal([2, 3], c.Shares.Select(s => s.Top));
        Assert.Equal(0.6, c.Shares[0].Share, 10);
        Assert.Equal(0.7, c.Shares[1].Share, 10);
    }

    [Fact]
    public void Head_to_head_shows_the_chosen_rows_in_order()
    {
        var k = new KingdomDto { ActivePlayers = 1, GovPower = 2, Kills = 3, TroopPower = 4, MigrantScore = 5, MysticTrial = 6 };

        Assert.Equal(["kills", "gov_power"], HeadToHead.Build(k, k, ["kills", "gov_power"]).Select(r => r.Key));
        Assert.Equal(6, HeadToHead.Build(k, k).Count);
    }

    [Fact]
    public void Live_refresh_reads_its_setting()
    {
        var live = new KvkVm { Kid = 1, Days = [new KvkDayVm(1, "I", KvkDayStatus.InProgress, null, null, null, KvkDayOutcome.None, null, null)] };
        var page = new PageResult<KvkVm>(MightPulseStatus.Ok, live, false, null, null);

        Assert.Equal(300, KvkRefresh.Seconds(page));
        Assert.Equal(90, KvkRefresh.Seconds(page, liveSeconds: 90));
    }

    [Fact]
    public void Upcoming_events_follow_the_limit()
    {
        var events = new EventsVm(
            1,
            null,
            8,
            [new EventCategoryVm("c", Enumerable.Range(1, 8).Select(i => new EventVm($"e{i}", null, Now.AddHours(i).ToString("O"), null)).ToList())]
        );

        Assert.Equal(5, UpcomingEvents.Select(events, Now).Count);
        Assert.Equal(2, UpcomingEvents.Select(events, Now, 2).Count);
    }

    private static KvkDayVm KvkDay(int day, KvkDayStatus status, string? begin = null) =>
        new(day, RomanNumeral.Of(day), status, null, null, null, KvkDayOutcome.None, begin, null);

    // The war room takes the merged schedule (S2-4): owner events as schedule items, soonest first.
    private static IReadOnlyList<Kingshot_Utils.Features.Schedule.ScheduleItem> Calendar(params Kingshot_Utils.Features.Schedule.ScheduleItem[] items) =>
        items.OrderBy(i => i.StartsUtc).ToList();

    private static readonly DateTime? Reset = Now.AddHours(12);

    private static Kingshot_Utils.Features.Schedule.ScheduleItem Item(string name, DateTime starts) =>
        new(
            name + starts.Ticks,
            Kingshot_Utils.Features.Schedule.ScheduleKind.OwnerEvent,
            [],
            name,
            null,
            null,
            starts,
            null,
            Kingshot_Utils.Features.Schedule.ScheduleState.Upcoming,
            Kingshot_Utils.Features.Schedule.ScheduleConfidence.Confirmed,
            null,
            null,
            null,
            null,
            false,
            null,
            null
        );

    [Fact]
    public void War_room_mode_order_decides_between_a_live_kvk_day_and_the_next_event()
    {
        var kvk = new KvkVm { Kid = 1, Days = [KvkDay(1, KvkDayStatus.InProgress)] };
        var calendar = Calendar(Item("Foo", Now.AddHours(3)));

        Assert.Equal(WarRoomMode.KvkPrep, WarRoomBuilder.Build(1, kvk, calendar, Reset, Now).Mode);
        var eventFirst = new WarRoomOptions(["event", "kvk", "quiet"], HomeSettings.WarRoomTileOrder.DefaultOf(), 0);
        Assert.Equal(WarRoomMode.NextEvent, WarRoomBuilder.Build(1, kvk, calendar, Reset, Now, eventFirst).Mode);
        var noEvents = new WarRoomOptions(["quiet"], HomeSettings.WarRoomTileOrder.DefaultOf(), 0);
        Assert.Equal(WarRoomMode.Quiet, WarRoomBuilder.Build(1, kvk, calendar, Reset, Now, noEvents).Mode);
    }

    [Fact]
    public void War_room_tile_order_reorders_the_tiles()
    {
        var calendar = Calendar(Item("Foo", Now.AddHours(3)));
        var options = new WarRoomOptions(HomeSettings.WarRoomModeOrder.DefaultOf(), ["then", "next", "reset"], 0);

        var tiles = WarRoomBuilder.Build(1, null, calendar, Reset, Now, options).Tiles;

        Assert.Equal(["HomeKc.Tile.Then", "HomeKc.Tile.NextEvent", "HomeKc.Tile.Reset"], tiles.Select(t => t.LabelKey));
    }

    [Fact]
    public void A_coming_kvk_day_takes_the_third_tile_only_within_the_soon_hours()
    {
        var kvk = new KvkVm { Kid = 1, Days = [KvkDay(1, KvkDayStatus.Soon, Now.AddHours(30).ToString("O"))] };
        var calendar = Calendar(Item("Foo", Now.AddHours(3)), Item("Bar", Now.AddHours(5)));
        var modes = HomeSettings.WarRoomModeOrder.DefaultOf();
        var tiles = HomeSettings.WarRoomTileOrder.DefaultOf();

        Assert.Equal("HomeKc.Tile.KvkDay", WarRoomBuilder.Build(1, kvk, calendar, Reset, Now, new WarRoomOptions(modes, tiles, 0)).Tiles[2].LabelKey);
        Assert.Equal("HomeKc.Tile.KvkDay", WarRoomBuilder.Build(1, kvk, calendar, Reset, Now, new WarRoomOptions(modes, tiles, 48)).Tiles[2].LabelKey);
        Assert.Equal("HomeKc.Tile.Then", WarRoomBuilder.Build(1, kvk, calendar, Reset, Now, new WarRoomOptions(modes, tiles, 24)).Tiles[2].LabelKey);
    }

    [Fact]
    public void The_swept_constants_are_gone_from_the_source()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "Kingshot-Utils", "Features")))
            dir = dir.Parent;
        var features = Path.Combine(dir!.FullName, "Kingshot-Utils", "Features");
        string[] gone =
        [
            @"const int MemberCap\b",
            @"const int Take = 5",
            @"const int PowerBandCount",
            @"const string TcUpTo20",
            @"const int BoardLimit",
            @"const int TrendDays",
            @"const int RosterDays",
            @"const int RankingSize",
            @"int\[\] Windows = ",
            @"const int LiveSeconds",
            @"const int MaxItems",
            @"IReadOnlyList<string> TroopTypes = \[",
            @"AddDays\(60\)",
        ];
        var sources = Directory.EnumerateFiles(features, "*.*", SearchOption.AllDirectories).Where(f => f.EndsWith(".cs") || f.EndsWith(".cshtml")).ToList();
        foreach (var pattern in gone)
        {
            var hits = sources.Where(f => Regex.IsMatch(File.ReadAllText(f), pattern)).Select(Path.GetFileName).ToList();
            Assert.True(hits.Count == 0, $"{pattern} is still in {string.Join(", ", hits)}");
        }
    }
}

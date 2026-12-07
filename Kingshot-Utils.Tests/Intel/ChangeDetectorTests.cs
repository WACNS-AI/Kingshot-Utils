using Kingshot_Utils.Features.History;
using Kingshot_Utils.Features.Intel.Changes;
using Kingshot_Utils.Tests.Insights;

namespace Kingshot_Utils.Tests.Intel;

/// <summary>The detection rules are pure: a pair of rows in, events out. No database.</summary>
public class ChangeDetectorTests
{
    private static readonly ChangeOptions Defaults = ChangeOptions.From(new TestSettings());

    private static PlayerPair Pair(int gap = 1, Action<PlayerPair>? with = null)
    {
        var p = new PlayerPair
        {
            Uid = 7,
            Day = new DateTime(2026, 12, 7),
            PrevDay = new DateTime(2026, 12, 7).AddDays(-gap),
            Name = "Aria",
            PrevName = "Aria",
            Kid = 240,
            PrevKid = 240,
            AllianceAid = 500,
            PrevAllianceAid = 500,
            AllianceTag = "AAA",
            PrevAllianceTag = "AAA",
            Power = 100_000_000,
            PrevPower = 100_000_000,
            Kills = 10_000_000,
            PrevKills = 10_000_000,
            TcLevel = 25,
            PrevTcLevel = 25,
            LocHash = 1,
            PrevLocHash = 1,
        };
        with?.Invoke(p);
        return p;
    }

    private static NewChange Only(IReadOnlyList<NewChange> events) => Assert.Single(events);

    [Fact]
    public void An_unchanged_pair_makes_no_event()
    {
        Assert.Empty(ChangeDetector.ForPlayer(Pair(), Defaults));
    }

    [Fact]
    public void The_first_row_ever_seen_of_a_player_makes_nothing()
    {
        Assert.Empty(ChangeDetector.ForPlayer(Pair(with: p => { p.PrevDay = null; p.PrevName = "Old"; p.PrevPower = 1; }), Defaults));
    }

    [Fact]
    public void Power_up_needs_both_the_percent_and_the_amount()
    {
        // +6% and +6,000,000: an event, notable (below the anomaly jump of 15%)
        var up = Only(ChangeDetector.ForPlayer(Pair(with: p => p.Power = 106_000_000), Defaults));
        Assert.Equal(ChangeKinds.PowerUp, up.Kind);
        Assert.Equal(ChangeKinds.Notable, up.Severity);
        Assert.Equal(6.00m, up.Pct);
        Assert.Equal(6_000_000, up.Delta);
        Assert.Equal(new DateOnly(2026, 12, 6), up.PrevDay);
        Assert.Equal(240, up.Kid);

        // +4%: below the percent
        Assert.Empty(ChangeDetector.ForPlayer(Pair(with: p => p.Power = 104_000_000), Defaults));
        // +6% of a small player: below the amount (300,000)
        Assert.Empty(ChangeDetector.ForPlayer(Pair(with: p => { p.PrevPower = 1_000_000; p.Power = 1_060_000; }), Defaults));
    }

    [Fact]
    public void A_big_move_is_an_anomaly_and_a_fall_is_power_down()
    {
        var jump = Only(ChangeDetector.ForPlayer(Pair(with: p => p.Power = 120_000_000), Defaults));
        Assert.Equal(ChangeKinds.PowerUp, jump.Kind);
        Assert.Equal(ChangeKinds.Anomaly, jump.Severity);

        var drop = Only(ChangeDetector.ForPlayer(Pair(with: p => p.Power = 85_000_000), Defaults));
        Assert.Equal(ChangeKinds.PowerDown, drop.Kind);
        Assert.Equal(ChangeKinds.Anomaly, drop.Severity);
        Assert.Equal(-15.00m, drop.Pct);
        Assert.Equal(-15_000_000, drop.Delta);
    }

    [Fact]
    public void Power_moves_over_a_longer_gap_than_the_anomaly_gap_make_no_power_event()
    {
        // 5 days apart: inside changes.max_gap_days (7) but above insights.anomaly_max_gap_days (3)
        Assert.Empty(ChangeDetector.ForPlayer(Pair(gap: 5, with: p => p.Power = 120_000_000), Defaults));
    }

    [Fact]
    public void A_gap_above_the_maximum_makes_no_event_of_any_kind()
    {
        var old = Pair(gap: 8, with: p => { p.Name = "New"; p.TcLevel = 30; p.Kid = 241; });
        Assert.Empty(ChangeDetector.ForPlayer(old, Defaults));
        // the same pair one day inside the limit is a rename, a TC rise and a transfer
        var near = Pair(gap: 7, with: p => { p.Name = "New"; p.TcLevel = 30; p.Kid = 241; });
        Assert.Equal(
            [ChangeKinds.TcUp, ChangeKinds.Rename, ChangeKinds.Transfer],
            ChangeDetector.ForPlayer(near, Defaults).Select(e => e.Kind).ToArray()
        );
    }

    [Fact]
    public void Kills_jump_needs_the_percent_and_the_amount()
    {
        var e = Only(ChangeDetector.ForPlayer(Pair(with: p => p.Kills = 12_000_000), Defaults));
        Assert.Equal(ChangeKinds.KillsJump, e.Kind);
        Assert.Equal(20.00m, e.Pct);
        Assert.Equal(2_000_000, e.Delta);
        Assert.Empty(ChangeDetector.ForPlayer(Pair(with: p => p.Kills = 10_500_000), Defaults)); // +5%
        Assert.Empty(ChangeDetector.ForPlayer(Pair(with: p => { p.PrevKills = 100_000; p.Kills = 150_000; }), Defaults)); // +50% but only 50,000
    }

    [Fact]
    public void Town_center_up_is_an_event_and_down_is_not()
    {
        var e = Only(ChangeDetector.ForPlayer(Pair(with: p => p.TcLevel = 26), Defaults));
        Assert.Equal(ChangeKinds.TcUp, e.Kind);
        Assert.Equal("25", e.From);
        Assert.Equal("26", e.To);
        Assert.Empty(ChangeDetector.ForPlayer(Pair(with: p => p.TcLevel = 24), Defaults));
    }

    [Fact]
    public void A_rename_needs_two_non_empty_names()
    {
        var e = Only(ChangeDetector.ForPlayer(Pair(with: p => p.Name = "Brenna"), Defaults));
        Assert.Equal(ChangeKinds.Rename, e.Kind);
        Assert.Equal("Aria", e.From);
        Assert.Equal("Brenna", e.To);
        Assert.Empty(ChangeDetector.ForPlayer(Pair(with: p => p.Name = null), Defaults));
        Assert.Empty(ChangeDetector.ForPlayer(Pair(with: p => p.PrevName = ""), Defaults));
    }

    [Fact]
    public void Joining_leaving_and_moving_alliance_are_told_apart()
    {
        var join = Only(ChangeDetector.ForPlayer(Pair(with: p => { p.PrevAllianceAid = null; p.PrevAllianceTag = null; }), Defaults));
        Assert.Equal(ChangeKinds.AllianceJoin, join.Kind);
        Assert.Null(join.From);
        Assert.Equal("AAA", join.To);

        var leave = Only(ChangeDetector.ForPlayer(Pair(with: p => { p.AllianceAid = null; p.AllianceTag = null; }), Defaults));
        Assert.Equal(ChangeKinds.AllianceLeave, leave.Kind);
        Assert.Equal("AAA", leave.From);

        var move = Only(ChangeDetector.ForPlayer(Pair(with: p => { p.AllianceAid = 501; p.AllianceTag = "BBB"; }), Defaults));
        Assert.Equal(ChangeKinds.AllianceMove, move.Kind);
        Assert.Equal("AAA", move.From);
        Assert.Equal("BBB", move.To);
    }

    [Fact]
    public void A_transfer_needs_two_known_kingdoms()
    {
        var e = Only(ChangeDetector.ForPlayer(Pair(with: p => p.Kid = 241), Defaults));
        Assert.Equal(ChangeKinds.Transfer, e.Kind);
        Assert.Equal("240", e.From);
        Assert.Equal("241", e.To);
        Assert.Empty(ChangeDetector.ForPlayer(Pair(with: p => p.PrevKid = null), Defaults));
    }

    [Fact]
    public void Moved_city_needs_two_location_hashes_and_carries_no_place()
    {
        var e = Only(ChangeDetector.ForPlayer(Pair(with: p => p.LocHash = 99), Defaults));
        Assert.Equal(ChangeKinds.MovedCity, e.Kind);
        Assert.Null(e.From);
        Assert.Null(e.To);
        Assert.Empty(ChangeDetector.ForPlayer(Pair(with: p => p.PrevLocHash = null), Defaults));
    }

    [Fact]
    public void Thresholds_come_from_the_settings()
    {
        var settings = new TestSettings();
        settings.Overrides["changes.power_pct"] = 1m;
        settings.Overrides["changes.power_min"] = 100_000;
        var loose = ChangeOptions.From(settings);
        Assert.Single(ChangeDetector.ForPlayer(Pair(with: p => p.Power = 102_000_000), loose));
        Assert.Empty(ChangeDetector.ForPlayer(Pair(with: p => p.Power = 102_000_000), Defaults));
    }

    private static AlliancePair AlliancePair(Action<AlliancePair>? with = null)
    {
        var a = new AlliancePair
        {
            Aid = 500,
            Day = new DateTime(2026, 12, 7),
            PrevDay = new DateTime(2026, 12, 6),
            Kid = 240,
            Tag = "AAA",
            PrevTag = "AAA",
            Name = "Alpha",
            PrevName = "Alpha",
            Power = 1_000_000_000,
            PrevPower = 1_000_000_000,
        };
        with?.Invoke(a);
        return a;
    }

    [Fact]
    public void An_alliance_tag_change_is_a_rename_and_a_name_only_change_says_so()
    {
        var tag = Only(ChangeDetector.ForAlliance(AlliancePair(a => a.Tag = "ZZZ"), Defaults));
        Assert.Equal(ChangeKinds.AllianceRenamed, tag.Kind);
        Assert.Equal("AAA", tag.From);
        Assert.Equal("ZZZ", tag.To);
        Assert.Null(tag.Delta);

        var name = Only(ChangeDetector.ForAlliance(AlliancePair(a => a.Name = "Omega"), Defaults));
        Assert.Equal("Alpha", name.From);
        Assert.Equal("Omega", name.To);
        Assert.Equal(ChangeKinds.NameOnly, name.Delta);
    }

    [Fact]
    public void An_alliance_power_swing_needs_the_percent_and_the_amount()
    {
        var up = Only(ChangeDetector.ForAlliance(AlliancePair(a => a.Power = 1_041_000_000), Defaults));
        Assert.Equal(ChangeKinds.PowerSwing, up.Kind);
        Assert.Equal(4.10m, up.Pct);
        Assert.Equal(41_000_000, up.Delta);
        Assert.Empty(ChangeDetector.ForAlliance(AlliancePair(a => a.Power = 1_020_000_000), Defaults)); // +2%
        Assert.Empty(ChangeDetector.ForAlliance(AlliancePair(a => { a.PrevPower = 50_000_000; a.Power = 53_000_000; }), Defaults)); // +6% but 3,000,000
    }

    [Fact]
    public void Roster_changes_are_joins_leaves_and_rank_moves_of_members_on_both_days()
    {
        var before = new HashSet<long> { 1, 2, 3 };
        var after = new HashSet<long> { 2, 3, 4 };
        var events = ChangeDetector.ForRoster(
            500,
            240,
            new DateOnly(2026, 12, 7),
            new DateOnly(2026, 12, 6),
            before,
            after,
            new Dictionary<long, int> { [2] = 3, [3] = 4 },
            new Dictionary<long, int> { [2] = 4, [3] = 3 },
            new Dictionary<long, string?> { [1] = "BBB" },
            Defaults
        );

        Assert.Equal(
            [(ChangeKinds.MemberLeft, 1L), (ChangeKinds.MemberJoined, 4L), (ChangeKinds.MemberPromoted, 2L), (ChangeKinds.MemberDemoted, 3L)],
            events.Select(e => (e.Kind, e.SubjectUid)).ToArray()
        );
        Assert.Equal("BBB", events.Single(e => e.Kind == ChangeKinds.MemberLeft).To);
        var promoted = events.Single(e => e.Kind == ChangeKinds.MemberPromoted);
        Assert.Equal(("3", "4"), (promoted.From, promoted.To));
        Assert.All(events, e => Assert.Equal((ChangeKinds.Alliance, 500L, 240), (e.EntityKind, e.EntityId, e.Kid)));
    }

    [Fact]
    public void Rosters_further_apart_than_the_gap_make_no_events()
    {
        var events = ChangeDetector.ForRoster(
            500, null, new DateOnly(2026, 12, 7), new DateOnly(2026, 11, 20),
            new HashSet<long> { 1 }, new HashSet<long> { 2 },
            new Dictionary<long, int>(), new Dictionary<long, int>(), new Dictionary<long, string?>(), Defaults);
        Assert.Empty(events);
    }

    [Theory]
    [InlineData(100, 106, 6.00)]
    [InlineData(300, 301, 0.33)]
    [InlineData(100, 50, -50.00)]
    public void Pct_is_delta_over_previous_to_two_decimals(long prev, long cur, double expected)
    {
        Assert.Equal((decimal)expected, ChangeDetector.Pct(prev, cur));
    }

    [Fact]
    public void Pct_is_unknown_without_a_positive_previous_value()
    {
        Assert.Null(ChangeDetector.Pct(0, 5));
    }

    [Fact]
    public void Location_hash_matches_the_mysql_crc32_of_x_colon_y()
    {
        Assert.Equal(0xCBF43926u, LocationHash.Crc32("123456789")); // the standard CRC-32 check value
        Assert.Equal(LocationHash.Crc32("12:34"), LocationHash.Of(12, 34));
        Assert.NotEqual(LocationHash.Of(12, 34), LocationHash.Of(34, 12));
        Assert.Null(LocationHash.Of(12, null));
        Assert.Null(LocationHash.Of(null, 34));
    }

    [Fact]
    public void A_watermark_survives_being_written_and_read()
    {
        var mark = new Watermark(new DateTime(2026, 12, 7, 10, 30, 15, 123, DateTimeKind.Utc).AddTicks(4560), 4242, new DateOnly(2026, 12, 6));
        Assert.Equal(mark, Watermark.Parse(mark.Serialize()));
        Assert.Equal(mark with { CaughtUp = true }, Watermark.Parse((mark with { CaughtUp = true }).Serialize()));
        Assert.False(Watermark.Parse("2026-12-07T10:30:15.123456|4242|2026-12-06")!.Value.CaughtUp); // a three-part value from before the flag
        Assert.Null(Watermark.Parse(null));
        Assert.Null(Watermark.Parse("garbage"));
    }
}

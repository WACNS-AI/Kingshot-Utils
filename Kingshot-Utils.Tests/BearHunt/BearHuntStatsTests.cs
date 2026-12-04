using Kingshot_Utils.Features.BearHunt;
using Kingshot_Utils.Features.History;

namespace Kingshot_Utils.Tests.BearHunt;

public class BearHuntStatsTests
{
    private static readonly BearHuntRules Rules = new(
        TopCount: 2,
        MinHunts: 3,
        FrontRows: 1,
        UnreliableBelowPercent: 75,
        PromotionAttendancePercent: 90,
        PromotionGrowthPercent: 10
    );

    private static Hunt H(long id, int day) =>
        new(id, new DateTime(2026, 11, day, 20, 0, 0, DateTimeKind.Utc), null, null, null, DateTime.UtcNow);

    private static long _next;

    private static HuntEntry E(long hunt, string key, bool expected = true, bool? joined = true, long? damage = null, int? row = null) =>
        new(++_next, hunt, key, key, "P-" + key, expected, joined, damage, null, row);

    [Fact]
    public void Attendance_counts_expected_or_joined_and_ignores_unmarked()
    {
        var hunts = new[] { H(1, 1), H(2, 2), H(3, 3), H(4, 4) };
        var entries = new[]
        {
            E(1, "a", joined: true),
            E(2, "a", joined: false),
            E(3, "a", joined: null), // not marked: not counted
            E(4, "a", expected: false, joined: true), // joined without being expected: counted
            E(1, "b", expected: false, joined: false), // neither expected nor joined: not counted
        };
        var r = BearHuntStats.Build(hunts, entries, Rules);
        var a = r.Attendance.Single(x => x.Player.Key == "a");
        Assert.Equal((3, 2, 67), (a.Counted, a.Joined, a.RatePercent!.Value));
        var b = r.Attendance.Single(x => x.Player.Key == "b");
        Assert.Equal(0, b.Counted);
        Assert.Null(b.RatePercent); // shown as "—", never 0
    }

    [Fact]
    public void Top_contributors_sum_damage_and_skip_missing()
    {
        var hunts = new[] { H(1, 1), H(2, 2) };
        var entries = new[]
        {
            E(1, "a", damage: 100),
            E(2, "a", damage: 50),
            E(1, "b", damage: 200),
            E(1, "c", damage: null),
            E(2, "d", damage: 10),
        };
        var top = BearHuntStats.Build(hunts, entries, Rules).TopContributors;
        Assert.Equal(["b", "a"], top.Select(t => t.Player.Key));
        Assert.Equal((150L, 2, 100L), (top[1].TotalDamage, top[1].Hunts, top[1].BestDamage));
    }

    [Fact]
    public void Trend_sums_per_day_and_leaves_days_without_damage_null()
    {
        var hunts = new[] { H(1, 1), H(2, 1), H(3, 2) };
        var entries = new[] { E(1, "a", damage: 100), E(2, "a", damage: 20), E(3, "a", damage: null) };
        var r = BearHuntStats.Build(hunts, entries, Rules);
        Assert.Equal([new Point(new DateOnly(2026, 11, 1), 120), new Point(new DateOnly(2026, 11, 2), null)], r.Trend);
        Assert.Equal(3, r.Hunts[0].Hunt.Id); // newest first
        Assert.Null(r.Hunts[0].TotalDamage);
    }

    [Fact]
    public void Unreliable_needs_min_front_row_hunts()
    {
        var hunts = Enumerable.Range(1, 4).Select(i => H(i, i)).ToArray();
        var entries = new[]
        {
            // a: front row 3 times, joined once → 33 % → unreliable
            E(1, "a", joined: true, row: 1),
            E(2, "a", joined: false, row: 1),
            E(3, "a", joined: false, row: 1),
            // b: front row twice, missed both, back row once → too few front-row hunts
            E(1, "b", joined: false, row: 1),
            E(2, "b", joined: false, row: 1),
            E(3, "b", joined: false, row: 2),
            // c: front row 4 times, joined 3 → exactly 75 % → not below
            E(1, "c", joined: true, row: 1),
            E(2, "c", joined: true, row: 1),
            E(3, "c", joined: true, row: 1),
            E(4, "c", joined: false, row: 1),
        };
        var u = Assert.Single(BearHuntStats.Build(hunts, entries, Rules).Unreliable);
        Assert.Equal(("a", 3, 1, 33), (u.Player.Key, u.FrontCounted, u.FrontJoined, u.RatePercent));
    }

    [Fact]
    public void Promotion_needs_attendance_and_rising_damage_and_not_front_row()
    {
        var hunts = Enumerable.Range(1, 4).Select(i => H(i, i)).ToArray();
        var entries = new List<HuntEntry>();
        foreach (
            var (key, row, damages, joinedLast) in new[]
            {
                ("rising", 3, new long[] { 100, 100, 150, 150 }, true), // +50 % → candidate
                ("front", 1, new long[] { 100, 100, 150, 150 }, true), // already in the front row
                ("flat", 3, new long[] { 100, 100, 105, 105 }, true), // +5 % < 10 %
                ("absent", 3, new long[] { 100, 100, 150, 150 }, false), // 75 % attendance < 90 %
            }
        )
        {
            for (var i = 0; i < 4; i++)
                entries.Add(E(i + 1, key, joined: i < 3 || joinedLast, damage: damages[i], row: row));
        }

        var p = Assert.Single(BearHuntStats.Build(hunts, entries, Rules).Promotion);
        Assert.Equal(
            ("rising", 100L, 150L, 50, 3),
            (p.Player.Key, p.EarlierAverage, p.LaterAverage, p.GrowthPercent!.Value, p.LatestRow!.Value)
        );
    }

    [Fact]
    public void Key_prefers_governor_id_and_folds_name_case()
    {
        Assert.Equal("123", HuntEntry.KeyFor(" 123 ", "Ann"));
        Assert.Equal("name:ann", HuntEntry.KeyFor(null, "  ANN "));
    }
}

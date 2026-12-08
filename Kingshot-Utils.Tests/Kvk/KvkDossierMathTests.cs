using Kingshot_Utils.Features.History;
using Kingshot_Utils.Features.Kvk.Dossier;
using Kingshot_Utils.Features.Sensitive;
using Kingshot_Utils.MightPulse.Dtos;

namespace Kingshot_Utils.Tests.Kvk;

/// <summary>The dossier's pure numbers (spec S5 4.3): growth over the window, alliance rows, concentration, spread, town-centre divisions, shield chips.</summary>
public class KvkDossierMathTests
{
    private static readonly DateOnly Today = new(2026, 12, 8);
    private static readonly DateTimeOffset Now = new(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);

    private static List<Point> Line(int days, long start, long step) =>
        Enumerable.Range(0, days).Select(i => new Point(Today.AddDays(i - days + 1), start + step * i)).ToList();

    [Fact]
    public void Change_is_last_against_the_first_point_inside_the_window()
    {
        var pts = Line(40, 1000, 10); // 40 days, +10 a day
        var c = KvkDossierMath.Change(pts, 30)!.Value;
        Assert.Equal(30, c.Days);
        Assert.Equal((1390 - 1090) * 100.0 / 1090, c.Pct, 6);
    }

    [Fact]
    public void Change_uses_the_real_gap_when_history_is_shorter_than_the_window()
    {
        var c = KvkDossierMath.Change(Line(10, 1000, 10), 30)!.Value;
        Assert.Equal(9, c.Days);
    }

    [Fact]
    public void Change_needs_two_points_and_a_positive_base()
    {
        Assert.Null(KvkDossierMath.Change([new Point(Today, 5)], 30));
        Assert.Null(KvkDossierMath.Change([new Point(Today.AddDays(-1), 0), new Point(Today, 5)], 30));
        Assert.Null(KvkDossierMath.Change([new Point(Today.AddDays(-1), null), new Point(Today, 5)], 30));
    }

    [Theory]
    [InlineData(10, 20, GrowthCall.TheyFaster)]
    [InlineData(20, 10, GrowthCall.WeFaster)]
    [InlineData(10, 10, GrowthCall.Similar)]
    public void Growth_calls_who_grows_faster(long usStep, long themStep, GrowthCall expected)
    {
        var g = KvkDossierMath.Growth(Line(31, 1000, usStep), Line(31, 1000, themStep), 30, 1.0, 7);
        Assert.Equal(expected, g.Call);
        Assert.Equal(30, g.Days);
        Assert.Equal(Today, g.AsOf);
    }

    [Fact]
    public void A_gap_within_the_similar_points_is_a_similar_pace()
    {
        // Us +30%, them +31%: one point apart, inside a 1.5 point band.
        var us = new List<Point> { new(Today.AddDays(-30), 100), new(Today, 130) };
        var them = new List<Point> { new(Today.AddDays(-30), 100), new(Today, 131) };
        for (var i = 1; i < 8; i++)
        {
            us.Add(new Point(Today.AddDays(-i), 120));
            them.Add(new Point(Today.AddDays(-i), 120));
        }

        Assert.Equal(GrowthCall.Similar, KvkDossierMath.Growth(us, them, 30, 1.5, 7).Call);
        Assert.Equal(GrowthCall.TheyFaster, KvkDossierMath.Growth(us, them, 30, 0.5, 7).Call);
    }

    [Fact]
    public void Too_few_stored_days_is_unknown_with_the_count()
    {
        var g = KvkDossierMath.Growth(Line(5, 1000, 10), Line(31, 1000, 10), 30, 1.0, 7);
        Assert.Equal(GrowthCall.Unknown, g.Call);
        Assert.Equal(5, g.StoredDays);
        Assert.Equal(4, g.Days);
        Assert.NotNull(g.UsPct);
    }

    [Fact]
    public void Both_kingdoms_are_measured_over_the_same_interval()
    {
        // Us: 31 days, steady +10 a day. Them: only the last 7 days, +6% over them. Over the shared 6 days we grew 60 on 1240 (about 4.8%),
        // so they are faster, though our 30-day change (+30%) alone would look bigger.
        var us = Line(31, 1000, 10);
        var them = Enumerable.Range(0, 7).Select(i => new Point(Today.AddDays(i - 6), 1000 + 10L * i)).ToList();

        var g = KvkDossierMath.Growth(us, them, 30, 0.5, 5);

        Assert.Equal(6, g.Days);
        Assert.Equal(7, g.StoredDays);
        Assert.Equal((1300 - 1240) * 100.0 / 1240, g.UsPct!.Value, 6);
        Assert.Equal(6.0, g.ThemPct!.Value, 6);
        Assert.Equal(GrowthCall.TheyFaster, g.Call);
    }

    [Fact]
    public void Kingdoms_with_no_shared_days_are_unknown()
    {
        var us = Line(10, 1000, 10);
        var them = Enumerable.Range(0, 10).Select(i => new Point(Today.AddDays(-40 + i), 1000 + 10L * i)).ToList();

        var g = KvkDossierMath.Growth(us, them, 90, 1.0, 2);

        Assert.Equal(GrowthCall.Unknown, g.Call);
        Assert.Null(g.UsPct);
        Assert.Null(g.ThemPct);
    }

    [Fact]
    public void Alliances_take_the_top_rows_with_share_kills_rank_and_growth()
    {
        RankRowDto A(int rank, long aid, string tag, long score) =>
            new()
            {
                Rank = rank,
                Aid = aid,
                Abbr = tag,
                Name = tag + " name",
                Score = score,
                MemberCount = 90,
            };
        var power = new[] { A(2, 2, "BBB", 300), A(1, 1, "AAA", 500), A(3, 3, "CCC", 100) };
        var kills = new[] { A(1, 3, "CCC", 9), A(2, 1, "AAA", 8) };

        var rows = KvkDossierMath.Alliances(power, kills, 1000, 2, tag => tag == "AAA" ? 4.5 : null);

        Assert.Equal(["AAA", "BBB"], rows.Select(r => r.Tag));
        Assert.Equal(0.5, rows[0].Share);
        Assert.Equal(2, rows[0].KillsRank);
        Assert.Null(rows[1].KillsRank);
        Assert.Equal(4.5, rows[0].GrowthPct);
        Assert.Null(rows[1].GrowthPct);
    }

    [Fact]
    public void Concentration_is_top_n_over_the_kingdom_power()
    {
        var scores = Enumerable.Range(1, 100).Select(i => (long)i).ToList(); // 1..100, total 5050
        var shares = KvkDossierMath.Concentration(10_000, scores, [10, 50]);
        Assert.Equal(2, shares.Count);
        Assert.Equal((91 + 100) * 10 / 2 / 10_000.0, shares[0].Share, 6);
        Assert.Equal(10, shares[0].Top);
        Assert.Empty(KvkDossierMath.Concentration(null, scores, [10]));
        Assert.Empty(KvkDossierMath.Concentration(10_000, [], [10]));
    }

    [Fact]
    public void Spread_is_the_strongest_alliances_share()
    {
        Assert.Equal(0.6, KvkDossierMath.Spread(1000, [100, 300, 200, 50], 3)!.Value, 6);
        Assert.Null(KvkDossierMath.Spread(0, [100], 3));
    }

    [Fact]
    public void Town_centres_fill_divisions_highest_first_and_list_the_commonest_levels()
    {
        int?[] levels = [30, 30, 25, 25, 25, 22, 18, null, 0, 31];
        var (divisions, top, counted) = KvkDossierMath.TownCenters(levels, [20, 24, 29], 2);

        Assert.Equal(8, counted);
        Assert.Equal(["30+", "25–29", "21–24", "≤20"], divisions.Select(d => d.Label));
        Assert.Equal([3, 3, 1, 1], divisions.Select(d => d.Count));
        Assert.Equal([(25, 3), (30, 2)], top.Select(t => (t.Level, t.Count)));
    }

    [Fact]
    public void Town_centres_with_no_levels_have_no_divisions()
    {
        var (divisions, top, counted) = KvkDossierMath.TownCenters([null, null], [20, 24, 29], 6);
        Assert.Empty(divisions);
        Assert.Empty(top);
        Assert.Equal(0, counted);
    }

    [Fact]
    public void Shield_chips_follow_the_copy_age()
    {
        var limit = TimeSpan.FromMinutes(60);
        ShieldState S(ShieldKind k, int ageMinutes) =>
            new(k, k == ShieldKind.None ? null : Now.AddHours(3), Now.AddMinutes(-ageMinutes), limit);

        Assert.Equal(ShieldChip.Unknown, KvkDossierMath.ChipOf(null, Now));
        Assert.Equal(ShieldChip.Unknown, KvkDossierMath.ChipOf(new ShieldState(ShieldKind.None, null, null, limit), Now));
        Assert.Equal(ShieldChip.Active, KvkDossierMath.ChipOf(S(ShieldKind.Shield, 10), Now));
        Assert.Equal(ShieldChip.Maybe, KvkDossierMath.ChipOf(S(ShieldKind.Shield, 90), Now));
        Assert.Equal(ShieldChip.Burning, KvkDossierMath.ChipOf(S(ShieldKind.Burn, 10), Now));
        Assert.Equal(ShieldChip.None, KvkDossierMath.ChipOf(S(ShieldKind.None, 10), Now));
        Assert.Equal(ShieldChip.NoneOld, KvkDossierMath.ChipOf(S(ShieldKind.None, 90), Now));
    }
}

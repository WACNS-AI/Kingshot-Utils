using Kingshot_Utils.Features.History;
using Kingshot_Utils.Features.Insights;

namespace Kingshot_Utils.Tests.Insights;

public class InsightMathTests
{
    private static readonly DateOnly Today = new(2026, 12, 7);
    private static readonly TrendThresholds Player = new(4.0, 1.0, -2.0);
    private static readonly AnomalyRules Rules = new(10, 15, 500_000, 1_000_000, 3, 3);

    /// <summary>A daily series growing at <paramref name="pctPerWeek"/> compounded, ending today at <paramref name="end"/>.</summary>
    private static List<Point> Series(double pctPerWeek, int days, double end = 10_000_000)
    {
        var daily = Math.Pow(1 + pctPerWeek / 100, 1.0 / 7);
        return Enumerable.Range(0, days + 1).Select(i => new Point(Today.AddDays(-i), (long)Math.Round(end / Math.Pow(daily, i)))).OrderBy(p => p.Day).ToList();
    }

    private static TrendLabel Label(IReadOnlyList<Point> s, int window = 14)
    {
        var g = InsightMath.Growth(s, Today, window, 3)?.GrowthPctWeek;
        var prior = InsightMath.Growth(s, Today.AddDays(-window), window, 3)?.GrowthPctWeek;
        return InsightMath.Trend(g, prior, Player, InsightMath.HasEnoughHistory(s, 4, 7));
    }

    [Fact]
    public void Growth_over_seven_days_is_the_simple_percentage()
    {
        var s = new List<Point> { new(Today.AddDays(-7), 100), new(Today, 108) };
        var g = InsightMath.Growth(s, Today, 7, 3)!;
        Assert.Equal(7, g.GapDays);
        Assert.Equal(8.0, g.GrowthPctWeek!.Value, 6);
        Assert.Equal(8, g.Delta);
    }

    [Fact]
    public void Growth_uses_the_real_gap_so_windows_compare_per_week()
    {
        // 14 days apart, +21% in total = 10% a week compounded.
        var s = new List<Point> { new(Today.AddDays(-14), 100), new(Today, 121) };
        Assert.Equal(10.0, InsightMath.Growth(s, Today, 14, 3)!.GrowthPctWeek!.Value, 6);
        // A baseline three days older than asked for (inside the tolerance) is a 17-day gap.
        var tolerant = new List<Point> { new(Today.AddDays(-17), 100), new(Today, 100) };
        Assert.Equal(17, InsightMath.Growth(tolerant, Today, 14, 3)!.GapDays);
    }

    [Fact]
    public void Growth_is_unavailable_without_a_positive_baseline_or_a_second_day()
    {
        Assert.Null(InsightMath.Growth([new(Today, 100)], Today, 7, 3));
        Assert.Null(InsightMath.Growth([new(Today.AddDays(-7), 0), new(Today, 5)], Today, 7, 3)!.GrowthPctWeek);
        Assert.Null(InsightMath.Growth([new(Today.AddDays(-7), null), new(Today, 5)], Today, 7, 3));
    }

    [Fact]
    public void Eight_percent_a_week_surges_minus_three_drops()
    {
        Assert.Equal(TrendLabel.Surging, Label(Series(8, 28)));
        Assert.Equal(TrendLabel.Dropping, Label(Series(-3, 28)));
        Assert.Equal(TrendLabel.Growing, Label(Series(2, 28)));
        Assert.Equal(TrendLabel.Flat, Label(Series(0.2, 28)));
    }

    [Fact]
    public void Growth_of_two_percent_that_slows_to_a_fifth_stalls()
    {
        // days 28..14 ago at +2% a week, the last 14 days at +0.2% a week
        var recent = Series(0.2, 14, 10_000_000);
        var startOfRecent = recent[0].Value!.Value;
        var older = Series(2, 14, startOfRecent).Select(p => new Point(p.Day.AddDays(-14), p.Value)).Where(p => p.Day < recent[0].Day);
        var s = older.Concat(recent).OrderBy(p => p.Day).ToList();
        Assert.Equal(TrendLabel.Stalling, Label(s));
    }

    [Fact]
    public void Too_few_points_or_too_short_a_span_is_unknown()
    {
        var three = new List<Point> { new(Today.AddDays(-20), 100), new(Today.AddDays(-10), 110), new(Today, 150) };
        Assert.Equal(TrendLabel.Unknown, Label(three));
        var shortSpan = Enumerable.Range(0, 5).Select(i => new Point(Today.AddDays(-i), 100 + i)).ToList();
        Assert.False(InsightMath.HasEnoughHistory(shortSpan, 4, 7));
        Assert.True(InsightMath.HasEnoughHistory(Series(1, 10), 4, 7));
    }

    [Theory]
    [InlineData(0.6, 0, 0.5, RelLabel.Faster)]
    [InlineData(-0.5, 0, 0.5, RelLabel.Slower)]
    [InlineData(0.4, 0, 0.5, RelLabel.Inline)]
    public void Relative_wording_follows_the_margin(double g, double median, double margin, RelLabel expected)
    {
        var r = InsightMath.Relative(7, g, median, margin);
        Assert.Equal(expected, r.Label);
        Assert.Equal(g - median, r.RelPoints, 9);
    }

    [Fact]
    public void Percentile_from_quantiles_is_the_interpolated_position()
    {
        var q = Enumerable.Range(0, 101).Select(i => i * 1_000_000.0).ToArray();
        Assert.Equal(25.5, InsightMath.PercentileFromQuantiles(q, 25_500_000), 9);
        Assert.Equal(0, InsightMath.PercentileFromQuantiles(q, -5));
        Assert.Equal(100, InsightMath.PercentileFromQuantiles(q, 500_000_000));
        // a plateau (q30..q60 all 30) resolves to the top of it
        var flat = Enumerable.Range(0, 101).Select(i => i < 30 ? i : i <= 60 ? 30.0 : i - 30.0).ToArray();
        Assert.Equal(60, InsightMath.PercentileFromQuantiles(flat, 30));
    }

    [Theory]
    [InlineData(96.0, 4)]
    [InlineData(99.9, 1)]
    [InlineData(100, 1)]
    [InlineData(25.5, 75)]
    public void Top_percent_rounds_up_and_is_never_zero(double pct, int top) => Assert.Equal(top, InsightMath.TopPercent(pct));

    [Fact]
    public void Board_rank_is_a_mid_rank_percentile()
    {
        Assert.Equal(95.5, InsightMath.PercentileFromRank(5, 100), 9);
    }

    [Fact]
    public void Quantiles_have_101_points_and_span_the_values()
    {
        var q = InsightMath.Quantiles(Enumerable.Range(1, 11).Select(i => (double)i).ToList());
        Assert.Equal(101, q.Length);
        Assert.Equal(1, q[0]);
        Assert.Equal(6, q[50]);
        Assert.Equal(11, q[100]);
        Assert.Empty(InsightMath.Quantiles([]));
    }

    private static List<Point> Straight(double at90, double perDay, int days) =>
        Enumerable.Range(0, days + 1).Select(i => new Point(Today.AddDays(-i), (long)(at90 - perDay * i))).OrderBy(p => p.Day).ToList();

    [Fact]
    public void A_at_90_plus_2_a_day_passes_b_at_100_plus_1_a_day_in_10_days()
    {
        var a = Straight(90, 2, 28);
        var b = Straight(100, 1, 28);
        Assert.Equal(10, InsightMath.DaysToPass(a, b, Today, 14, 3, 60));
    }

    [Fact]
    public void Equal_slopes_a_pass_already_made_or_a_far_target_give_no_projection()
    {
        Assert.Null(InsightMath.DaysToPass(Straight(90, 1, 28), Straight(100, 1, 28), Today, 14, 3, 60));
        Assert.Null(InsightMath.DaysToPass(Straight(100, 2, 28), Straight(90, 1, 28), Today, 14, 3, 60));
        Assert.Null(InsightMath.DaysToPass(Straight(90, 2, 28), Straight(100, 1, 28), Today, 14, 3, 5));
    }

    [Fact]
    public void A_pace_that_does_not_hold_in_both_half_windows_is_not_projected()
    {
        // a overall faster than b, but in the last week a stood still
        var b = Straight(100, 0.5, 28);
        Assert.NotNull(InsightMath.DaysToPass(Straight(90, 2, 28), b, Today, 14, 3, 60));
        var standing = Straight(90, 2, 28);
        var stillAt = standing.First(p => p.Day == Today.AddDays(-7)).Value;
        var a = standing.Select(p => p.Day > Today.AddDays(-7) ? new Point(p.Day, stillAt) : p).ToList();
        Assert.Null(InsightMath.DaysToPass(a, b, Today, 14, 3, 60));
    }

    [Fact]
    public void Days_to_value_uses_the_series_own_pace()
    {
        Assert.Equal(5, InsightMath.DaysToValue(Straight(25, 1, 28), 30, Today, 14, 3, 60));
        Assert.Null(InsightMath.DaysToValue(Straight(25, 0, 28), 30, Today, 14, 3, 60));
    }

    [Fact]
    public void A_12_percent_drop_of_two_million_is_flagged_but_12_percent_of_300000_is_not()
    {
        Assert.Equal(AnomalyKind.Drop, InsightMath.IsAnomalyPair(16_666_667, 14_666_667, 1, Rules));
        Assert.Equal(AnomalyKind.None, InsightMath.IsAnomalyPair(2_500_000, 2_200_000, 1, Rules));
    }

    [Fact]
    public void A_jump_needs_both_the_percentage_and_the_size_and_a_small_gap()
    {
        Assert.Equal(AnomalyKind.Jump, InsightMath.IsAnomalyPair(10_000_000, 11_600_000, 1, Rules));
        Assert.Equal(AnomalyKind.None, InsightMath.IsAnomalyPair(2_000_000, 2_400_000, 1, Rules)); // +20% but only 400k
        Assert.Equal(AnomalyKind.None, InsightMath.IsAnomalyPair(10_000_000, 11_600_000, 4, Rules)); // gap too wide
        Assert.Equal(AnomalyKind.None, InsightMath.IsAnomalyPair(0, 11_600_000, 1, Rules));
    }

    [Fact]
    public void Find_anomalies_lists_newest_first_and_applies_the_robust_z_with_enough_history()
    {
        var points = Enumerable.Range(0, 12).Select(i => new Point(Today.AddDays(-20 + i), 10_000_000L + i * 100_000)).ToList();
        // a normal step of +100k each day, then a -12% drop
        points.Add(new Point(Today.AddDays(-8), 9_000_000));
        var hits = InsightMath.FindAnomalies(points, Rules);
        var hit = Assert.Single(hits);
        Assert.Equal(AnomalyKind.Drop, hit.Kind);
        Assert.Equal(Today.AddDays(-8), hit.Day);
        Assert.True(hit.Pct < -10);

        // Large daily swings make the same step ordinary: with 11 earlier changes the z-score rejects it.
        long[] steps = [2_000_000, -1_800_000, 1_500_000, -2_200_000, 1_000_000, -1_200_000, 2_100_000, -1_900_000, 1_400_000, -1_600_000, 100_000];
        var noisy = new List<Point> { new(Today.AddDays(-20), 20_000_000) };
        foreach (var step in steps)
            noisy.Add(new Point(noisy[^1].Day.AddDays(1), noisy[^1].Value + step));
        noisy.Add(new Point(noisy[^1].Day.AddDays(1), (long)(noisy[^1].Value!.Value * 0.88)));
        var dropDay = noisy[^1].Day;
        Assert.DoesNotContain(InsightMath.FindAnomalies(noisy, Rules), h => h.Day == dropDay);
    }

    [Fact]
    public void Without_enough_history_the_percentage_rule_alone_applies()
    {
        var points = new List<Point> { new(Today.AddDays(-2), 10_000_000), new(Today.AddDays(-1), 8_000_000) };
        Assert.Single(InsightMath.FindAnomalies(points, Rules));
    }

    [Fact]
    public void Robust_z_is_median_over_scaled_mad_and_handles_a_flat_history()
    {
        double[] earlier = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10];
        Assert.Equal(5.5, InsightMath.Median(earlier));
        Assert.Equal(2.5, InsightMath.Mad(earlier));
        Assert.Equal((20 - 5.5) / (1.4826 * 2.5), InsightMath.RobustZ(20, earlier)!.Value, 9);
        Assert.True(double.IsPositiveInfinity(InsightMath.RobustZ(5, [0, 0, 0, 0])!.Value));
        Assert.Equal(0, InsightMath.RobustZ(0, [0, 0, 0, 0]));
        Assert.Null(InsightMath.RobustZ(1, []));
    }

    [Fact]
    public void An_alliance_swing_needs_the_membership_to_move_with_the_power()
    {
        Assert.True(InsightMath.IsAllianceSwing(100, 85, 100, 80, 8, 1, 3));
        Assert.False(InsightMath.IsAllianceSwing(100, 85, 100, 99, 8, 1, 3));
        Assert.False(InsightMath.IsAllianceSwing(100, 95, 100, 80, 8, 1, 3));
    }

    [Fact]
    public void Kvk_helpers()
    {
        Assert.Equal(2, InsightMath.Lead(3, 1));
        Assert.Equal(0, InsightMath.PointsToWin(500, 100));
        Assert.Equal(401, InsightMath.PointsToWin(100, 500));
        Assert.Null(InsightMath.PaceProjection(300, 0.1, 0.15));
        Assert.Equal(1000, InsightMath.PaceProjection(300, 0.3, 0.15));
    }

    [Fact]
    public void Compare_picks_the_winner_per_row_and_calls_a_close_fight_even()
    {
        CompareSide A(string name, double power, double top20, double active) =>
            new(name, new Dictionary<string, double?> { ["power"] = power, ["kills"] = null }, top20, active);
        var even = InsightMath.Compare([A("A", 100, 1000, 50), A("B", 90, 960, 40)], 5);
        Assert.Equal("Insight.Compare.Even", even.Verdict!.TextKey);
        Assert.Equal(0, even.Rows.Single(r => r.Metric == "power").WinnerIndex);
        Assert.Null(even.Rows.Single(r => r.Metric == "kills").WinnerIndex);

        var favoured = InsightMath.Compare([A("A", 100, 1000, 50), A("B", 90, 800, 40)], 5);
        Assert.Equal("Insight.Compare.Favoured", favoured.Verdict!.TextKey);
        Assert.Equal("A", favoured.Verdict.Args["name"]);

        Assert.Empty(InsightMath.Compare([A("A", 1, 1, 1)], 5).Rows);
    }

    [Fact]
    public void The_verdict_factory_sorts_by_priority_then_id_and_caps()
    {
        var list = new[]
        {
            VerdictFactory.Create("b", VerdictSeverity.Good, "k", priority: 50),
            VerdictFactory.Create("a", VerdictSeverity.Good, "k", priority: 50),
            VerdictFactory.Create("z", VerdictSeverity.Bad, "k", priority: 90),
            VerdictFactory.Create("y", VerdictSeverity.Neutral, "k", priority: 10),
        };
        Assert.Equal(["z", "a", "b"], VerdictFactory.Top(list, 3).Select(v => v.Id));
        Assert.Empty(VerdictFactory.Create("x", VerdictSeverity.Good, "k").Args);
    }
}

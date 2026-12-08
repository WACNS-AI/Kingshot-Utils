using Kingshot_Utils.Features.History;
using Kingshot_Utils.Features.Intel.Charts;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Tests.Intel;

public class ChartTests
{
    private static readonly DateOnly Start = new(2026, 9, 1);
    private static ChartOptions Opts(int max = 120, bool indexed = false) => new(max, 4, 3, indexed);

    private static List<Point> Days(int n, Func<int, long?> value) => Enumerable.Range(0, n).Select(i => new Point(Start.AddDays(i), value(i))).ToList();

    private static ChartPlot? One(List<Point> pts, int max = 120, IReadOnlyList<ChartMarker>? markers = null) =>
        ChartBuilder.Build([new ChartSeries("Power", pts)], markers ?? [], Opts(max));

    private static IEnumerable<string> Coords(ChartLine l) => l.Polylines.SelectMany(p => p.Split(' '));

    [Fact]
    public void Fewer_than_the_minimum_points_is_no_chart()
    {
        Assert.Null(One(Days(3, i => 100 + i)));
        Assert.Null(One(Days(10, _ => null)));
        Assert.NotNull(One(Days(4, i => 100 + i)));
    }

    [Fact]
    public void A_series_under_the_limit_is_drawn_whole_and_ordered_left_to_right_low_to_bottom()
    {
        var plot = One(Days(30, i => 1000 + i * 10))!;
        var pts = Coords(plot.Lines[0]).Select(c => c.Split(',')).Select(a => (x: double.Parse(a[0], System.Globalization.CultureInfo.InvariantCulture), y: double.Parse(a[1], System.Globalization.CultureInfo.InvariantCulture))).ToList();
        Assert.Equal(30, pts.Count);
        Assert.Equal(ChartBuilder.Left, pts[0].x);
        Assert.Equal(ChartBuilder.Right, pts[^1].x);
        Assert.Equal(ChartBuilder.Bottom, pts[0].y);
        Assert.Equal(ChartBuilder.Top, pts[^1].y);
        Assert.Equal(1000, plot.Min);
        Assert.Equal(1290, plot.Max);
        Assert.Equal(29.0, plot.Lines[0].ChangePct!.Value, 0);
    }

    [Fact]
    public void A_long_series_is_reduced_but_keeps_every_bucket_minimum_and_maximum()
    {
        // 300 days, a single crash on day 150: the lowest value must survive the reduction.
        var plot = One(Days(300, i => i == 150 ? 10 : 1000 + (i % 5)), max: 60)!;
        Assert.InRange(plot.Rows.Count, 4, 61);
        Assert.Equal(10, plot.Min);
        Assert.Contains(plot.Rows, r => r.Values[0] == 10);
        Assert.Equal(Start.AddDays(299), plot.LastDay);
        Assert.Contains(plot.Rows, r => r.Day == plot.LastDay);
    }

    [Fact]
    public void Three_hundred_points_draw_at_most_the_limit()
    {
        var plot = One(Days(300, i => 1000 + (i * 37 % 91)), max: 120)!;
        Assert.True(plot.Rows.Count <= 120, plot.Rows.Count.ToString());
        Assert.True(plot.Rows.Count > 30);
    }

    [Fact]
    public void A_marker_day_is_always_kept_and_gets_a_dot()
    {
        var marker = new ChartMarker(Start.AddDays(111), "Moved", "#e1");
        var plot = One(Days(300, i => 1000 + (i * 37 % 91)), max: 60, markers: [marker])!;
        Assert.Contains(plot.Rows, r => r.Day == marker.Day);
        var dot = Assert.Single(plot.Dots);
        Assert.Equal("#e1", dot.Href);
    }

    [Fact]
    public void A_missing_day_breaks_the_line_and_a_long_gap_is_reported()
    {
        var plot = One(Days(20, i => i is >= 8 and < 13 ? null : 1000 + i))!;
        Assert.Equal(2, plot.Lines[0].Polylines.Count);
        Assert.Equal(5, plot.MaxGapDays);
        Assert.True(plot.Broken(3));
        Assert.False(plot.Broken(5));
    }

    [Fact]
    public void A_run_of_one_point_is_still_drawn()
    {
        var plot = One(Days(10, i => i == 5 ? 1500 : i is 4 or 6 ? null : 1000 + i))!;
        Assert.All(plot.Lines[0].Polylines, p => Assert.Contains(' ', p));
    }

    [Fact]
    public void A_flat_series_is_a_level_line_in_the_middle()
    {
        var plot = One(Days(10, _ => 500))!;
        Assert.All(Coords(plot.Lines[0]), c => Assert.EndsWith("," + ((ChartBuilder.Top + ChartBuilder.Bottom) / 2).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture), c));
        Assert.Equal(0, plot.Lines[0].ChangePct!.Value);
    }

    [Fact]
    public void Compare_indexes_every_line_to_100_on_the_first_common_day()
    {
        var a = new ChartSeries("A", Days(30, i => 1000 + i * 10));
        var b = new ChartSeries("B", Days(30, i => i < 5 ? null : 200 + (i - 5) * 4)); // starts on day 5
        var plot = ChartBuilder.Build([a, b], [], Opts(indexed: true))!;
        Assert.True(plot.Indexed);
        Assert.Equal(Start.AddDays(5), plot.FirstDay);
        Assert.Equal(100, plot.Rows[0].Values[0]!.Value, 1);
        Assert.Equal(100, plot.Rows[0].Values[1]!.Value, 1);
        Assert.Equal(2, plot.Lines.Count);
        Assert.NotEqual(plot.Lines[0].Series, plot.Lines[1].Series);
    }

    [Fact]
    public void Compare_with_no_common_day_is_no_chart()
    {
        var a = new ChartSeries("A", Days(10, i => i < 5 ? 100 + i : null));
        var b = new ChartSeries("B", Days(10, i => i < 5 ? null : 100 + i));
        Assert.Null(ChartBuilder.Build([a, b], [], Opts(indexed: true)));
    }

    [Fact]
    public void Days_a_series_skips_break_the_line_and_count_as_a_gap()
    {
        var pts = new[] { 0, 1, 9, 10, 11 }.Select(i => new Point(Start.AddDays(i), 1000 + i)).ToList();
        var plot = ChartBuilder.Build([new ChartSeries("Power", pts)], [], new ChartOptions(120, 4, 3, false))!;
        Assert.Equal(2, plot.Lines[0].Polylines.Count);
        Assert.Equal(7, plot.MaxGapDays);
    }

    [Fact]
    public void The_table_has_every_lines_real_value_whichever_days_the_reduction_kept()
    {
        var a = new ChartSeries("A", Days(300, i => 1000 + (i * 37 % 91)));
        var b = new ChartSeries("B", Days(300, i => 5000 + (i * 53 % 97)));
        var plot = ChartBuilder.Build([a, b], [], new ChartOptions(60, 4, 3, false))!;
        Assert.All(plot.Rows, r => Assert.All(r.Values, v => Assert.NotNull(v)));
    }

    [Fact]
    public void A_thin_line_cannot_erase_a_valid_compare()
    {
        var a = new ChartSeries("A", Days(30, i => 1000 + i));
        var b = new ChartSeries("B", Days(30, i => 2000 + i));
        var thin = new ChartSeries("C", Days(30, i => i == 29 ? 500 : null));
        var plot = ChartBuilder.Build([a, b, thin], [], Opts(indexed: true))!;
        Assert.Equal(2, plot.Lines.Count);
        Assert.Equal(Start, plot.FirstDay);
    }

    [Fact]
    public void At_most_six_lines_are_drawn()
    {
        var many = Enumerable.Range(1, 8).Select(n => new ChartSeries("S" + n, Days(10, i => 100 * n + i))).ToList();
        Assert.Equal(6, ChartBuilder.Build(many, [], Opts())!.Lines.Count);
    }

    [Fact]
    public void Ranges_are_limited_to_retention_and_the_default_falls_back()
    {
        var offered = ChartRanges.Offered([365, 7, 30, 90, 30], 90);
        Assert.Equal([7, 30, 90], offered);
        Assert.Equal([7, 30, 90, 365], ChartRanges.Offered([7, 30, 90, 365], 0));
        Assert.Equal([60], ChartRanges.Offered([90, 365], 60));
        Assert.Equal(30, ChartRanges.Pick(offered, 30, 90));
        Assert.Equal(90, ChartRanges.Pick(offered, 5000, 90));
        Assert.Equal(90, ChartRanges.Pick(offered, null, 90));
        Assert.Equal(30, ChartRanges.Pick([7, 30], null, 90));
        Assert.Equal(7, ChartRanges.Pick([7, 30], null, 3));
    }

    [Fact]
    public void The_svg_is_an_accessible_image_with_the_draw_hook_and_encodes_its_text()
    {
        var plot = One(Days(30, i => 1000 + i), markers: [new ChartMarker(Start.AddDays(10), "a<b", "#x")])!;
        var svg = ChartSvg.Render(plot, new ChartSvgText("Power \"up\" <5%", "1K", "2K", d => d.ToString("yyyy-MM-dd")));
        Assert.Contains("role=\"img\"", svg);
        Assert.Contains("data-reveal=\"draw\"", svg);
        Assert.Contains("data-reveal-line", svg);
        Assert.Contains("aria-label=\"Power &quot;up&quot; &lt;5%\"", svg);
        Assert.Contains("<title>a&lt;b</title>", svg);
        Assert.Contains("2026-09-01", svg);
        Assert.DoesNotContain("<script", svg);
        Assert.DoesNotContain("class=\"k-ichart-end\"", svg); // one line: no end label
    }

    [Fact]
    public void Several_lines_name_themselves_at_their_end()
    {
        var plot = ChartBuilder.Build([new ChartSeries("Ann [AAA]", Days(10, i => 100 + i)), new ChartSeries("Bo [BBB]", Days(10, i => 200 + i))], [], Opts())!;
        var svg = ChartSvg.Render(plot, new ChartSvgText("x", "0", "1", d => ""));
        Assert.Contains(">Ann [AAA]</text>", svg);
        Assert.Contains(">Bo [BBB]</text>", svg);
    }

    [Fact]
    public void The_settings_are_in_the_catalog_with_the_spec_defaults()
    {
        var s = new Insights.TestSettings();
        Assert.Equal([7, 30, 90, 365], s.Current(ChartSettings.RangesDays));
        Assert.Equal(90, s.Current(ChartSettings.DefaultRangeDays));
        Assert.Equal(120, s.Current(ChartSettings.MaxPoints));
        Assert.True(s.Current(ChartSettings.ShowMarkers));
        foreach (var key in new[] { "chart.ranges_days", "chart.default_range_days", "chart.max_points", "chart.show_markers" })
            Assert.Equal(ChartSettings.Group, SettingsCatalog.Find(key).Group);
        Assert.Equal(120, ChartSettings.Options(s, 4, 3).MaxPoints);
    }
}

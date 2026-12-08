using System.Globalization;
using System.Text;
using Kingshot_Utils.Features.History;

namespace Kingshot_Utils.Features.Intel.Charts;

/// <summary>One line of a chart: its label (a player's name, a metric) and its days.</summary>
public sealed record ChartSeries(string Label, IReadOnlyList<Point> Points);

/// <summary>A day worth marking on the line (a rename, a move, a big power change). <see cref="Href"/> opens its feed row.</summary>
public sealed record ChartMarker(DateOnly Day, string Label, string? Href);

/// <param name="MaxPoints">Usable points drawn per line before bucketing (<c>chart.max_points</c>).</param>
/// <param name="MinPoints">Usable points a line needs to be drawn (<c>insights.min_points</c> for a metric tab).</param>
/// <param name="GapNoteDays">A run of missing days longer than this earns a note (<c>insights.anomaly_max_gap_days</c>).</param>
/// <param name="Indexed">Every line is shown as 100 on the first day all of them have a value (compare).</param>
public sealed record ChartOptions(int MaxPoints, int MinPoints, int GapNoteDays, bool Indexed);

/// <summary>A line ready to draw: <see cref="Polylines"/> are the <c>points</c> attributes (one per unbroken run), <see cref="ChangePct"/> the move from first to last.</summary>
public sealed record ChartLine(int Series, string Label, IReadOnlyList<string> Polylines, double First, double Last, double? ChangePct, double EndX, double EndY);

public sealed record ChartDot(double X, double Y, int Series, string Label, string? Href);

/// <summary>One day of the data table: a value per line, null where the line has none that day.</summary>
public sealed record ChartRow(DateOnly Day, IReadOnlyList<double?> Values);

/// <summary>Everything the partial needs to draw one chart; nothing in it is HTML.</summary>
public sealed record ChartPlot(
    IReadOnlyList<ChartLine> Lines,
    IReadOnlyList<ChartDot> Dots,
    IReadOnlyList<ChartRow> Rows,
    double Min,
    double Max,
    DateOnly FirstDay,
    DateOnly MidDay,
    DateOnly LastDay,
    int MaxGapDays,
    bool Indexed
)
{
    public int Days => LastDay.DayNumber - FirstDay.DayNumber;
    public bool Broken(int gapNoteDays) => MaxGapDays > gapNoteDays;
}

/// <summary>
/// Works out a chart on the server (spec S4 §4.2): the reduction of long series, the scale and the polylines, in a fixed viewBox so the
/// svg needs no script. A null value breaks the line, like <see cref="TrendPath"/>. Pure: no clock, no settings.
/// </summary>
public static class ChartBuilder
{
    public const double Width = 320;
    public const double Height = 140;
    public const double Left = 44;
    public const double Right = 316;
    public const double Top = 16;
    public const double Bottom = 112;

    private sealed record Pt(int Idx, DateOnly Day, double Value);

    private sealed record Cell(DateOnly Day, double? Value);

    /// <summary>Null when no line has <see cref="ChartOptions.MinPoints"/> usable points (at least 2): the page shows its empty state.</summary>
    public static ChartPlot? Build(IReadOnlyList<ChartSeries> series, IReadOnlyList<ChartMarker> markers, ChartOptions options)
    {
        var min = Math.Max(2, options.MinPoints);
        var markerDays = markers.Select(m => m.Day).ToHashSet();

        // Normalise: sorted, one value per day (the last wins), and a null cell for every calendar day the series skips, so a missing
        // snapshot breaks the line and shows as a gap just like an explicit null.
        var all = series.Select(s => Fill(s.Points.GroupBy(p => p.Day).Select(g => new Cell(g.Key, g.Last().Value)).OrderBy(p => p.Day).ToList())).ToList();

        // Only lines that can be drawn take part (and at most six), so one thin line cannot move the compare origin.
        var eligible = Enumerable.Range(0, all.Count).Where(i => all[i].Count(c => c.Value is not null) >= min).Take(6).ToHashSet();
        for (var i = 0; i < all.Count; i++)
            if (!eligible.Contains(i))
                all[i] = [];
        if (options.Indexed && !Index(all))
            return null;

        var kept = new List<(int Series, string Label, List<Pt> Pts)>();
        for (var i = 0; i < series.Count && kept.Count < 6; i++)
        {
            var usable = new List<Pt>();
            for (var k = 0; k < all[i].Count; k++)
                if (all[i][k].Value is { } v)
                    usable.Add(new Pt(k, all[i][k].Day, v));
            if (usable.Count < min)
                continue;
            kept.Add((i + 1, series[i].Label, usable));
        }

        if (kept.Count == 0)
            return null;

        var drawn = new List<(int Series, string Label, List<Pt> Reduced, List<Pt> Usable)>();
        var maxGap = 0;
        foreach (var k in kept)
        {
            for (var j = 1; j < k.Pts.Count; j++)
                if (k.Pts[j].Idx - k.Pts[j - 1].Idx > 1)
                    maxGap = Math.Max(maxGap, k.Pts[j].Day.DayNumber - k.Pts[j - 1].Day.DayNumber - 1);
            drawn.Add((k.Series, k.Label, Reduce(k.Pts, options.MaxPoints, markerDays), k.Pts));
        }

        var d0 = drawn.Min(d => d.Reduced[0].Day.DayNumber);
        var d1 = drawn.Max(d => d.Reduced[^1].Day.DayNumber);
        var span = Math.Max(1, d1 - d0);
        var lo = drawn.Min(d => d.Reduced.Min(p => p.Value));
        var hi = drawn.Max(d => d.Reduced.Max(p => p.Value));
        var range = hi - lo;

        double X(DateOnly day) => Round(Left + (day.DayNumber - d0) * (Right - Left) / span);
        double Y(double v) => Round(range <= 0 ? (Top + Bottom) / 2 : Bottom - (v - lo) * (Bottom - Top) / range);

        // The table carries the real value of every line on every drawn day, whichever days the reduction kept for each line.
        var source = drawn.Select(d => d.Usable.ToDictionary(p => p.Day, p => p.Value)).ToList();
        var lines = new List<ChartLine>();
        var dots = new List<ChartDot>();
        var byDay = new SortedDictionary<DateOnly, double?[]>();
        for (var n = 0; n < drawn.Count; n++)
        {
            var d = drawn[n];
            var runs = new List<string>();
            var sb = new StringBuilder();
            Pt? prev = null;
            foreach (var p in d.Reduced)
            {
                if (prev is not null && d.Usable.Count > 0 && NullsBetween(all[d.Series - 1], prev.Idx, p.Idx))
                    Flush(runs, sb);
                if (sb.Length > 0)
                    sb.Append(' ');
                sb.Append(Fmt(X(p.Day))).Append(',').Append(Fmt(Y(p.Value)));
                prev = p;
                byDay.TryAdd(p.Day, new double?[drawn.Count]);
            }

            Flush(runs, sb);
            var first = d.Usable[0].Value;
            var last = d.Usable[^1].Value;
            lines.Add(new ChartLine(d.Series, d.Label, runs, first, last, first == 0 ? null : (last - first) / Math.Abs(first) * 100, X(d.Reduced[^1].Day), Y(d.Reduced[^1].Value)));
            foreach (var m in markers)
                if (d.Reduced.FirstOrDefault(p => p.Day == m.Day) is { } hit)
                    dots.Add(new ChartDot(X(hit.Day), Y(hit.Value), d.Series, m.Label, m.Href));
        }

        var mid = DateOnly.FromDayNumber(d0 + span / 2);
        return new ChartPlot(
            lines,
            dots,
            byDay.Select(kv => new ChartRow(kv.Key, kv.Value.Select((_, n) => source[n].TryGetValue(kv.Key, out var v) ? v : (double?)null).ToList())).ToList(),
            lo,
            hi,
            DateOnly.FromDayNumber(d0),
            mid,
            DateOnly.FromDayNumber(d1),
            maxGap,
            options.Indexed
        );
    }

    /// <summary>
    /// Long series are bucketed by day: each bucket keeps its lowest value, its highest and its last, so a crash is never smoothed away;
    /// a marker day is always kept. A series at or under <paramref name="maxPoints"/> is returned whole.
    /// </summary>
    private static List<Pt> Reduce(List<Pt> pts, int maxPoints, IReadOnlySet<DateOnly> markerDays)
    {
        if (pts.Count <= maxPoints)
            return pts;
        var marked = pts.Count(p => markerDays.Contains(p.Day));
        var buckets = Math.Max(1, (maxPoints - marked) / 3);
        var first = pts[0].Day.DayNumber;
        var span = pts[^1].Day.DayNumber - first + 1;
        var keep = new HashSet<int>();
        foreach (var group in pts.GroupBy(p => (int)((long)(p.Day.DayNumber - first) * buckets / span)))
        {
            var g = group.ToList();
            keep.Add(g.MinBy(p => p.Value)!.Idx);
            keep.Add(g.MaxBy(p => p.Value)!.Idx);
            keep.Add(g[^1].Idx);
        }

        foreach (var p in pts.Where(p => markerDays.Contains(p.Day)))
            keep.Add(p.Idx);
        keep.Add(pts[0].Idx);
        return pts.Where(p => keep.Contains(p.Idx)).ToList();
    }

    /// <summary>Compare: every line becomes 100 on the first day all lines have a value. False when they share none.</summary>
    private static bool Index(List<List<Cell>> all)
    {
        var sets = all.Where(s => s.Any(p => p.Value is > 0)).Select(s => s.Where(p => p.Value is > 0).Select(p => p.Day).ToHashSet()).ToList();
        if (sets.Count < 2)
            return false;
        var common = sets.Skip(1).Aggregate(new HashSet<DateOnly>(sets[0]), (a, b) => { a.IntersectWith(b); return a; });
        if (common.Count == 0)
            return false;
        var origin = common.Min();
        for (var i = 0; i < all.Count; i++)
        {
            var baseValue = all[i].FirstOrDefault(p => p.Day == origin)?.Value;
            if (baseValue is not > 0)
            {
                all[i] = [];
                continue;
            }

            all[i] = all[i].Where(p => p.Day >= origin).Select(p => new Cell(p.Day, p.Value is { } v ? Math.Round(v * 100.0 / baseValue.Value, 2, MidpointRounding.AwayFromZero) : null)).ToList();
        }

        return true;
    }

    private static List<Cell> Fill(List<Cell> cells)
    {
        if (cells.Count < 2)
            return cells;
        var filled = new List<Cell>();
        foreach (var c in cells)
        {
            if (filled.Count > 0)
                for (var d = filled[^1].Day.AddDays(1); d < c.Day; d = d.AddDays(1))
                    filled.Add(new Cell(d, null));
            filled.Add(c);
        }

        return filled;
    }

    private static bool NullsBetween(List<Cell> all, int from, int to)
    {
        for (var i = from + 1; i < to; i++)
            if (all[i].Value is null)
                return true;
        return false;
    }

    private static void Flush(List<string> runs, StringBuilder sb)
    {
        if (sb.Length == 0)
            return;
        var s = sb.ToString();
        // A single point would draw nothing: give it a short flat stroke so it stays visible.
        runs.Add(s.Contains(' ') ? s : s + " " + s);
        sb.Clear();
    }

    private static double Round(double n) => Math.Round(n, 1, MidpointRounding.AwayFromZero);

    private static string Fmt(double n) => n.ToString("0.#", CultureInfo.InvariantCulture);
}

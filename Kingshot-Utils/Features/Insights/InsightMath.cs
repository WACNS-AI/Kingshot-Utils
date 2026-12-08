using Kingshot_Utils.Features.History;

namespace Kingshot_Utils.Features.Insights;

/// <summary>
/// The formulas of spec S2 §5, pure and free of settings: every threshold is an argument. A missing value is "not available"
/// (null), never 0. Series are <see cref="Point"/> lists; "today" is passed in (the UTC date), never read from the clock.
/// </summary>
public static class InsightMath
{
    // ---- §5.1 inputs -------------------------------------------------------------------------------------------------

    /// <summary>The newest non-null point on or before <paramref name="asOf"/>, no older than <paramref name="toleranceDays"/> before it.</summary>
    public static Point? Latest(IReadOnlyList<Point> series, DateOnly asOf, int toleranceDays) =>
        series.Where(p => p.Value is not null && p.Day <= asOf && p.Day >= asOf.AddDays(-toleranceDays)).MaxBy(p => p.Day);

    /// <summary>The quality gate: at least <paramref name="minPoints"/> usable points spanning at least <paramref name="minSpanDays"/> days.</summary>
    public static bool HasEnoughHistory(IReadOnlyList<Point> series, int minPoints, int minSpanDays)
    {
        var usable = series.Where(p => p.Value is not null).ToList();
        return usable.Count >= minPoints && usable.Count > 0 && usable.Max(p => p.Day).DayNumber - usable.Min(p => p.Day).DayNumber >= minSpanDays;
    }

    // ---- §5.2 growth -------------------------------------------------------------------------------------------------

    /// <summary>
    /// Latest point against the baseline point of a <paramref name="windowDays"/> window as of <paramref name="asOf"/>.
    /// <c>growth = ((cur / base) ^ (7 / gap) - 1) x 100</c> with the real gap, so every window compares per week; null when
    /// <c>base</c> is not above 0. Null result when either point is missing or they are the same day.
    /// </summary>
    public static GrowthResult? Growth(IReadOnlyList<Point> series, DateOnly asOf, int windowDays, int toleranceDays)
    {
        var cur = Latest(series, asOf, toleranceDays);
        var baseline = HistoryMath.Baseline(series, asOf, windowDays, toleranceDays);
        if (cur is null || baseline is null || cur.Day <= baseline.Day)
            return null;
        var gap = cur.Day.DayNumber - baseline.Day.DayNumber;
        double? pct = baseline.Value > 0 && cur.Value >= 0 ? (Math.Pow(cur.Value!.Value / (double)baseline.Value!.Value, 7.0 / gap) - 1) * 100 : null;
        return new GrowthResult(cur.Value!.Value, baseline.Value!.Value, cur.Day, baseline.Day, gap, pct);
    }

    // ---- §5.3 trend label --------------------------------------------------------------------------------------------

    /// <summary>First match wins: Dropping, Surging, Stalling (was growing, no longer), Growing, Flat; Unknown when the gate failed or <paramref name="g"/> is missing.</summary>
    public static TrendLabel Trend(double? g, double? gPrior, TrendThresholds t, bool enoughHistory)
    {
        if (!enoughHistory || g is not { } now)
            return TrendLabel.Unknown;
        if (now <= t.Drop)
            return TrendLabel.Dropping;
        if (now >= t.Surge)
            return TrendLabel.Surging;
        if (gPrior is { } prior && prior >= t.Grow && now < t.Grow && now > t.Drop)
            return TrendLabel.Stalling;
        return now >= t.Grow ? TrendLabel.Growing : TrendLabel.Flat;
    }

    /// <summary><c>rel = g - median</c>, worded by the margin: Faster at +margin or more, Slower at -margin or less, else Inline.</summary>
    public static KingdomRelative Relative(int windowDays, double g, double median, double marginPoints)
    {
        var rel = g - median;
        var label = rel >= marginPoints ? RelLabel.Faster : rel <= -marginPoints ? RelLabel.Slower : RelLabel.Inline;
        return new KingdomRelative(windowDays, g, median, rel, label);
    }

    // ---- §5.4 percentile ---------------------------------------------------------------------------------------------

    /// <summary>101 values q0..q100 (linear interpolation between the sorted values), for the baseline job. Empty input gives an empty list.</summary>
    public static double[] Quantiles(IReadOnlyList<double> values)
    {
        if (values.Count == 0)
            return [];
        var sorted = values.Order().ToArray();
        return Enumerable.Range(0, 101).Select(i => Percentile(sorted, i)).ToArray();
    }

    /// <summary>The p-th percentile (0..100) of an ascending array, linearly interpolated (type 7).</summary>
    public static double Percentile(double[] sorted, double p)
    {
        if (sorted.Length == 0)
            return double.NaN;
        var rank = Math.Clamp(p, 0, 100) / 100 * (sorted.Length - 1);
        var lo = (int)Math.Floor(rank);
        var hi = (int)Math.Ceiling(rank);
        return sorted[lo] + (sorted[hi] - sorted[lo]) * (rank - lo);
    }

    /// <summary>Median of a list; null when empty.</summary>
    public static double? Median(IReadOnlyList<double> values) => values.Count == 0 ? null : Percentile(values.Order().ToArray(), 50);

    /// <summary>
    /// Where <paramref name="value"/> sits in a 101-number quantile array: 0 at or below q0, 100 at or above q100, linear between.
    /// With a run of equal quantiles the highest matching step is used (a value on a plateau is at the top of it).
    /// </summary>
    public static double PercentileFromQuantiles(IReadOnlyList<double> q, double value)
    {
        if (q.Count < 2)
            return double.NaN;
        var last = q.Count - 1;
        if (value <= q[0])
            return 0;
        if (value >= q[last])
            return 100;
        var i = 0;
        while (i < last && q[i + 1] <= value)
            i++;
        var span = q[i + 1] - q[i];
        return span <= 0 ? i : i + (value - q[i]) / span;
    }

    /// <summary>The board basis: mid-rank percentile of rank <paramref name="rank"/> among <paramref name="total"/> players.</summary>
    public static double PercentileFromRank(int rank, long total) => 100 * (1 - (rank - 0.5) / total);

    /// <summary>"Top X%": <c>max(1, ceil(100 - pct))</c>.</summary>
    public static int TopPercent(double pct) => Math.Max(1, (int)Math.Ceiling(100 - pct));

    // ---- §5.5 projection ---------------------------------------------------------------------------------------------

    /// <summary>Linear pace per day over the window: (cur - base) / gap. Null when the growth can't be measured.</summary>
    public static double? Slope(IReadOnlyList<Point> series, DateOnly asOf, int windowDays, int toleranceDays)
    {
        var g = Growth(series, asOf, windowDays, toleranceDays);
        return g is null ? null : (double)g.Delta / g.GapDays;
    }

    /// <summary>
    /// Days until <paramref name="a"/> passes <paramref name="b"/> at the current pace, or null. Needs a below b, a faster than b over the
    /// window and over both of its halves, and a result in (0, <paramref name="maxDays"/>]; the result is rounded up.
    /// </summary>
    public static int? DaysToPass(IReadOnlyList<Point> a, IReadOnlyList<Point> b, DateOnly asOf, int windowDays, int toleranceDays, int maxDays)
    {
        var aNow = Latest(a, asOf, toleranceDays)?.Value;
        var bNow = Latest(b, asOf, toleranceDays)?.Value;
        if (aNow is not { } av || bNow is not { } bv || av >= bv)
            return null;
        var half = Math.Max(1, windowDays / 2);
        foreach (var (start, w) in new[] { (asOf, windowDays), (asOf, half), (asOf.AddDays(-half), half) })
        {
            var sa = Slope(a, start, w, toleranceDays);
            var sb = Slope(b, start, w, toleranceDays);
            if (sa is not { } x || sb is not { } y || x <= y)
                return null;
        }

        var slopeA = Slope(a, asOf, windowDays, toleranceDays)!.Value;
        var slopeB = Slope(b, asOf, windowDays, toleranceDays)!.Value;
        var t = (bv - av) / (slopeA - slopeB);
        return t is > 0 && t <= maxDays ? (int)Math.Ceiling(t) : null;
    }

    /// <summary>Days until the series reaches <paramref name="target"/> at its own pace (for "reaches TC 30"); same checks, one series.</summary>
    public static int? DaysToValue(IReadOnlyList<Point> series, long target, DateOnly asOf, int windowDays, int toleranceDays, int maxDays)
    {
        var cur = Latest(series, asOf, toleranceDays)?.Value;
        var slope = Slope(series, asOf, windowDays, toleranceDays);
        if (cur is not { } c || slope is not { } s || s <= 0 || c >= target)
            return null;
        var t = (target - c) / s;
        return t is > 0 && t <= maxDays ? (int)Math.Ceiling(t) : null;
    }

    // ---- §5.6 anomalies ----------------------------------------------------------------------------------------------

    /// <summary>
    /// The pair test, public so S4's change detection applies the same rule: the gap, percentage and absolute-size checks for one pair of
    /// consecutive points. The robust z check needs the whole series and stays inside <see cref="FindAnomalies"/>.
    /// </summary>
    public static AnomalyKind IsAnomalyPair(long prev, long cur, int gapDays, AnomalyRules rules)
    {
        if (gapDays < 1 || gapDays > rules.MaxGapDays || prev <= 0)
            return AnomalyKind.None;
        var pct = (cur - prev) / (double)prev * 100;
        var abs = Math.Abs(cur - prev);
        if (pct <= -rules.DropPercent && abs >= rules.MinPower)
            return AnomalyKind.Drop;
        if (pct >= rules.JumpPercent && abs >= rules.MinPowerJump)
            return AnomalyKind.Jump;
        return AnomalyKind.None;
    }

    /// <summary>Earlier daily changes needed before the robust z-score applies; with fewer, the percentage rule alone decides.</summary>
    public const int RobustZMinChanges = 10;

    /// <summary>Median absolute deviation, unscaled. Null when empty.</summary>
    public static double? Mad(IReadOnlyList<double> values)
    {
        if (Median(values) is not { } m)
            return null;
        return Median(values.Select(v => Math.Abs(v - m)).ToList());
    }

    /// <summary>
    /// <c>z = (delta - median) / (1.4826 x MAD)</c> over <paramref name="earlier"/>. With a MAD of 0 any delta off the median is infinitely
    /// unusual (and one on it is not). Null when there is nothing to compare with.
    /// </summary>
    public static double? RobustZ(double delta, IReadOnlyList<double> earlier)
    {
        if (Median(earlier) is not { } median || Mad(earlier) is not { } mad)
            return null;
        if (mad <= 0)
            return delta == median ? 0 : double.PositiveInfinity * Math.Sign(delta - median);
        return (delta - median) / (1.4826 * mad);
    }

    /// <summary>
    /// Every flagged pair of consecutive usable points, newest first. A pair passes <see cref="IsAnomalyPair"/>, and when at least
    /// <see cref="RobustZMinChanges"/> earlier changes exist also <c>|z| &gt;= rules.MinZ</c>.
    /// </summary>
    public static IReadOnlyList<AnomalyHit> FindAnomalies(IReadOnlyList<Point> series, AnomalyRules rules)
    {
        var points = series.Where(p => p.Value is not null).OrderBy(p => p.Day).ToList();
        var hits = new List<AnomalyHit>();
        var deltas = new List<double>();
        for (var i = 1; i < points.Count; i++)
        {
            var prev = points[i - 1];
            var cur = points[i];
            var gap = cur.Day.DayNumber - prev.Day.DayNumber;
            var delta = cur.Value!.Value - prev.Value!.Value;
            var kind = IsAnomalyPair(prev.Value.Value, cur.Value.Value, gap, rules);
            if (kind != AnomalyKind.None && deltas.Count >= RobustZMinChanges)
            {
                var z = RobustZ(delta, deltas);
                if (z is null || Math.Abs(z.Value) < rules.MinZ)
                    kind = AnomalyKind.None;
            }

            if (kind != AnomalyKind.None)
                hits.Add(new AnomalyHit(kind, cur.Day, prev.Day, delta / (double)prev.Value.Value * 100, delta));
            deltas.Add(delta);
        }

        hits.Reverse();
        return hits;
    }

    /// <summary>An alliance swing: power moved by at least <paramref name="percent"/> while the member count moved by at least 10% the same step.</summary>
    public static bool IsAllianceSwing(long prevPower, long curPower, int? prevMembers, int? curMembers, double percent, int gapDays, int maxGapDays)
    {
        if (gapDays < 1 || gapDays > maxGapDays || prevPower <= 0 || prevMembers is not > 0 || curMembers is null)
            return false;
        var pct = Math.Abs(curPower - prevPower) / (double)prevPower * 100;
        var members = Math.Abs(curMembers.Value - prevMembers.Value) / (double)prevMembers.Value;
        return pct >= percent && members >= 0.10;
    }

    // ---- §5.8 KvK helpers (S5 builds the sentences) ------------------------------------------------------------------

    /// <summary>"We lead 3-1": the home lead, negative when behind.</summary>
    public static int Lead(int homeWins, int oppWins) => homeWins - oppWins;

    /// <summary>The points the home side still needs to pass the opponent: <c>max(0, opp - home + 1)</c>.</summary>
    public static long PointsToWin(long home, long opp) => Math.Max(0, opp - home + 1);

    /// <summary><c>score / elapsedFraction</c>, only once <paramref name="elapsedFraction"/> reaches <paramref name="minElapsedFraction"/>; always experimental.</summary>
    public static double? PaceProjection(double score, double elapsedFraction, double minElapsedFraction) =>
        elapsedFraction > 0 && elapsedFraction >= minElapsedFraction ? score / elapsedFraction : null;

    // ---- §5.9 compare ------------------------------------------------------------------------------------------------

    /// <summary>
    /// Two to six sides with the same metrics: per row the winner (highest value; null on a tie or when fewer than two sides have it) and the
    /// lead over the runner-up. For two sides with a top-20 power, "Even fight" when the larger is within <paramref name="evenPercent"/> of the
    /// smaller, else "favoured" for the stronger side when it is not behind on active members.
    /// </summary>
    public static CompareInsight Compare(IReadOnlyList<CompareSide> sides, double evenPercent)
    {
        if (sides.Count is < 2 or > 6)
            return new CompareInsight([], null);
        var metrics = sides.SelectMany(s => s.Metrics.Keys).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        var rows = new List<CompareRow>();
        foreach (var metric in metrics)
        {
            var values = sides.Select((s, i) => (i, v: s.Metrics.GetValueOrDefault(metric))).Where(x => x.v is not null).OrderByDescending(x => x.v).ToList();
            if (values.Count < 2 || values[0].v == values[1].v)
                rows.Add(new CompareRow(metric, null, values.Count < 2 ? null : 0));
            else
                rows.Add(new CompareRow(metric, values[0].i, values[0].v - values[1].v));
        }

        Verdict? verdict = null;
        if (sides.Count == 2 && sides[0].Top20Power is { } p0 && sides[1].Top20Power is { } p1 && Math.Min(p0, p1) > 0)
        {
            var strong = p0 >= p1 ? 0 : 1;
            var larger = Math.Max(p0, p1);
            var smaller = Math.Min(p0, p1);
            if ((larger - smaller) / smaller * 100 <= evenPercent)
                verdict = VerdictFactory.Create("compare", VerdictSeverity.Neutral, "Insight.Compare.Even", priority: 80);
            else if (sides[strong].ActiveMembers is not { } a || sides[1 - strong].ActiveMembers is not { } b || a >= b)
                verdict = VerdictFactory.Create(
                    "compare",
                    VerdictSeverity.Neutral,
                    "Insight.Compare.Favoured",
                    new Dictionary<string, object?> { ["name"] = sides[strong].Name },
                    80
                );
        }

        return new CompareInsight(rows, verdict);
    }
}

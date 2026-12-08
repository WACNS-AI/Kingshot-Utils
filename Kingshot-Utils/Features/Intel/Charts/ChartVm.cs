namespace Kingshot_Utils.Features.Intel.Charts;

/// <summary>A metric tab (Power, Kills, TC). A <see cref="Disabled"/> tab has too little history: no link, and a tooltip says so.</summary>
public sealed record ChartTabVm(string Label, string Href, bool Active, bool Disabled);

/// <summary>A range chip ("90 days"). Plain link, so the chart works without script.</summary>
public sealed record ChartRangeVm(int Days, string Href, bool Active);

/// <summary>
/// The model of <c>Intel/_Chart</c>. <see cref="Plot"/> null (too little history) shows the empty state with its next step
/// (<see cref="EmptyHref"/> and <see cref="EmptyLabel"/>). <see cref="Subject"/> names what the chart plots for the screen-reader summary
/// ("Power"); an indexed chart names each line instead. <see cref="Days"/> is the range the chart was asked for; a run of missing days over <see cref="GapNoteDays"/> earns a note.
/// </summary>
public sealed record IntelChartVm(
    string Id,
    string Title,
    string Subject,
    ChartPlot? Plot,
    int Days,
    int GapNoteDays,
    IReadOnlyList<ChartTabVm> Metrics,
    IReadOnlyList<ChartRangeVm> Ranges,
    string EmptyHref,
    string EmptyLabel
);

/// <summary>Which range chips a chart offers and which is open.</summary>
public static class ChartRanges
{
    /// <summary>
    /// The configured days, ascending and without repeats, limited to what the snapshots keep (a chip beyond retention is hidden;
    /// <paramref name="retentionDays"/> 0 keeps everything). Never empty: when nothing fits, the retention itself is the one chip.
    /// </summary>
    public static IReadOnlyList<int> Offered(IEnumerable<int> configured, int retentionDays)
    {
        var days = configured.Where(d => d > 0 && (retentionDays <= 0 || d <= retentionDays)).Distinct().Order().ToList();
        if (days.Count == 0)
            days.Add(retentionDays > 0 ? retentionDays : 90);
        return days;
    }

    /// <summary>The requested range if offered, else the default if offered, else the longest offered range under the default, else the shortest.</summary>
    public static int Pick(IReadOnlyList<int> offered, int? requested, int defaultDays)
    {
        if (requested is { } r && offered.Contains(r))
            return r;
        if (offered.Contains(defaultDays))
            return defaultDays;
        var under = offered.Where(d => d < defaultDays).ToList();
        return under.Count > 0 ? under.Max() : offered.Min();
    }
}

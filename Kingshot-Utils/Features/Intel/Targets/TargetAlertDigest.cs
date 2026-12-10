using Kingshot_Utils.Features.Intel.Changes;

namespace Kingshot_Utils.Features.Intel.Targets;

/// <summary>One line of the alerts panel: an alert, or the summary "and {n} more" that stands for roster alerts cut by the daily limit.</summary>
public sealed record AlertLine(TargetAlert Alert, int More = 0)
{
    public bool IsSummary => More > 0;
}

/// <summary>
/// Spec §6.3: roster alerts are capped at <c>targets.alert_roster_max_per_day</c> rows per alliance per day and the rest is summarised as
/// "and {n} more". Every roster alert is stored (so none is lost); the cap is applied here, when alerts are shown. Newest first in, newest first out.
/// </summary>
public static class TargetAlertDigest
{
    public static IReadOnlyList<AlertLine> Build(IReadOnlyList<TargetAlert> alerts, int rosterMaxPerDay)
    {
        var kept = new Dictionary<(long Target, DateOnly Day), int>();
        var cut = new Dictionary<(long Target, DateOnly Day), (int Count, TargetAlert Last)>();
        var lines = new List<AlertLine>(alerts.Count);
        var summaryAt = new Dictionary<(long Target, DateOnly Day), int>();
        foreach (var a in alerts)
        {
            if (a.AlertKind != TargetAlertKinds.Roster || a.Change is null)
            {
                lines.Add(new AlertLine(a));
                continue;
            }

            var key = (a.TargetId, a.Change.Day);
            kept.TryGetValue(key, out var n);
            if (n < Math.Max(1, rosterMaxPerDay))
            {
                kept[key] = n + 1;
                lines.Add(new AlertLine(a));
                summaryAt[key] = lines.Count; // a summary, if one is needed, goes right after the last kept row of the group
                continue;
            }

            cut[key] = cut.TryGetValue(key, out var c) ? (c.Count + 1, c.Last) : (1, a);
        }

        // Insert from the back so earlier positions stay valid.
        foreach (var (key, (count, last)) in cut.OrderByDescending(p => summaryAt[p.Key]))
            lines.Insert(summaryAt[key], new AlertLine(last, count));
        return lines;
    }

    /// <summary>
    /// The first <paramref name="rows"/> lines of a built digest. A summary that directly follows the last line kept comes with it (it belongs to that line's
    /// group, and dropping it would hide how many roster alerts were cut).
    /// </summary>
    public static IReadOnlyList<AlertLine> Limit(IReadOnlyList<AlertLine> lines, int rows)
    {
        if (lines.Count <= rows)
            return lines;
        var take = Math.Max(0, rows);
        if (take > 0 && lines[take].IsSummary)
            take++;
        return lines.Take(take).ToList();
    }
}

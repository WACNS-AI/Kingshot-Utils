namespace Kingshot_Utils.Features.History;

/// <summary>One value of a series on one snapshot day; null when the snapshot did not carry it.</summary>
public sealed record Point(DateOnly Day, long? Value);

/// <summary>A member who joined (true) or left (false) between two complete rosters.</summary>
public sealed record RosterChange(long Uid, bool Joined);

/// <summary>A name or tag that changed on <see cref="Day"/>.</summary>
public sealed record NameChange(DateOnly Day, string From, string To);

/// <summary>How a member looks on the quiet-members review list. These are signals from snapshots, not login times.</summary>
public enum QuietStatus
{
    RecentSignals,
    Quiet,
    NotEnoughData,
}

/// <param name="LastSignalDay">The last day any signal changed, or null when none changed in the stored history.</param>
public sealed record QuietResult(QuietStatus Status, DateOnly? LastSignalDay);

/// <summary>
/// Pure calculations over snapshot series. A missing baseline or value is "not available" (null), never 0.
/// </summary>
public static class HistoryMath
{
    /// <summary>
    /// The change over <paramref name="days"/>: the latest value on or before <paramref name="today"/> (no older than
    /// <paramref name="toleranceDays"/>) minus the baseline, the nearest value on or before <c>today - days</c> and no older
    /// than <c>today - days - toleranceDays</c>. Null when either is missing, so a gap never shows as a bogus change.
    /// </summary>
    public static long? Change(IReadOnlyList<Point> series, DateOnly today, int days, int toleranceDays = 3)
    {
        var current = Latest(series, today, today.AddDays(-toleranceDays));
        var baseline = Baseline(series, today, days, toleranceDays);
        if (current is null || baseline is null || current.Day <= baseline.Day)
            return null;
        return current.Value - baseline.Value;
    }

    /// <summary>The nearest non-null point on or before <c>today - days</c>, no older than <c>today - days - toleranceDays</c>.</summary>
    public static Point? Baseline(IReadOnlyList<Point> series, DateOnly today, int days, int toleranceDays = 3)
    {
        var at = today.AddDays(-days);
        return Latest(series, at, at.AddDays(-toleranceDays));
    }

    private static Point? Latest(IReadOnlyList<Point> series, DateOnly onOrBefore, DateOnly notBefore) =>
        series.Where(p => p.Value is not null && p.Day <= onOrBefore && p.Day >= notBefore).MaxBy(p => p.Day);

    /// <summary>Joined: only in <paramref name="after"/>; left: only in <paramref name="before"/>. Ordered by uid.</summary>
    public static IReadOnlyList<RosterChange> RosterDiff(IReadOnlySet<long> before, IReadOnlySet<long> after) =>
        before
            .Where(u => !after.Contains(u))
            .Select(u => new RosterChange(u, false))
            .Concat(after.Where(u => !before.Contains(u)).Select(u => new RosterChange(u, true)))
            .OrderBy(c => c.Uid)
            .ToList();

    /// <summary>
    /// True when the value did not move over the whole window: a baseline exists on or before <c>today - days</c> (within
    /// <paramref name="toleranceDays"/>), every non-null value after it up to <paramref name="today"/> equals it, and the
    /// last one is on or after <c>today - 1</c>.
    /// </summary>
    public static bool PossiblyInactive(IReadOnlyList<Point> series, DateOnly today, int days, int toleranceDays = 3)
    {
        var baseline = Baseline(series, today, days, toleranceDays);
        if (baseline is null)
            return false;
        var after = series.Where(p => p.Value is not null && p.Day > baseline.Day && p.Day <= today).ToList();
        if (after.Count == 0 || after.Max(p => p.Day) < today.AddDays(-1))
            return false;
        return after.All(p => p.Value == baseline.Value);
    }

    /// <summary>Each change between consecutive non-null names, oldest first.</summary>
    public static IReadOnlyList<NameChange> Renames(IReadOnlyList<(DateOnly Day, string? Name)> names)
    {
        var changes = new List<NameChange>();
        string? last = null;
        foreach (var (day, name) in names.OrderBy(n => n.Day))
        {
            if (string.IsNullOrEmpty(name))
                continue;
            if (last is not null && !string.Equals(last, name, StringComparison.Ordinal))
                changes.Add(new NameChange(day, last, name));
            last = name;
        }

        return changes;
    }

    /// <summary>
    /// Classifies a member from several signal series (power, kills, town centre level): not enough data unless the first
    /// series has a value on or before <c>today - days</c> (within <paramref name="toleranceDays"/>) and one on or after
    /// <c>today - 1</c>; otherwise recent signals when any series changed after that baseline day, else quiet.
    /// </summary>
    public static QuietResult Quietness(IReadOnlyList<IReadOnlyList<Point>> signals, DateOnly today, int days, int toleranceDays = 3)
    {
        var last = signals.Select(LastChange).Where(d => d is not null).Max();
        if (signals.Count == 0)
            return new QuietResult(QuietStatus.NotEnoughData, last);
        var main = signals[0];
        var baseline = Baseline(main, today, days, toleranceDays);
        var recent = main.Where(p => p.Value is not null && p.Day <= today).Select(p => (DateOnly?)p.Day).Max();
        if (baseline is null || recent is null || recent < today.AddDays(-1))
            return new QuietResult(QuietStatus.NotEnoughData, last);
        var moved = last is { } l && l > baseline.Day;
        return new QuietResult(moved ? QuietStatus.RecentSignals : QuietStatus.Quiet, last);
    }

    /// <summary>The last day a non-null value differs from the previous non-null value.</summary>
    private static DateOnly? LastChange(IReadOnlyList<Point> series)
    {
        DateOnly? changed = null;
        long? previous = null;
        foreach (var p in series.Where(p => p.Value is not null).OrderBy(p => p.Day))
        {
            if (previous is not null && p.Value != previous)
                changed = p.Day;
            previous = p.Value;
        }

        return changed;
    }
}

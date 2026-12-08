namespace Kingshot_Utils.Features.AdminSite;

/// <summary>A stored snooze: hidden until <c>UntilUtc</c> passes or the item's count grows above <c>CountAtSnooze</c>.</summary>
public sealed record QueueSnooze(string ItemKey, DateTime UntilUtc, int CountAtSnooze, string? SnoozedBy, DateTime CreatedUtc);

/// <summary>Every severity and snooze rule of the queue. Pure: sources gather the numbers, this decides. Thresholds come from settings.</summary>
public static class QueueRules
{
    /// <summary>Warn at any open claim; Bad when the oldest has waited longer than <paramref name="badHours"/>.</summary>
    public static QueueSeverity Claims(DateTime? oldestUtc, DateTime nowUtc, int badHours) =>
        OlderThan(oldestUtc, nowUtc, TimeSpan.FromHours(badHours)) ? QueueSeverity.Bad : QueueSeverity.Warn;

    /// <summary>Verification attempts waiting for a look: Info while the oldest has waited less than <paramref name="warnHours"/>, Warn from there, Bad at twice that.</summary>
    public static QueueSeverity Review(DateTime? oldestUtc, DateTime nowUtc, int warnHours) =>
        OlderThan(oldestUtc, nowUtc, TimeSpan.FromHours(warnHours * 2L)) ? QueueSeverity.Bad
        : OlderThan(oldestUtc, nowUtc, TimeSpan.FromHours(warnHours)) ? QueueSeverity.Warn
        : QueueSeverity.Info;

    /// <summary>Warn while waiting; Bad once the oldest request is older than the days the status page promises.</summary>
    public static QueueSeverity Removals(DateTime? oldestUtc, DateTime nowUtc, int targetDays) =>
        OlderThan(oldestUtc, nowUtc, TimeSpan.FromDays(targetDays)) ? QueueSeverity.Bad : QueueSeverity.Warn;

    /// <summary>
    /// A share of failed calls. Null when there are too few calls or the share is under the limit; Warn at or above the limit;
    /// Bad when every call failed (every source of that kind is failing).
    /// </summary>
    public static QueueSeverity? CallFailures(int total, int failed, int minCalls, int percent)
    {
        if (total < minCalls || total <= 0 || failed <= 0)
            return null;
        if (failed * 100L < (long)percent * total)
            return null;
        return failed >= total ? QueueSeverity.Bad : QueueSeverity.Warn;
    }

    /// <summary>The whole-number failed share (rounded down, 0 when there were no calls).</summary>
    public static int Percent(int failed, int total) => total <= 0 ? 0 : (int)(failed * 100L / total);

    /// <summary>Failed redeems in the window. Null under <paramref name="min"/>; Warn from there; Bad when the failed share reaches <paramref name="badPercent"/>.</summary>
    public static QueueSeverity? Redeem(int failed, int attempts, int min, int badPercent)
    {
        if (failed < min || failed <= 0)
            return null;
        return attempts > 0 && failed * 100L >= (long)badPercent * attempts ? QueueSeverity.Bad : QueueSeverity.Warn;
    }

    /// <summary>A gift code source counts when it is failing and has not read successfully for <paramref name="staleHours"/> (or never has).</summary>
    public static bool SourceIsStale(DateTime? lastOkUtc, DateTime nowUtc, int staleHours) =>
        lastOkUtc is null || nowUtc - lastOkUtc.Value >= TimeSpan.FromHours(staleHours);

    /// <summary>True while the snooze hides the item: the time has not passed and the count has not grown.</summary>
    public static bool IsSnoozed(QueueSnooze? snooze, NeedsYouItem item, DateTime nowUtc) =>
        snooze is not null && snooze.UntilUtc > nowUtc && item.Count <= snooze.CountAtSnooze;

    /// <summary>Bad first, then Warn, then Info; inside a level the oldest first (an item with no age last), then by key so the order is stable.</summary>
    public static IReadOnlyList<NeedsYouItem> Sort(IEnumerable<NeedsYouItem> items) =>
        items
            .OrderByDescending(i => i.Severity)
            .ThenBy(i => i.OldestUtc ?? DateTime.MaxValue)
            .ThenBy(i => i.Key, StringComparer.Ordinal)
            .ToList();

    /// <summary>A length of time as a unit and a whole number for the view: ("Minutes"|"Hours"|"Days", n). Under an hour is minutes, under two days is hours.</summary>
    public static (string Unit, int Value) Age(DateTime oldestUtc, DateTime nowUtc)
    {
        var span = nowUtc - oldestUtc;
        if (span < TimeSpan.FromHours(1))
            return ("Minutes", Math.Max(0, (int)span.TotalMinutes));
        if (span < TimeSpan.FromDays(2))
            return ("Hours", (int)span.TotalHours);
        return ("Days", (int)span.TotalDays);
    }

    private static bool OlderThan(DateTime? oldestUtc, DateTime nowUtc, TimeSpan limit) => oldestUtc is { } o && nowUtc - o > limit;
}

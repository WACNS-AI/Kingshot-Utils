using System.Globalization;

namespace Kingshot_Utils.Features.Kvk;

/// <summary>
/// Brings the day statuses of a KvK copy up to the clock. A stored, cached or saved copy keeps the statuses of its last read, so a day
/// it calls live or coming may have ended since, and a day it calls coming may have begun. Pure: the time is an argument.
/// </summary>
public static class KvkDaySettler
{
    /// <summary>The copy with each past-end day marked ended and each begun, not yet ended "soon" day marked live; the same instance when nothing changes.</summary>
    public static KvkVm Settle(KvkVm kvk, DateTimeOffset now)
    {
        var changed = false;
        var days = new List<KvkDayVm>(kvk.Days.Count);
        foreach (var d in kvk.Days)
        {
            var status = StatusAt(d, now);
            changed |= status != d.Status;
            days.Add(status == d.Status ? d : d with { Status = status });
        }

        return changed ? kvk with { Days = days } : kvk;
    }

    private static KvkDayStatus StatusAt(KvkDayVm d, DateTimeOffset now)
    {
        if (d.Status == KvkDayStatus.Ended)
            return d.Status;
        if (EndOf(d) is { } end && end <= now)
            return KvkDayStatus.Ended;
        if (d.Status == KvkDayStatus.Soon && Parse(d.BeginIso) is { } begin && begin <= now && EndOf(d) is not null)
            return KvkDayStatus.InProgress;
        return d.Status;
    }

    public static DateTimeOffset? EndOf(KvkDayVm day) => Parse(day.EndIso);

    private static DateTimeOffset? Parse(string? iso) =>
        iso is not null && DateTimeOffset.TryParse(iso, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var at) ? at : null;
}

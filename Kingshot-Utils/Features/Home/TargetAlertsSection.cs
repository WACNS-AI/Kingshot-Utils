using System.Globalization;
using Kingshot_Utils.Features.Intel.Changes;
using Kingshot_Utils.Features.Intel.Targets;
using Microsoft.Extensions.Localization;

namespace Kingshot_Utils.Features.Home;

/// <summary>
/// "Alerts from my targets" (S9 section 4.5). <see cref="Rows"/> are the finished rows of the shared <c>Intel/_ChangeRow</c>, newest first, at most
/// <c>home.alerts.max_rows</c> (one more when a roster summary follows the last row, as in My targets). <see cref="DividerAfter"/> is how many of them sit above the "since your last visit" divider (0: no divider), and
/// <see cref="NewCount"/> is every alert that arrived after the previous visit, also those beyond the rows shown. <see cref="Total"/> is all alerts in the window.
/// <see cref="Capped"/>: the read stopped at its cap, so <see cref="Total"/> (and a count that equals it) is "at least" and reads "{n}+".
/// </summary>
public sealed record HomeAlertsVm(
    bool Tracking,
    IReadOnlyList<ChangeRowVm> Rows,
    int NewCount,
    int DividerAfter,
    string? SinceText,
    int Total,
    int WindowDays,
    bool Capped = false
)
{
    public bool HasMore => Total > Rows.Count;

    /// <summary>A count as shown, in an LTR isolate so "100+" keeps its sign after the digits in Arabic: "{n}+" when the read was capped and the count may be larger.</summary>
    public string CountText(int count) => TargetAlertText.Ltr(count.ToString("N0", CultureInfo.InvariantCulture) + (Capped && count >= Total ? "+" : ""));
}

/// <summary>The pure part of the alerts section: which rows show, which are new and where the divider goes.</summary>
public static class TargetAlertsSection
{
    public static HomeAlertsVm Build(
        IStringLocalizer l,
        IReadOnlyList<TargetAlert> alerts,
        int rosterMaxPerDay,
        DateTimeOffset? previousVisit,
        DateTimeOffset now,
        int maxRows,
        int windowDays,
        bool tracking,
        bool capped = false
    )
    {
        var lines = TargetAlertDigest.Build(alerts, rosterMaxPerDay);
        // The same cut as the My targets panel: a roster summary that follows the last row kept comes with it.
        var shown = TargetAlertDigest.Limit(lines, Math.Max(1, maxRows)).ToList();
        // Nothing is new on a first visit, and nothing is new without a marker: the divider and the count chip then stay out.
        bool IsNew(AlertLine line) => previousVisit is { } p && line.Alert.CreatedUtc > p;
        var newCount = lines.Count(IsNew);
        var lastNew = shown.FindLastIndex(x => IsNew(x));
        var since = previousVisit is { } prev && lastNew >= 0 ? When(l, prev, now) : null;
        return new HomeAlertsVm(
            tracking,
            shown.Select(x => TargetAlertText.Row(l, x)).ToList(),
            newCount,
            lastNew + 1,
            since,
            lines.Count,
            windowDays,
            capped
        );
    }

    /// <summary>"yesterday 21:10 UTC", "Mon 21:10 UTC" (within the last six days) or "3 Dec" (older). The site does not know the member's zone, so the time says UTC.</summary>
    public static string When(IStringLocalizer l, DateTimeOffset previous, DateTimeOffset now)
    {
        var culture = CultureInfo.CurrentCulture;
        var at = previous.UtcDateTime;
        var days = (now.UtcDateTime.Date - at.Date).Days;
        var time = at.ToString("HH:mm", CultureInfo.InvariantCulture);
        if (days <= 0)
            return l["Home.Alerts.When", l["Home.Alerts.Today"].Value, time].Value;
        if (days == 1)
            return l["Home.Alerts.When", l["Home.Alerts.Yesterday"].Value, time].Value;
        if (days < 7)
            return l["Home.Alerts.When", culture.DateTimeFormat.GetAbbreviatedDayName(at.DayOfWeek), time].Value;
        return at.ToString("d MMM", culture);
    }

    /// <summary>Alerts older than the window are not asked for.</summary>
    public static DateTimeOffset Since(DateTimeOffset now, int windowDays) => now.AddDays(-Math.Max(1, windowDays));
}

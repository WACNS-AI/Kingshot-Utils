using System.Globalization;

namespace Kingshot_Utils.Features.Schedule;

/// <summary>How the schedule page writes things: the kind badge, the clock and the day heading. Plain functions, so the views hold no logic (Razor on this SDK misparses some code blocks).</summary>
public static class SchedulePageDisplay
{
    /// <summary>The resource key and badge tone of an item's kind.</summary>
    public static (string Key, string Tone) KindBadge(ScheduleItem item) =>
        item.Kind switch
        {
            ScheduleKind.KvkDay => ("Schedule.Kind.Kvk", "info"),
            ScheduleKind.BearHunt => ("Schedule.Kind.Bear", "win"),
            ScheduleKind.OwnerEvent when item.HuntId is not null => ("Schedule.Kind.Bear", "win"),
            ScheduleKind.OwnerEvent => ("Schedule.Kind.Alliance", "info"),
            ScheduleKind.DailyReset => ("Schedule.Kind.Reset", ""),
            _ => ("Schedule.Kind.Kingdom", ""),
        };

    /// <summary>The resource key of a chip: <c>Schedule.Chip.Kvk</c> for the token <c>kvk</c>.</summary>
    public static string ChipKey(string token) => "Schedule.Chip." + char.ToUpperInvariant(token[0]) + token[1..];

    /// <summary>True when the row shows the "From the game calendar" badge: the item is, or was merged with, a game-calendar event.</summary>
    public static bool FromGame(ScheduleItem item) => item.Kind == ScheduleKind.ApiEvent || item.AlsoFrom.Contains(ScheduleKind.ApiEvent);

    /// <summary>"20:00" in the zone. core.js rewrites the text into the browser's own zone, so this is what shows without a script.</summary>
    public static string Clock(DateTime utc, TimeZoneInfo zone) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone).ToString("HH:mm", CultureInfo.InvariantCulture);

    /// <summary>"17:00Z", the small UTC line under the local time.</summary>
    public static string UtcClock(DateTime utc) => utc.ToString("HH:mm", CultureInfo.InvariantCulture) + "Z";

    /// <summary>ISO-8601 UTC with the Z, for <c>datetime</c> attributes.</summary>
    public static string Iso(DateTime utc) => DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    /// <summary>"Wednesday 9 December" in the page's culture.</summary>
    public static string DayHeading(DateOnly day, CultureInfo culture) => day.ToString("dddd d MMMM", culture);

    /// <summary>The date line of the Now view: "Wed 9 Dec" in the viewer's zone.</summary>
    public static string ShortDay(DateTime utc, TimeZoneInfo zone, CultureInfo culture) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone).ToString("ddd d MMM", culture);

    /// <summary>The ids of the open chips, as the <c>kinds=</c> value the tabs and forms carry (null for "all").</summary>
    public static string? KindsParam(IEnumerable<ScheduleChipVm> chips)
    {
        var active = chips.Where(c => c.Active && c.Token != SchedulePageLogic.ChipAll).Select(c => c.Token).ToList();
        return active.Count == 0 ? null : string.Join(',', active);
    }
}

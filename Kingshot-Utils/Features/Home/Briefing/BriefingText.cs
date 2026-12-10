using System.Globalization;
using Kingshot_Utils.Features.Me;
using Kingshot_Utils.Localization;
using Microsoft.Extensions.Localization;

namespace Kingshot_Utils.Features.Home;

/// <summary>Small wording helpers the briefing shares: spans, clock times in the visitor's zone and in UTC, game numbers. Kept in C# so no Razor line starts with a comparison.</summary>
public static class BriefingText
{
    /// <summary>"now", "13 min", "5 h", "2 h 40 min", "3 d". The server's text; the countdown script updates it each minute on the page.</summary>
    public static string Relative(IStringLocalizer l, TimeSpan span)
    {
        var minutes = (int)Math.Ceiling(Math.Max(0, span.TotalMinutes));
        if (minutes < 1)
            return l["Home.Brief.Rel.Now"].Value;
        if (minutes < 60)
            return l["Home.Brief.Rel.Min", minutes].Value;
        if (minutes < 48 * 60)
        {
            var hours = minutes / 60;
            var rest = minutes % 60;
            return rest == 0 ? l["Home.Brief.Rel.Hour", hours].Value : l["Home.Brief.Rel.HourMin", hours, rest].Value;
        }

        return l["Home.Brief.Rel.Day", minutes / (24 * 60)].Value;
    }

    /// <summary>The zone of the visitor, UTC when it is not known to this machine.</summary>
    public static TimeZoneInfo Zone(string? id)
    {
        if (!string.IsNullOrEmpty(id) && TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zone))
            return zone;
        return TimeZoneInfo.Utc;
    }

    public static string Local(DateTimeOffset utc, MeContext me) =>
        TimeZoneInfo.ConvertTime(utc, Zone(me.TimeZoneId)).ToString("HH:mm", CultureInfo.InvariantCulture);

    public static string Utc(DateTimeOffset utc) => utc.UtcDateTime.ToString("HH:mm", CultureInfo.InvariantCulture);

    public static DateTimeOffset AsUtc(DateTime utc) => new(DateTime.SpecifyKind(utc, DateTimeKind.Utc));

    /// <summary>The compact game number ("2.1M"); exact below ten thousand.</summary>
    public static string Points(IStringLocalizer l, long value) =>
        NumberHtmlExtensions.CompactText(value, (key, number) => l[key, number].Value) ?? NumberHtmlExtensions.Exact(value);

    /// <summary>Wraps a name or code in first-strong isolate marks (U+2068 ... U+2069), the plain-text form of <c>bdi</c>, so a Latin name or a code keeps its order inside an Arabic sentence.</summary>
    public static string Isolate(string text) => "\u2068" + text + "\u2069";

    /// <summary>The visitor's greeting hour (0-23) in their zone.</summary>
    public static int LocalHour(DateTimeOffset now, MeContext me) => TimeZoneInfo.ConvertTime(now, Zone(me.TimeZoneId)).Hour;
}

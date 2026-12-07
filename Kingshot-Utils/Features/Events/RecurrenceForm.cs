using System.Globalization;
using Kingshot_Utils.Features.Schedule;
using Microsoft.Extensions.Localization;

namespace Kingshot_Utils.Features.Events;

/// <summary>Reads the recurrence block of the event-type form, checks it, and describes a rule in words.</summary>
public static class RecurrenceForm
{
    public static readonly IReadOnlyList<string> Kinds = ["none", "every_n_days", "weekly", "monthly"];

    /// <summary>How many starts the preview lists.</summary>
    public const int PreviewCount = 5;

    /// <summary>How far ahead the preview looks for them (a yearly-ish rule still shows).</summary>
    private const int PreviewYears = 5;

    public static string KindName(RecurrenceKind? kind) =>
        kind switch
        {
            RecurrenceKind.EveryNDays => "every_n_days",
            RecurrenceKind.Weekly => "weekly",
            RecurrenceKind.Monthly => "monthly",
            _ => "none",
        };

    /// <summary>The rule the form describes, or null for "never"; problems go to <paramref name="errors"/> as <c>Admin.EventTypes.Error.{code}</c> codes.</summary>
    public static Recurrence? Read(EventTypeForm f, List<string> errors)
    {
        var kind = f.RepeatKind?.Trim() switch
        {
            "every_n_days" => RecurrenceKind.EveryNDays,
            "weekly" => RecurrenceKind.Weekly,
            "monthly" => RecurrenceKind.Monthly,
            _ => (RecurrenceKind?)null,
        };
        if (kind is null)
            return null;

        var max = kind == RecurrenceKind.EveryNDays ? 90 : kind == RecurrenceKind.Weekly ? 52 : 12;
        var ok = true;
        if (f.RepeatEvery is not { } every || every < 1 || every > max)
        {
            errors.Add("Repeat");
            ok = false;
        }

        byte mask = 0;
        if (kind == RecurrenceKind.Weekly)
        {
            foreach (var d in f.RepeatDays.Where(d => d is >= 0 and <= 6).Distinct())
                mask |= Recurrence.Bit((DayOfWeek)d);
            if (mask == 0)
            {
                errors.Add("RepeatWeekdays");
                ok = false;
            }
        }

        int? dom = null;
        if (kind == RecurrenceKind.Monthly)
        {
            if (f.RepeatDayOfMonth is { } n and >= 0 and <= 28)
                dom = n;
            else
            {
                errors.Add("RepeatDay");
                ok = false;
            }
        }

        if (!TimeOnly.TryParseExact(f.RepeatTime?.Trim(), ["HH:mm", "HH:mm:ss"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
        {
            if (!errors.Contains("Repeat"))
                errors.Add("Repeat");
            ok = false;
        }

        var zone = string.IsNullOrWhiteSpace(f.RepeatZone) ? Recurrence.Utc : f.RepeatZone.Trim();
        if (!ScheduleZones.IsKnown(zone))
        {
            errors.Add("RepeatZone");
            ok = false;
        }

        if (!DateOnly.TryParseExact(f.RepeatStart?.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var start))
        {
            if (!errors.Contains("Repeat"))
                errors.Add("Repeat");
            ok = false;
        }

        DateOnly? end = null;
        if (!string.IsNullOrWhiteSpace(f.RepeatEnd))
        {
            if (!DateOnly.TryParseExact(f.RepeatEnd.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var e) || (ok && e < start))
            {
                errors.Add("RepeatEnd");
                ok = false;
            }
            else
                end = e;
        }

        return ok ? new Recurrence(kind.Value, f.RepeatEvery!.Value, mask, dom, time, zone, start, end) : null;
    }

    /// <summary>The next starts of a rule after <paramref name="nowUtc"/>.</summary>
    public static RecurrencePreview Preview(Recurrence rule, DateTime nowUtc, ILogger? logger = null) =>
        new(rule, rule.Occurrences(nowUtc, nowUtc.AddYears(PreviewYears), logger).Take(PreviewCount).ToList());

    /// <summary>"Repeats every week on Saturday at 20:00 (Asia/Riyadh)." in the visitor's language.</summary>
    public static string Summary(Recurrence r, IStringLocalizer l, CultureInfo culture)
    {
        var n = r.Every.ToString(culture);
        var time = r.LocalTime.ToString("HH:mm", CultureInfo.InvariantCulture);
        var one = r.Every == 1;
        switch (r.Kind)
        {
            case RecurrenceKind.EveryNDays:
                return one ? l["Admin.EventTypes.Recur.Sum.Days.Single", time, r.ZoneId].Value : l["Admin.EventTypes.Recur.Sum.Days", n, time, r.ZoneId].Value;
            case RecurrenceKind.Weekly:
                var days = string.Join(", ", r.Weekdays.Select(d => culture.DateTimeFormat.GetDayName(d)));
                return one
                    ? l["Admin.EventTypes.Recur.Sum.Week.Single", days, time, r.ZoneId].Value
                    : l["Admin.EventTypes.Recur.Sum.Week", n, days, time, r.ZoneId].Value;
            default:
                if (r.DayOfMonth is { } dom and > 0)
                {
                    var day = dom.ToString(culture);
                    return one
                        ? l["Admin.EventTypes.Recur.Sum.Month.Single", day, time, r.ZoneId].Value
                        : l["Admin.EventTypes.Recur.Sum.Month", n, day, time, r.ZoneId].Value;
                }

                return one
                    ? l["Admin.EventTypes.Recur.Sum.MonthLast.Single", time, r.ZoneId].Value
                    : l["Admin.EventTypes.Recur.Sum.MonthLast", n, time, r.ZoneId].Value;
        }
    }

    /// <summary>One preview line: the start in the rule's zone and in UTC.</summary>
    public static (string Local, string Utc) Line(Recurrence r, DateTime startUtc, CultureInfo culture)
    {
        var zone = Recurrence.ResolveZone(r.ZoneId);
        var local = TimeZoneInfo.ConvertTimeFromUtc(startUtc, zone);
        return (local.ToString("ddd d MMM, HH:mm", culture), startUtc.ToString("ddd d MMM, HH:mm", culture));
    }
}

using System.Collections.Concurrent;
using System.Globalization;

namespace Kingshot_Utils.Features.Schedule;

public enum RecurrenceKind
{
    EveryNDays,
    Weekly,
    Monthly,
}

/// <summary>
/// A repeat rule in a time zone. A start is a wall-clock time (<see cref="LocalTime"/>) on a local date that matches the rule, converted
/// with <see cref="ZoneId"/>, so "Saturday 20:00 Riyadh" stays at 20:00 there whatever the zone does to UTC.
/// <see cref="Every"/> is N days (<see cref="RecurrenceKind.EveryNDays"/>), N weeks (<see cref="RecurrenceKind.Weekly"/>, counted from the week of
/// <see cref="StartDate"/>) or N months (<see cref="RecurrenceKind.Monthly"/>, counted from the month of <see cref="StartDate"/>).
/// <see cref="DaysOfWeek"/> is a bit mask, Monday = bit 0. <see cref="DayOfMonth"/> is 1-28, or 0 for the last day.
/// </summary>
public sealed record Recurrence(
    RecurrenceKind Kind,
    int Every,
    byte DaysOfWeek,
    int? DayOfMonth,
    TimeOnly LocalTime,
    string ZoneId,
    DateOnly StartDate,
    DateOnly? EndDate
)
{
    public const string Utc = "UTC";

    /// <summary>Bit of a weekday in <see cref="DaysOfWeek"/>: Monday = bit 0 .. Sunday = bit 6.</summary>
    public static byte Bit(DayOfWeek day) => (byte)(1 << (((int)day + 6) % 7));

    /// <summary>The old shape: every <paramref name="everyDays"/> days at the UTC time of <paramref name="firstUtc"/>, starting then.</summary>
    public static Recurrence EveryDaysUtc(int everyDays, DateTime firstUtc) =>
        new(RecurrenceKind.EveryNDays, everyDays, 0, null, TimeOnly.FromDateTime(firstUtc), Utc, DateOnly.FromDateTime(firstUtc), null);

    /// <summary>Whether the rule is the old shape (every N days, UTC, no end), the only one the legacy columns can hold.</summary>
    public bool IsLegacyShape => Kind == RecurrenceKind.EveryNDays && EndDate is null && string.Equals(ZoneId, Utc, StringComparison.OrdinalIgnoreCase);

    /// <summary>The first start of the legacy shape, UTC.</summary>
    public DateTime FirstUtc => DateTime.SpecifyKind(StartDate.ToDateTime(LocalTime), DateTimeKind.Utc);

    private static readonly ConcurrentDictionary<string, byte> Warned = new(StringComparer.Ordinal);

    /// <summary>The zone, or UTC when the id is unknown (a zone that disappeared from the server must not break a page); the first time per id it is logged.</summary>
    public static TimeZoneInfo ResolveZone(string? zoneId, ILogger? logger = null)
    {
        if (!string.IsNullOrWhiteSpace(zoneId) && TimeZoneInfo.TryFindSystemTimeZoneById(zoneId.Trim(), out var zone))
            return zone;
        if (logger is not null && Warned.TryAdd(zoneId ?? "", 0))
            logger.LogWarning("Schedule time zone '{Zone}' is not known on this server; using UTC", zoneId);
        return TimeZoneInfo.Utc;
    }

    /// <summary>Every start in [<paramref name="fromUtc"/>, <paramref name="toUtc"/>) as a UTC instant, in order. Lazy: take what you need.</summary>
    public IEnumerable<DateTime> Occurrences(DateTime fromUtc, DateTime toUtc, ILogger? logger = null)
    {
        if (Every < 1 || toUtc <= fromUtc)
            yield break;
        if (Kind == RecurrenceKind.Weekly && (DaysOfWeek & 0b1111111) == 0)
            yield break;
        var zone = ResolveZone(ZoneId, logger);
        var from = DateTime.SpecifyKind(fromUtc, DateTimeKind.Utc);
        var to = DateTime.SpecifyKind(toUtc, DateTimeKind.Utc);

        // The local date of the window start, one day earlier to be safe at the edges (a zone is at most a day away from UTC).
        var firstLocal = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(from, zone)).AddDays(-1);
        var date = firstLocal < StartDate ? StartDate : firstLocal;
        var lastLocal = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(to, zone)).AddDays(1);
        var last = EndDate is { } end && end < lastLocal ? end : lastLocal;

        for (; date <= last; date = date.AddDays(1))
        {
            if (!Matches(date))
                continue;
            var instant = ToUtc(date.ToDateTime(LocalTime), zone);
            if (instant >= from && instant < to)
                yield return instant;
        }
    }

    private bool Matches(DateOnly d)
    {
        if (d < StartDate || (EndDate is { } end && d > end))
            return false;
        switch (Kind)
        {
            case RecurrenceKind.EveryNDays:
                return (d.DayNumber - StartDate.DayNumber) % Every == 0;
            case RecurrenceKind.Weekly:
                if ((DaysOfWeek & Bit(d.DayOfWeek)) == 0)
                    return false;
                return (MondayOf(d) - MondayOf(StartDate)) / 7 % Every == 0;
            case RecurrenceKind.Monthly:
                var months = (d.Year - StartDate.Year) * 12 + d.Month - StartDate.Month;
                if (months % Every != 0)
                    return false;
                var day = DayOfMonth is { } n and > 0 ? n : DateTime.DaysInMonth(d.Year, d.Month);
                return d.Day == Math.Min(day, DateTime.DaysInMonth(d.Year, d.Month));
            default:
                return false;
        }
    }

    private static int MondayOf(DateOnly d) => d.DayNumber - ((int)d.DayOfWeek + 6) % 7;

    /// <summary>
    /// A wall-clock time in a zone as a UTC instant. A time the zone skips (the clocks went forward) moves forward to the first valid minute;
    /// a time that happens twice (the clocks went back) is the first, earlier instant.
    /// </summary>
    public static DateTime ToUtc(DateTime local, TimeZoneInfo zone)
    {
        local = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        while (zone.IsInvalidTime(local))
            local = local.AddMinutes(1);
        var offset = zone.IsAmbiguousTime(local) ? zone.GetAmbiguousTimeOffsets(local).Max() : zone.GetUtcOffset(local);
        return DateTime.SpecifyKind(local - offset, DateTimeKind.Utc);
    }

    /// <summary>Weekdays in the mask, Monday first.</summary>
    public IEnumerable<DayOfWeek> Weekdays =>
        Enumerable.Range(0, 7).Where(i => (DaysOfWeek & (1 << i)) != 0).Select(i => (DayOfWeek)((i + 1) % 7));

    public override string ToString() =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"{Kind} every {Every} at {LocalTime:HH:mm} {ZoneId} from {StartDate:yyyy-MM-dd}"
        );
}

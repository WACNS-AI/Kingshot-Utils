using System.Globalization;
using Kingshot_Utils.Features.Schedule;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Events;

/// <summary>
/// One calendar line: an event that exists (it has a sign-up <see cref="Code"/>), or a start a repeat rule will create
/// later (<see cref="Code"/> null; the type's "next" link still works once it exists).
/// </summary>
public sealed record CalendarItem(long TypeId, string TypeSlug, string Name, DateTime StartsUtc, DateTime EndsUtc, string? Code, bool Open);

public sealed record GameCalendarVm(DateTime NowUtc, DateTime NextResetUtc, IReadOnlyList<CalendarItem> Items);

/// <summary>
/// The daily reset (UTC, time set in admin) and the coming owner events: created ones plus the owner's repeat rules. The list itself comes from
/// <see cref="IScheduleService"/> (owner events only, so what members see is unchanged); this class keeps the calendar's shape.
/// </summary>
public sealed class GameCalendarService(IScheduleService schedule, EventTypeStore types, ISiteSettingsService settings, TimeProvider time)
{
    /// <summary>The daily reset repeats every this many seconds (24 hours); the countdowns repeat by it too.</summary>
    public const int ResetPeriodSeconds = 86400;

    private static readonly HashSet<ScheduleKind> OwnerOnly = [ScheduleKind.OwnerEvent];

    public async Task<GameCalendarVm> GetAsync(CultureInfo culture, CancellationToken ct = default)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var s = await settings.GetAsync(ct);
        // The window is the owner's calendar-days setting; the schedule clamps it to schedule.window_days_max and cuts to schedule.max_items.
        var until = now.AddDays(Math.Max(1, s.EventCalendarDays));
        var byId = (await types.AllAsync(ct)).ToDictionary(t => t.Id);

        var result = await schedule.GetAsync(new ScheduleQuery(now, until, OwnerOnly), ct);
        var items = new List<CalendarItem>();
        foreach (var i in result.Items)
        {
            if (i.EventTypeId is not { } typeId || !byId.TryGetValue(typeId, out var t))
                continue;
            items.Add(new CalendarItem(t.Id, t.Slug, t.Name(culture), i.StartsUtc, i.EndsUtc ?? i.StartsUtc.AddMinutes(t.DurationMinutes), i.SignupCode, i.SignupOpen));
        }

        return new GameCalendarVm(now, NextReset(now, s.GameDailyResetUtc), items);
    }

    /// <summary>The next daily reset after <paramref name="now"/>; an unreadable time counts as 00:00.</summary>
    public static DateTime NextReset(DateTime now, string? resetUtc)
    {
        var at = ParseTimeOfDay(resetUtc) ?? TimeSpan.Zero;
        var today = DateTime.SpecifyKind(now.Date + at, DateTimeKind.Utc);
        return today > now ? today : today.AddSeconds(ResetPeriodSeconds);
    }

    /// <summary>"HH:mm" (00:00–23:59) as a time of day, or null.</summary>
    public static TimeSpan? ParseTimeOfDay(string? value) =>
        TimeSpan.TryParseExact(value?.Trim(), @"hh\:mm", CultureInfo.InvariantCulture, out var t) && t < TimeSpan.FromDays(1) ? t : null;
}

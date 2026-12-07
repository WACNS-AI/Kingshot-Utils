using System.Globalization;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Events;

/// <summary>
/// One calendar line: an event that exists (it has a sign-up <see cref="Code"/>), or a start a repeat rule will create
/// later (<see cref="Code"/> null; the type's "next" link still works once it exists).
/// </summary>
public sealed record CalendarItem(long TypeId, string TypeSlug, string Name, DateTime StartsUtc, DateTime EndsUtc, string? Code, bool Open);

public sealed record GameCalendarVm(DateTime NowUtc, DateTime NextResetUtc, IReadOnlyList<CalendarItem> Items);

/// <summary>The daily reset (UTC, time set in admin) and the coming events: created ones plus the owner's repeat rules.</summary>
public sealed class GameCalendarService(EventTypeStore types, EventStore events, ISiteSettingsService settings, TimeProvider time, ISettings? catalog = null)
{
    /// <summary>The daily reset repeats every this many seconds (24 hours); the countdowns repeat by it too.</summary>
    public const int ResetPeriodSeconds = 86400;

    public async Task<GameCalendarVm> GetAsync(CultureInfo culture, CancellationToken ct = default)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var s = await settings.GetAsync(ct);
        var maxItems = catalog.ValueOf(EventSettings.ScheduleMaxItems);
        var until = now.AddDays(Math.Clamp(s.EventCalendarDays, 1, catalog.ValueOf(EventSettings.ScheduleWindowDaysMax)));
        var all = await types.AllAsync(ct);
        var byId = all.ToDictionary(t => t.Id);

        var items = new List<CalendarItem>();
        var known = (await events.CancelledStartsAsync(now, until, ct)).ToHashSet();
        foreach (var e in await events.UpcomingAsync(now, until, maxItems, ct))
        {
            if (!byId.TryGetValue(e.TypeId, out var t))
                continue;
            known.Add((e.TypeId, e.StartsUtc));
            items.Add(new CalendarItem(t.Id, t.Slug, t.Name(culture), e.StartsUtc, e.EndsUtc, e.Code, e.IsOpen(now)));
        }

        foreach (var t in all)
        {
            if (!t.Enabled || t.Repeat is not { } rule)
                continue;
            foreach (var start in rule.Occurrences(now, until).Take(maxItems))
                if (!known.Contains((t.Id, start)))
                    items.Add(new CalendarItem(t.Id, t.Slug, t.Name(culture), start, start.AddMinutes(t.DurationMinutes), null, false));
        }

        return new GameCalendarVm(now, NextReset(now, s.GameDailyResetUtc), items.OrderBy(i => i.StartsUtc).Take(maxItems).ToList());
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

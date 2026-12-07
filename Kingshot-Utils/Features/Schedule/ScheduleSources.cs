using System.Globalization;
using Kingshot_Utils.Features.BearHunt;
using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Features.Kvk;
using Kingshot_Utils.Localization;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.Settings;
using Microsoft.Extensions.Localization;

namespace Kingshot_Utils.Features.Schedule;

/// <summary>What the window rule is, in one place: an item belongs to a query when it overlaps the window (an instant item when it falls in it).</summary>
internal static class ScheduleWindow
{
    public static bool Overlaps(ScheduleQuery q, DateTime start, DateTime end) => start < q.ToUtc && (end > q.FromUtc || (end <= start && start >= q.FromUtc));

    public static ScheduleItem Item(
        string key,
        ScheduleKind kind,
        string title,
        DateTime start,
        DateTime? end,
        string? titleKey = null,
        string? category = null,
        ScheduleState state = ScheduleState.Upcoming
    ) =>
        new(key, kind, [], title, titleKey, category, start, end, state, ScheduleConfidence.Confirmed, null, null, null, null, false, null, null);
}

/// <summary>
/// A hook for the API-event mapping: which owner event type an API event name stands for. Nothing is mapped until the mapping tables
/// exist; the default answers "none", and the mapping feature replaces this registration.
/// </summary>
public interface IApiEventTypeResolver
{
    Task<long?> ResolveAsync(int kid, string nameKey, string? category, CancellationToken ct);
}

public sealed class NoApiEventTypeResolver : IApiEventTypeResolver
{
    public Task<long?> ResolveAsync(int kid, string nameKey, string? category, CancellationToken ct) => Task.FromResult<long?>(null);
}

/// <summary>The game's calendar for a kingdom, from the stored copy only (a read here never calls the API).</summary>
public sealed class ApiEventsSource(IMightPulseClient client, ISiteSettingsService site, ISettings settings, IApiEventTypeResolver resolver) : IScheduleSource
{
    public ScheduleKind Kind => ScheduleKind.ApiEvent;

    public async Task<IReadOnlyList<ScheduleItem>> GetAsync(ScheduleQuery q, CancellationToken ct) => (await ReadAsync(q, ct)).Items;

    public async Task<ScheduleSourceResult> ReadAsync(ScheduleQuery q, CancellationToken ct)
    {
        var kid = q.Kid ?? (await site.GetAsync(ct)).HomeKingdomId;
        if (kid is not { } k)
            return new ScheduleSourceResult([]);

        MightPulse.MightPulseResult<MightPulse.Dtos.KingdomEventsDto> result;
        using (StoredOnly.Use())
            result = await client.GetEventsAsync(k, CallPriority.Background, ct);
        if (!result.IsOk)
            return new ScheduleSourceResult([], null, Unavailable: true);

        var duration = TimeSpan.FromMinutes(await settings.GetAsync(ScheduleSettings.DefaultDurationMinutes, ct));
        var items = new List<ScheduleItem>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var category in result.Value!.Categories ?? [])
        {
            foreach (var e in category.Events ?? [])
            {
                if (string.IsNullOrWhiteSpace(e.Name) || e.BeginTs is not { } begin || begin < 0)
                    continue;
                var start = DateTimeOffset.FromUnixTimeSeconds(begin).UtcDateTime;
                DateTime? end = e.EndTs is { } endTs && endTs >= begin ? DateTimeOffset.FromUnixTimeSeconds(endTs).UtcDateTime : null;
                if (!ScheduleWindow.Overlaps(q, start, end ?? start + duration))
                    continue;
                var nameKey = ScheduleKeys.NormalizeName(e.Name);
                var key = ScheduleKeys.Api(k, nameKey, start);
                if (!seen.Add(key))
                    continue;
                var categoryName = string.IsNullOrWhiteSpace(category.Name) ? e.Category : category.Name;
                var typeId = await resolver.ResolveAsync(k, nameKey, categoryName, ct);
                items.Add(ScheduleWindow.Item(key, ScheduleKind.ApiEvent, e.Name.Trim(), start, end, category: categoryName) with { Kid = k, EventTypeId = typeId });
            }
        }

        return new ScheduleSourceResult(items, result.DataTime);
    }
}

/// <summary>
/// The owner's events plus the starts their types' recurrences have not turned into events yet (<c>EventId</c> null). A start whose event
/// was cancelled is not offered again. The title is in the current UI culture.
/// </summary>
public sealed class OwnerEventsSource(
    EventTypeStore types,
    EventStore events,
    BearHuntStore hunts,
    TimeProvider time,
    ILogger<OwnerEventsSource>? logger = null
) : IScheduleSource
{
    public ScheduleKind Kind => ScheduleKind.OwnerEvent;

    public async Task<IReadOnlyList<ScheduleItem>> GetAsync(ScheduleQuery q, CancellationToken ct)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var limit = q.Limit ?? int.MaxValue;
        var culture = CultureInfo.CurrentUICulture;
        var all = await types.AllAsync(ct);
        var byId = all.ToDictionary(t => t.Id);

        var items = new List<ScheduleItem>();
        var known = new HashSet<(long, DateTime)>();
        // Cancelled starts only matter to suppress recurrence starts, so they are not read when no type repeats.
        var anyRecurrence = all.Any(t => t.Enabled && t.Recurrence is not null);
        IReadOnlyList<(long TypeId, DateTime StartsUtc)> cancelledStarts = anyRecurrence ? await events.CancelledStartsAsync(q.FromUtc, q.ToUtc, ct) : [];
        foreach (var (typeId, startsUtc) in cancelledStarts)
            known.Add((typeId, DateTime.SpecifyKind(startsUtc, DateTimeKind.Utc)));

        var rows = await events.ScheduleRowsAsync(q.FromUtc, q.ToUtc, includeCancelled: q.IncludeEnded, limit, ct);
        var huntIds = await hunts.HuntIdsByEventAsync(rows.Select(e => e.Id).ToList(), ct);
        foreach (var e in rows)
        {
            if (!byId.TryGetValue(e.TypeId, out var t))
                continue;
            known.Add((e.TypeId, e.StartsUtc));
            if (e.Cancelled && !q.IncludeEnded)
                continue;
            items.Add(
                new ScheduleItem(
                    ScheduleKeys.Event(e.Id),
                    ScheduleKind.OwnerEvent,
                    [],
                    t.Name(culture),
                    null,
                    null,
                    e.StartsUtc,
                    e.EndsUtc,
                    e.Cancelled ? ScheduleState.Cancelled : ScheduleState.Upcoming,
                    ScheduleConfidence.Confirmed,
                    e.ApiKid,
                    null,
                    e.Id,
                    e.Code,
                    e.IsOpen(now),
                    huntIds.TryGetValue(e.Id, out var huntId) ? huntId : null,
                    t.Id
                )
                {
                    ApiNameKey = e.ApiNameKey,
                }
            );
        }

        // Starts a recurrence will create: only the future (what already started is an event by now, or never was one).
        var virtualFrom = q.FromUtc > now ? q.FromUtc : now;
        foreach (var t in all)
        {
            if (!t.Enabled || t.Recurrence is not { } rule)
                continue;
            foreach (var start in rule.Occurrences(virtualFrom, q.ToUtc, logger).Take(limit))
            {
                if (known.Contains((t.Id, start)))
                    continue;
                items.Add(
                    new ScheduleItem(
                        ScheduleKeys.VirtualEvent(t.Id, start),
                        ScheduleKind.OwnerEvent,
                        [],
                        t.Name(culture),
                        null,
                        null,
                        start,
                        start.AddMinutes(t.DurationMinutes),
                        ScheduleState.Upcoming,
                        ScheduleConfidence.Confirmed,
                        null,
                        null,
                        null,
                        null,
                        false,
                        null,
                        t.Id
                    )
                );
            }
        }

        return items;
    }
}

/// <summary>Bear Hunts that are not linked to an event (a linked hunt rides on its event as <c>HuntId</c>). A hunt has no end, so it lasts the default duration.</summary>
public sealed class BearHuntSource(BearHuntStore hunts, ISettings settings, IStringLocalizer<SharedResource> l) : IScheduleSource
{
    public ScheduleKind Kind => ScheduleKind.BearHunt;

    public async Task<IReadOnlyList<ScheduleItem>> GetAsync(ScheduleQuery q, CancellationToken ct)
    {
        var duration = TimeSpan.FromMinutes(await settings.GetAsync(ScheduleSettings.DefaultDurationMinutes, ct));
        var title = l["BearHunt.Title"].Value;
        var rows = await hunts.UnlinkedBetweenAsync(q.FromUtc - duration, q.ToUtc, q.Limit ?? int.MaxValue, ct);
        return rows
            .Select(h => ScheduleWindow.Item(ScheduleKeys.Hunt(h.Id), ScheduleKind.BearHunt, title, h.HuntUtc, null, "BearHunt.Title") with { HuntId = h.Id })
            .ToList();
    }
}

/// <summary>The KvK prep days of a kingdom, from the stored scores copy.</summary>
public sealed class KvkDaysSource(IMightPulseClient client, ISiteSettingsService site, ISettings settings, IStringLocalizer<SharedResource> l) : IScheduleSource
{
    public const string TitleKey = "Kvk.Day.Item";

    public ScheduleKind Kind => ScheduleKind.KvkDay;

    public async Task<IReadOnlyList<ScheduleItem>> GetAsync(ScheduleQuery q, CancellationToken ct) => (await ReadAsync(q, ct)).Items;

    public async Task<ScheduleSourceResult> ReadAsync(ScheduleQuery q, CancellationToken ct)
    {
        var kid = q.Kid ?? (await site.GetAsync(ct)).HomeKingdomId;
        if (kid is not { } k)
            return new ScheduleSourceResult([]);

        MightPulse.MightPulseResult<MightPulse.Dtos.KvkScoresDto> result;
        using (StoredOnly.Use())
            result = await client.GetKvkScoresAsync(k, CallPriority.Background, ct);
        // No copy (or no KvK right now) is not a failure: the other kinds still list.
        if (!result.IsOk)
            return new ScheduleSourceResult([]);

        var season = result.Value!.Season ?? 0;
        var duration = TimeSpan.FromMinutes(await settings.GetAsync(ScheduleSettings.DefaultDurationMinutes, ct));
        var items = new List<ScheduleItem>();
        foreach (var (d, i) in (result.Value.Days ?? []).Select((d, i) => (d, i)))
        {
            if (d.BeginTs is not { } begin || begin < 0)
                continue;
            var day = d.Day is > 0 ? d.Day.Value : i + 1;
            var start = DateTimeOffset.FromUnixTimeSeconds(begin).UtcDateTime;
            DateTime? end = d.EndTs is { } endTs && endTs >= begin ? DateTimeOffset.FromUnixTimeSeconds(endTs).UtcDateTime : null;
            if (!ScheduleWindow.Overlaps(q, start, end ?? start + duration))
                continue;
            var numeral = RomanNumeral.Of(day);
            items.Add(
                ScheduleWindow.Item(ScheduleKeys.Kvk(k, season, day), ScheduleKind.KvkDay, l[TitleKey, numeral].Value, start, end, TitleKey) with
                {
                    Kid = k,
                    TitleArgs = [numeral],
                }
            );
        }

        return new ScheduleSourceResult(items, result.DataTime);
    }
}

/// <summary>The next daily resets (at the time set in admin, UTC). An instant item: it has no length.</summary>
public sealed class DailyResetSource(ISiteSettingsService site, ISettings settings, IStringLocalizer<SharedResource> l) : IScheduleSource
{
    public const string TitleKey = "Schedule.Reset.Item";

    public ScheduleKind Kind => ScheduleKind.DailyReset;

    public async Task<IReadOnlyList<ScheduleItem>> GetAsync(ScheduleQuery q, CancellationToken ct)
    {
        var count = await settings.GetAsync(ScheduleSettings.ResetItems, ct);
        var resetAt = (await site.GetAsync(ct)).GameDailyResetUtc;
        var title = l[TitleKey].Value;
        var items = new List<ScheduleItem>();
        // The first reset at or after the window start; NextReset is "after", so step back one second.
        var next = GameCalendarService.NextReset(q.FromUtc.AddSeconds(-1), resetAt);
        for (var i = 0; i < count && next < q.ToUtc; i++, next = next.AddSeconds(GameCalendarService.ResetPeriodSeconds))
            items.Add(ScheduleWindow.Item(ScheduleKeys.Reset(next), ScheduleKind.DailyReset, title, next, next, TitleKey));
        return items;
    }
}

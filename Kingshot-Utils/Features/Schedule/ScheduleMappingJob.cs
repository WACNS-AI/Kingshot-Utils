using Kingshot_Utils.Data;
using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Features.BearHunt;
using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Jobs;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Schedule;

/// <summary>What one run of the mapping did.</summary>
public sealed record MappingRun(int Created, int Adopted, int Moved, int Hunts, int Unmapped, int Skipped);

/// <summary>
/// Turns the game's calendar into the owner's events, on the node that holds the job lock. Wakes once a minute and works every
/// <c>schedule.mapping_tick_minutes</c>. It reads only the stored copy of each mapped kingdom's events (no API call), maps every start in
/// the next <c>schedule.mapping_ahead_days</c> days, and never deletes: an event the game drops stays until the owner cancels it. A failed
/// run goes to the log and the Overview; the job never pauses itself (the owner's Pause on the Overview is the only way it stops).
/// </summary>
public sealed class ScheduleMappingJob(
    IMightPulseClient client,
    ISettings settings,
    ISiteSettingsService site,
    EventTypeStore types,
    EventStore events,
    BearHuntStore hunts,
    ScheduleMappingStore store,
    IDomainEventPublisher publisher,
    TimeProvider time,
    ILogger<ScheduleMappingJob>? logger = null,
    IJobLeadership? leadership = null,
    JobStatus? jobStatus = null
) : BackgroundService
{
    public static readonly TimeSpan Tick = TimeSpan.FromMinutes(1);

    private const int MaxLoggedConflicts = 500;

    private DateTimeOffset? _lastRun;
    private DateTime? _lastPrune;
    private readonly HashSet<(long EventId, long StartUnix)> _loggedConflicts = [];

    protected override Task ExecuteAsync(CancellationToken stoppingToken) => DbLane.RunInBackgroundAsync(() => RunLoopAsync(stoppingToken));

    private async Task RunLoopAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(Tick, time, stoppingToken).ConfigureAwait(false);
                if (stoppingToken.IsCancellationRequested)
                    break;
                await TickAsync(time.GetUtcNow(), stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger?.LogWarning(ex, "The schedule mapping job failed");
            }
        }
    }

    /// <summary>One wake-up. Null when nothing ran (not the leader, paused by the owner, or not due yet).</summary>
    internal async Task<MappingRun?> TickAsync(DateTimeOffset now, CancellationToken ct)
    {
        if (leadership is not null && !await leadership.IsLeaderAsync(ct).ConfigureAwait(false))
            return null;
        if (jobStatus is not null && await jobStatus.StateOfAsync(JobNames.ScheduleMapping, ct).ConfigureAwait(false) == JobState.Paused)
            return null;

        var interval = TimeSpan.FromMinutes(await settings.GetAsync(ScheduleSettings.MappingTickMinutes, ct).ConfigureAwait(false));
        if (_lastRun is { } last && now - last < interval)
        {
            if (jobStatus is not null)
                await jobStatus.HeartbeatAsync(JobNames.ScheduleMapping, last + interval, null, ct).ConfigureAwait(false);
            return null;
        }

        _lastRun = now;
        if (jobStatus is not null)
            await jobStatus.StartedAsync(JobNames.ScheduleMapping, ct).ConfigureAwait(false);
        try
        {
            var run = await RunAsync(now.UtcDateTime, ct).ConfigureAwait(false);
            if (jobStatus is not null)
                await jobStatus.SucceededAsync(JobNames.ScheduleMapping, now + interval, run.Unmapped, ct).ConfigureAwait(false);
            return run;
        }
        catch (Exception ex) when (jobStatus is not null && !ct.IsCancellationRequested)
        {
            await jobStatus.FailedAsync(JobNames.ScheduleMapping, ex, now + interval, CancellationToken.None).ConfigureAwait(false);
            throw;
        }
    }

    private sealed record Occurrence(int Kid, string Name, string NameKey, string? Category, DateTime Start, DateTime? End);

    /// <summary>The whole mapping pass at <paramref name="now"/>.</summary>
    internal async Task<MappingRun> RunAsync(DateTime now, CancellationToken ct)
    {
        var kingdoms = (await settings.GetAsync(ScheduleSettings.MappedKingdoms, ct).ConfigureAwait(false)).ToList();
        if (kingdoms.Count == 0 && (await site.GetAsync(ct).ConfigureAwait(false)).HomeKingdomId is { } home)
            kingdoms.Add(home);

        var ahead = now.AddDays(await settings.GetAsync(ScheduleSettings.MappingAheadDays, ct).ConfigureAwait(false));
        var matchWindow = TimeSpan.FromHours(await settings.GetAsync(ScheduleSettings.RescheduleMatchHours, ct).ConfigureAwait(false));
        var tolerance = await settings.GetAsync(ScheduleSettings.DedupeToleranceMinutes, ct).ConfigureAwait(false);
        var apiTimeWins = await settings.GetAsync(ScheduleSettings.ApiTimeWins, ct).ConfigureAwait(false);
        var mappings = await store.EnabledAsync(ct).ConfigureAwait(false);
        var byType = (await types.AllAsync(ct).ConfigureAwait(false)).ToDictionary(t => t.Id);

        int created = 0,
            adopted = 0,
            moved = 0,
            huntsMade = 0,
            unmapped = 0,
            skipped = 0;

        foreach (var kid in kingdoms.Distinct())
        {
            MightPulseResult<KingdomEventsDto> result;
            using (StoredOnly.Use())
                result = await client.GetEventsAsync(kid, CallPriority.Background, ct).ConfigureAwait(false);
            if (!result.IsOk)
                continue;

            var occurrences = Occurrences(kid, result.Value!, now, ahead);
            var mappedNames = new HashSet<string>(StringComparer.Ordinal);
            var matched = new List<(Occurrence Occ, ScheduleMapping Map)>();
            foreach (var occ in occurrences)
            {
                if (MappingMatcher.First(mappings, occ.NameKey, occ.Category) is not { } map)
                {
                    unmapped++;
                    if (await store.RecordUnmappedAsync(occ.NameKey, kid, ct).ConfigureAwait(false))
                        await publisher.PublishAsync(new UnmappedApiEventSeen(occ.NameKey, kid, now), ct).ConfigureAwait(false);
                    continue;
                }

                mappedNames.Add(occ.NameKey);
                matched.Add((occ, map));
            }

            foreach (var name in mappedNames)
                await store.ForgetUnmappedAsync(name, kid, ct).ConfigureAwait(false);

            // Hunt-only mappings (no event): an unlinked hunt at the start, once.
            foreach (var (occ, map) in matched.Where(m => !m.Map.CreateEvent && m.Map.CreateHunt))
            {
                if (!await hunts.ExistsAtAsync(occ.Start, ct).ConfigureAwait(false))
                {
                    await hunts.CreateAsync(occ.Start, null, null, null, ct).ConfigureAwait(false);
                    huntsMade++;
                }
            }

            foreach (var group in matched.Where(m => m.Map.CreateEvent).GroupBy(m => m.Occ.NameKey, StringComparer.Ordinal))
            {
                var ordered = group.OrderBy(m => m.Occ.Start).ToList();
                var existing = await events.MappedForNameAsync(kid, group.Key, now, ahead + matchWindow, ct).ConfigureAwait(false);
                var pairs = OccurrencePairing.Pair(
                    ordered.Select(m => m.Occ.Start).ToList(),
                    existing.Select(e => (e.Id, e.StartsUtc)).ToList(),
                    matchWindow
                );

                for (var i = 0; i < ordered.Count; i++)
                {
                    var (occ, map) = ordered[i];
                    if (!byType.TryGetValue(map.EventTypeId, out var type) || !type.Enabled)
                        continue;

                    long? eventId = null;
                    if (pairs[i] is { } pairedId)
                    {
                        var ev = existing.First(e => e.Id == pairedId);
                        eventId = ev.Id;
                        // An adopted or owner-edited event keeps its time; it still counts as the event for this start (no second one is made).
                        if (ev.StartsUtc != occ.Start && ev.Origin == EventOrigin.Api)
                        {
                            if (await MoveAsync(ev, occ, type, apiTimeWins, now, ct).ConfigureAwait(false))
                                moved++;
                            else
                            {
                                skipped++;
                                eventId = null;
                            }
                        }
                    }
                    else
                    {
                        var (id, how) = await AdoptOrCreateAsync(type, map, occ, tolerance, apiTimeWins, ct).ConfigureAwait(false);
                        eventId = id;
                        if (how == "created")
                            created++;
                        else if (how == "adopted")
                            adopted++;
                        else
                            skipped++;
                    }

                    if (map.CreateHunt && eventId is { } eid && !(await hunts.HuntIdsByEventAsync([eid], ct).ConfigureAwait(false)).ContainsKey(eid))
                    {
                        await hunts.CreateAsync(occ.Start, null, null, eid, ct).ConfigureAwait(false);
                        huntsMade++;
                    }
                }
            }
        }

        await PruneAsync(now, ct).ConfigureAwait(false);
        return new MappingRun(created, adopted, moved, huntsMade, unmapped, skipped);
    }

    private static List<Occurrence> Occurrences(int kid, KingdomEventsDto dto, DateTime now, DateTime ahead)
    {
        var list = new List<Occurrence>();
        var seen = new HashSet<(string, DateTime)>();
        foreach (var category in dto.Categories ?? [])
        {
            foreach (var e in category.Events ?? [])
            {
                if (string.IsNullOrWhiteSpace(e.Name) || e.BeginTs is not { } begin || begin < 0)
                    continue;
                var start = DateTimeOffset.FromUnixTimeSeconds(begin).UtcDateTime;
                if (start < now || start > ahead)
                    continue;
                var nameKey = ScheduleKeys.NormalizeName(e.Name);
                if (nameKey.Length == 0 || !seen.Add((nameKey, start)))
                    continue;
                DateTime? end = e.EndTs is { } endTs && endTs >= begin ? DateTimeOffset.FromUnixTimeSeconds(endTs).UtcDateTime : null;
                var categoryName = string.IsNullOrWhiteSpace(category.Name) ? e.Category : category.Name;
                list.Add(new Occurrence(kid, e.Name.Trim(), nameKey, categoryName, start, end));
            }
        }

        return list;
    }

    /// <summary>Links the nearest event of the type that no game name owns yet (typically one the repeat rule made), or makes a new one.</summary>
    private async Task<(long? Id, string How)> AdoptOrCreateAsync(EventType type, ScheduleMapping map, Occurrence occ, int toleranceMinutes, bool apiTimeWins, CancellationToken ct)
    {
        var near = await events.UnlinkedNearAsync(type.Id, occ.Start, toleranceMinutes, ct).ConfigureAwait(false);
        if (near.Count > 0)
        {
            // The owner cancelled the nearest one: it is not brought back.
            if (near[0].Cancelled)
                return (null, "skipped");
            return await events.AdoptAsync(near[0].Id, occ.NameKey, occ.Kid, map.LeadMinutes, ct).ConfigureAwait(false) ? (near[0].Id, "adopted") : (null, "skipped");
        }

        var (deadline, ends) = MappedEventTimes.Of(type, occ.Start, occ.End, apiTimeWins);
        var made = await events.CreateMappedAsync(type, occ.Start, deadline, ends, occ.NameKey, occ.Kid, map.LeadMinutes, ct).ConfigureAwait(false);
        return made is null ? (null, "skipped") : (made.Id, "created");
    }

    private async Task<bool> MoveAsync(EventInstance ev, Occurrence occ, EventType type, bool apiTimeWins, DateTime now, CancellationToken ct)
    {
        var (deadline, ends) = MappedEventTimes.Of(type, occ.Start, occ.End, apiTimeWins);
        switch (await events.MoveMappedAsync(ev.Id, occ.Start, deadline, ends, ct).ConfigureAwait(false))
        {
            case EventStore.MoveOutcome.Moved:
                await hunts.MoveLinkedAsync(ev.Id, occ.Start, ct).ConfigureAwait(false);
                await publisher.PublishAsync(new EventRescheduled(ev.Id, ev.Code, ev.StartsUtc, occ.Start, now), ct).ConfigureAwait(false);
                return true;
            case EventStore.MoveOutcome.Conflict:
                if (_loggedConflicts.Count >= MaxLoggedConflicts)
                    _loggedConflicts.Clear();
                if (_loggedConflicts.Add((ev.Id, ScheduleKeys.UnixSeconds(occ.Start))))
                    logger?.LogWarning(
                        "The game moved '{Name}' to {Start:u} but event {EventId} cannot follow: another event of its type starts then. The owner resolves it.",
                        occ.Name,
                        occ.Start,
                        ev.Id
                    );
                return false;
            default:
                return false;
        }
    }

    /// <summary>Once a day: names not seen for <c>schedule.unmapped_keep_days</c> leave the unmapped list.</summary>
    private async Task PruneAsync(DateTime now, CancellationToken ct)
    {
        if (_lastPrune is { } last && now - last < TimeSpan.FromDays(1))
            return;
        _lastPrune = now;
        var keep = await settings.GetAsync(ScheduleSettings.UnmappedKeepDays, ct).ConfigureAwait(false);
        await store.PruneUnmappedAsync(now.AddDays(-keep), ct).ConfigureAwait(false);
    }
}

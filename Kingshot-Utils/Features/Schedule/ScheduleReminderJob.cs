using System.Globalization;
using Kingshot_Utils.Data;
using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Features.Kvk;
using Kingshot_Utils.Jobs;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Schedule;

/// <summary>What one tick raised.</summary>
public sealed record ReminderRun(int StartingSoon, int KvkDaysEnded);

/// <summary>
/// Once a minute, on the node that holds the job lock: raises <see cref="ScheduleItemStartingSoon"/> once per API event or KvK day and lead
/// (the marker is a row in <c>schedule_reminders_sent</c>, so a restart neither loses nor repeats it), and <see cref="KvkDayEnded"/> once per
/// day that the stored scores show as ended. Owner events keep <c>EventScheduleJob</c> and <c>EventStartingSoon</c>; an API event the mapping
/// turned into an owner event is listed by the schedule as that event, so it is never announced twice. A failure goes to the log; the job
/// never pauses itself.
/// </summary>
public sealed class ScheduleReminderJob(
    IScheduleService schedule,
    IMightPulseClient client,
    ISettings settings,
    ISiteSettingsService site,
    ScheduleMappingStore store,
    IDomainEventPublisher publisher,
    TimeProvider time,
    ILogger<ScheduleReminderJob>? logger = null,
    IJobLeadership? leadership = null
) : BackgroundService
{
    public static readonly TimeSpan Tick = TimeSpan.FromMinutes(1);

    private DateTime? _lastPrune;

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
                await TickAsync(time.GetUtcNow().UtcDateTime, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger?.LogWarning(ex, "The schedule reminder job failed");
            }
        }
    }

    /// <summary>One wake-up. Null when this node is not the leader.</summary>
    internal async Task<ReminderRun?> TickAsync(DateTime now, CancellationToken ct)
    {
        if (leadership is not null && !await leadership.IsLeaderAsync(ct).ConfigureAwait(false))
            return null;
        return await RunAsync(now, ct).ConfigureAwait(false);
    }

    /// <summary>The work of one wake-up at <paramref name="now"/>, whoever holds the lock.</summary>
    internal async Task<ReminderRun> RunAsync(DateTime now, CancellationToken ct)
    {
        var kingdoms = (await settings.GetAsync(ScheduleSettings.MappedKingdoms, ct).ConfigureAwait(false)).ToList();
        if (kingdoms.Count == 0 && (await site.GetAsync(ct).ConfigureAwait(false)).HomeKingdomId is { } home)
            kingdoms.Add(home);

        int soon = 0,
            ended = 0;
        foreach (var kid in kingdoms.Distinct())
        {
            soon += await RemindAsync(kid, now, ct).ConfigureAwait(false);
            ended += await KvkEndedAsync(kid, now, ct).ConfigureAwait(false);
        }

        await PruneAsync(now, ct).ConfigureAwait(false);
        return new ReminderRun(soon, ended);
    }

    private async Task<int> RemindAsync(int kid, DateTime now, CancellationToken ct)
    {
        var apiLead = await settings.GetAsync(ScheduleSettings.ReminderMinutesApi, ct).ConfigureAwait(false);
        var kvkLead = await settings.GetAsync(ScheduleSettings.ReminderMinutesKvkDay, ct).ConfigureAwait(false);
        var mappings = await store.EnabledAsync(ct).ConfigureAwait(false);
        var widest = Math.Max(Math.Max(apiLead, kvkLead), mappings.Max(m => m.LeadMinutes) ?? 0);

        // Owner events are asked for too, so an API event that stands for one of them merges into it and is left to the owner reminder.
        var kinds = new HashSet<ScheduleKind> { ScheduleKind.ApiEvent, ScheduleKind.OwnerEvent, ScheduleKind.KvkDay };
        var query = new ScheduleQuery(now, now.AddMinutes(widest), kinds, Kid: kid, Limit: int.MaxValue);
        var raised = 0;
        foreach (var item in (await schedule.GetAsync(query, ct).ConfigureAwait(false)).Items)
        {
            if (item.Kind is not (ScheduleKind.ApiEvent or ScheduleKind.KvkDay) || item.State != ScheduleState.Upcoming || item.StartsUtc <= now)
                continue;
            var lead = item.Kind == ScheduleKind.KvkDay ? kvkLead : LeadOf(item, mappings) ?? apiLead;
            if (item.StartsUtc > now.AddMinutes(lead))
                continue;
            if (!await store.TryMarkReminderAsync(item.Key, lead, ct).ConfigureAwait(false))
                continue;
            await publisher
                .PublishAsync(new ScheduleItemStartingSoon(item.Key, item.Kind, item.Title, item.StartsUtc, lead, item.EventTypeId, now), ct)
                .ConfigureAwait(false);
            raised++;
        }

        return raised;
    }

    /// <summary>The lead of the mapping that matches an API item, when that mapping sets one.</summary>
    private static int? LeadOf(ScheduleItem item, IReadOnlyList<ScheduleMapping> mappings) =>
        ScheduleKeys.ApiNameOf(item.Key) is { } name ? MappingMatcher.First(mappings, name, item.Category)?.LeadMinutes : null;

    private async Task<int> KvkEndedAsync(int kid, DateTime now, CancellationToken ct)
    {
        MightPulseResult<KvkScoresDto> result;
        using (StoredOnly.Use())
            result = await client.GetKvkScoresAsync(kid, CallPriority.Background, ct).ConfigureAwait(false);
        if (!result.IsOk)
            return 0;

        var grace = TimeSpan.FromHours(await settings.GetAsync(ScheduleSettings.KvkEndGraceHours, ct).ConfigureAwait(false));
        var season = result.Value!.Season ?? 0;
        var raised = 0;
        foreach (var day in PrepDays.Build(result.Value.Days))
        {
            if (day.Status != KvkDayStatus.Ended)
                continue;
            if (
                day.EndIso is not null
                && DateTime.TryParse(day.EndIso, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var end)
                && now - end > grace
            )
                continue;
            var marker = string.Create(CultureInfo.InvariantCulture, $"kvkend:{kid}:{season}:{day.Day}");
            if (!await store.TryMarkReminderAsync(marker, 0, ct).ConfigureAwait(false))
                continue;
            await publisher
                .PublishAsync(new KvkDayEnded(kid, season, day.Day, day.Outcome.ToString().ToLowerInvariant(), day.HomeScore, day.OpponentScore, now), ct)
                .ConfigureAwait(false);
            raised++;
        }

        return raised;
    }

    /// <summary>Once a day: markers older than <c>schedule.reminders_keep_days</c> go.</summary>
    private async Task PruneAsync(DateTime now, CancellationToken ct)
    {
        if (_lastPrune is { } last && now - last < TimeSpan.FromDays(1))
            return;
        _lastPrune = now;
        var keep = await settings.GetAsync(ScheduleSettings.RemindersKeepDays, ct).ConfigureAwait(false);
        await store.PruneRemindersAsync(now.AddDays(-keep), ct).ConfigureAwait(false);
    }
}

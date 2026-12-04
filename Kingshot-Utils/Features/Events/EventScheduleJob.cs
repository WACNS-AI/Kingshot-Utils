using Kingshot_Utils.Data;
using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Events;

/// <summary>
/// Once a minute, on the node that holds the job lock: creates the next events of every enabled type with a repeat rule
/// (<see cref="SiteSettings.EventCreateAheadHours"/> ahead), and raises <see cref="EventStartingSoon"/> once per event
/// <see cref="SiteSettings.EventReminderMinutes"/> before it starts. Creating is idempotent (one event per type and start).
/// </summary>
public sealed class EventScheduleJob(
    EventTypeStore types,
    EventStore events,
    IDomainEventPublisher publisher,
    ISiteSettingsService settings,
    TimeProvider time,
    ILogger<EventScheduleJob>? logger = null,
    Jobs.IJobLeadership? leadership = null
) : BackgroundService
{
    public static readonly TimeSpan Tick = TimeSpan.FromMinutes(1);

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
                logger?.LogWarning(ex, "The event schedule job failed");
            }
        }
    }

    /// <summary>One wake-up. Returns how many events were created and how many reminders were raised.</summary>
    internal async Task<(int Created, int Reminded)> TickAsync(DateTime now, CancellationToken ct)
    {
        if (leadership is not null && !await leadership.IsLeaderAsync(ct).ConfigureAwait(false))
            return (0, 0);
        var s = await settings.GetAsync(ct).ConfigureAwait(false);

        var created = 0;
        var ahead = now.AddHours(Math.Clamp(s.EventCreateAheadHours, 1, 24 * 60));
        foreach (var type in await types.AllAsync(ct).ConfigureAwait(false))
        {
            if (!type.Enabled || type.Repeat is not { } rule)
                continue;
            foreach (var start in rule.Occurrences(now, ahead).Take(100))
            {
                if (await events.CreateAsync(type, start, null, fromRule: true, ct).ConfigureAwait(false) is not null)
                    created++;
            }
        }

        var reminded = 0;
        var window = now.AddMinutes(Math.Clamp(s.EventReminderMinutes, 1, 24 * 60));
        var byId = (await types.AllAsync(ct).ConfigureAwait(false)).ToDictionary(t => t.Id);
        foreach (var e in await events.DueForReminderAsync(now, window, ct).ConfigureAwait(false))
        {
            if (!await events.MarkRemindedAsync(e.Id, ct).ConfigureAwait(false))
                continue;
            var slug = byId.TryGetValue(e.TypeId, out var t) ? t.Slug : "";
            await publisher.PublishAsync(new EventStartingSoon(e.Id, e.Code, e.TypeId, slug, e.StartsUtc, now), ct).ConfigureAwait(false);
            reminded++;
        }

        return (created, reminded);
    }
}

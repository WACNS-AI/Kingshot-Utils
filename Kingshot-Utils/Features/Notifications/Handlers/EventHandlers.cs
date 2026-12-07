using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Features.BearHunt;
using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Notifications.Handlers;

/// <summary>The messages of the events and sign-ups, built from the domain event alone (plus the type's names): no handler reads many rows.</summary>
public static class EventNotifications
{
    public static string SignUpLink(string code) => "/sign-ups/" + code;

    public static string LineupLink(string code) => "/sign-ups/" + code + "/lineup";

    /// <summary>Minutes until the start, as the reminder says it: at least one.</summary>
    public static int LeadMinutes(DateTime startsUtc, DateTime nowUtc) => Math.Max(1, (int)Math.Round((startsUtc - nowUtc).TotalMinutes, MidpointRounding.AwayFromZero));

    /// <summary>A new event. It ends being news when it starts, so the start is its expiry.</summary>
    public static NotificationIntent NewEvent(EventScheduled e, EventType? type) =>
        new(
            NotifyTypes.EventNew,
            "evt-new:" + NotifyRefs.Id(e.EventId),
            NotifyScope.Users,
            NotifyRefs.Id(e.EventId),
            NotifyArgs.ForEventType(type, e.TypeSlug),
            SignUpLink(e.Code),
            null,
            e.StartsUtc,
            e.StartsUtc
        );

    /// <summary>"{name} starts in {n} min." Worth sending until the event starts.</summary>
    public static NotificationIntent StartingSoon(EventStartingSoon e, EventType? type)
    {
        var lead = LeadMinutes(e.StartsUtc, e.OccurredUtc);
        var args = NotifyArgs.ForEventType(type, e.TypeSlug);
        args["n"] = lead;
        return new NotificationIntent(
            NotifyTypes.ScheduleStarting,
            $"starting:{NotifyRefs.Id(e.EventId)}:{lead}",
            NotifyScope.Users,
            NotifyRefs.Event(e.EventId),
            args,
            SignUpLink(e.Code),
            null,
            e.StartsUtc,
            e.StartsUtc
        );
    }

    /// <summary>"Lineup posted for {name}." Each recipient's own place is added when the message is fanned out (<see cref="LineupAudience"/>).</summary>
    public static NotificationIntent Lineup(LineupPublished e, EventType? type) =>
        new(
            NotifyTypes.LineupPublished,
            "lineup:" + NotifyRefs.Id(e.EventId),
            NotifyScope.Users,
            NotifyRefs.Id(e.EventId),
            NotifyArgs.ForEventType(type, ""),
            LineupLink(e.Code),
            null,
            null,
            null
        );

    public static NotificationIntent BearResults(BearHuntResultsSaved e) =>
        new(
            NotifyTypes.BearResults,
            "bear:" + NotifyRefs.Id(e.HuntId),
            NotifyScope.Users,
            NotifyRefs.Id(e.HuntId),
            new Dictionary<string, object?>(),
            "/bear-hunt/" + NotifyRefs.Id(e.HuntId),
            null,
            e.HuntUtc,
            null
        );
}

/// <summary>A new event: one message for the accounts that follow the whole schedule. Events a repeat rule made stay quiet unless the owner asks.</summary>
public sealed class NotifyOnEventScheduled(INotifier notifier, EventTypeStore types, ISettings settings) : IDomainEventHandler<EventScheduled>
{
    public async Task HandleAsync(EventScheduled e, CancellationToken ct)
    {
        if (e.FromRule && !await settings.GetAsync(NotifySettings.EventNewIncludeRuleCreated, ct).ConfigureAwait(false))
            return;
        await notifier.PublishAsync(EventNotifications.NewEvent(e, await types.GetAsync(e.TypeId, ct).ConfigureAwait(false)), ct).ConfigureAwait(false);
    }
}

/// <summary>An event starts soon: one message; the signed-up players and the schedule followers are found when it is fanned out.</summary>
public sealed class NotifyOnEventStartingSoon(INotifier notifier, EventTypeStore types) : IDomainEventHandler<EventStartingSoon>
{
    public async Task HandleAsync(EventStartingSoon e, CancellationToken ct) =>
        await notifier.PublishAsync(EventNotifications.StartingSoon(e, await types.GetAsync(e.TypeId, ct).ConfigureAwait(false)), ct).ConfigureAwait(false);
}

/// <summary>The lineup was published (or published again): one message; each signed-up player's own place is read when it is fanned out.</summary>
public sealed class NotifyOnLineupPublished(INotifier notifier, EventTypeStore types) : IDomainEventHandler<LineupPublished>
{
    public async Task HandleAsync(LineupPublished e, CancellationToken ct) =>
        await notifier.PublishAsync(EventNotifications.Lineup(e, await types.GetAsync(e.TypeId, ct).ConfigureAwait(false)), ct).ConfigureAwait(false);
}

/// <summary>
/// Bear Hunt results were saved. Every edit raises the event, so the type's repeat window (<c>notify.type.bear.results.dedupe_minutes</c>,
/// 120 by default) keeps one hunt from alerting on every edit.
/// </summary>
public sealed class NotifyOnBearHuntResults(INotifier notifier) : IDomainEventHandler<BearHuntResultsSaved>
{
    public Task HandleAsync(BearHuntResultsSaved e, CancellationToken ct) => notifier.PublishAsync(EventNotifications.BearResults(e), ct);
}

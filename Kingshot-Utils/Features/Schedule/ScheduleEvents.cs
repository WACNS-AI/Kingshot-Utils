using Kingshot_Utils.DomainEvents;

namespace Kingshot_Utils.Features.Schedule;

// The schedule's domain events. The record shapes are fixed here so every consumer (notifications, the "needs you" queue) is written
// against one definition; the jobs that raise them (reminders, the API-event mapping) come with the mapping and reminder release.
// EventStartingSoon (Features/Events) stays as it is: it is the owner events' reminder.

/// <summary>An API event or a KvK day starts within its lead. Raised once per item and lead.</summary>
public sealed record ScheduleItemStartingSoon(
    string ItemKey,
    ScheduleKind Kind,
    string Title,
    DateTime StartsUtc,
    int LeadMinutes,
    long? EventTypeId,
    DateTime OccurredUtc
) : IDomainEvent;

/// <summary>An event's start moved (the game moved it, or the owner edited it); sign-ups may want to hear.</summary>
public sealed record EventRescheduled(long EventId, string Code, DateTime OldStartsUtc, DateTime NewStartsUtc, DateTime OccurredUtc) : IDomainEvent;

/// <summary>A KvK day ended in the stored scores. Raised once per day.</summary>
public sealed record KvkDayEnded(int Kid, int Season, int Day, string Outcome, long? HomeScore, long? OpponentScore, DateTime OccurredUtc) : IDomainEvent;

/// <summary>An API event name matched no mapping, seen for the first time.</summary>
public sealed record UnmappedApiEventSeen(string NameKey, int Kid, DateTime OccurredUtc) : IDomainEvent;

using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Features.Intel.Changes;

namespace Kingshot_Utils.Features.Intel.Targets;

public enum TargetKind
{
    Player,
    Alliance,
    Kingdom,
}

/// <summary>One row of <c>user_targets</c>, with its group's name. <see cref="Key"/> is the governor id, "kid/TAG" or the kingdom number.</summary>
public sealed record TargetRow(
    long Id,
    long UserId,
    TargetKind Kind,
    string Key,
    string? GovernorId,
    long? Uid,
    int? Kid,
    string? Tag,
    long? Aid,
    long? GroupId,
    string? GroupName,
    string? Note,
    bool AlertEnabled,
    DateTime CreatedUtc
);

/// <summary>A user's group of targets and how many targets are in it.</summary>
public sealed record TargetGroup(long Id, string Name, int Count);

/// <summary>
/// One tracked target as the page and the other features read it (spec S4 §6.3; S3, S9 and S4-k read this record, so its shape is fixed).
/// <see cref="TrendLabel"/> is <c>up</c>, <c>down</c> or <c>flat</c> (null when there is no 7-day baseline); <see cref="LastChangeKind"/> is a change-event kind.
/// </summary>
public sealed record TargetSummary(
    long Id,
    TargetKind Kind,
    string Key,
    string Title,
    string? Tag,
    int? Kid,
    long? Power,
    long? Delta7,
    string? TrendLabel,
    string? LastChangeKind,
    DateOnly? LastChangeDay,
    string? GroupName,
    string? Note,
    bool AlertEnabled,
    DateTimeOffset? DataTime
);

/// <summary>What to track. <paramref name="Key"/> is as typed or posted; it is validated and normalised by <see cref="TargetKeys"/>.</summary>
public sealed record TargetRequest(TargetKind Kind, string Key, string? Note = null, long? GroupId = null, string? NewGroupName = null);

public enum TargetOutcome
{
    Added,
    AlreadyTracked,
    NotSignedIn,
    NotAllowed,
    Invalid,
    OptedOut,
    CapReached,
    RateLimited,
}

/// <summary><paramref name="TargetId"/> is the new target, or the existing one for <see cref="TargetOutcome.AlreadyTracked"/>; <paramref name="Cap"/> is the user's limit.</summary>
public sealed record TargetResult(TargetOutcome Outcome, long? TargetId = null, int Cap = 0);

/// <summary>Distinct entities tracked by anyone (user targets and the owner's Featured list together).</summary>
public sealed record TargetCounts(int Players, int Alliances, int Kingdoms)
{
    public int Total => Players + Alliances + Kingdoms;
}

/// <summary>The answer of a "Track selected" post (spec §6.3): how many were added, already tracked, or did not fit under the limit.</summary>
public sealed record AddManyResult(int Added, int AlreadyTracked, int NotFit, int Invalid);

/// <summary>
/// One alert, as <see cref="IMyTargets.AlertsAsync"/> returns it (S4-k writes the rows; S9 Home renders them). Newest first; opted-out subjects dropped.
/// <see cref="AlertKind"/> is the bit of the alert-kind table (spec §6.3); <see cref="Change"/> is null for a kingdom power move.
/// </summary>
public sealed record TargetAlert(
    long Id,
    long TargetId,
    DateTimeOffset CreatedUtc,
    DateTimeOffset? ReadUtc,
    TargetKind EntityKind,
    string Key,
    string Title,
    int AlertKind,
    ChangeEventVm? Change,
    decimal? Pct,
    long? Delta,
    int? Kid,
    int Severity
);

/// <summary>Raised when an alert row is written (S4-k raises it; S6 notifies). Resource keys and ids only, no text. <paramref name="EventId"/> is null for a kingdom power move.</summary>
public sealed record TargetAlertRaised(long UserId, long TargetId, long? EventId, int AlertKind, TargetKind EntityKind, string Key, DateTime OccurredUtc) : IDomainEvent;

/// <summary>A target was added or removed: the alert matcher (S4-k) rebuilds its tracked set on these.</summary>
public sealed record TargetAdded(long UserId, long TargetId, TargetKind Kind, string Key, DateTime OccurredUtc) : IDomainEvent;

public sealed record TargetRemoved(long UserId, long TargetId, TargetKind Kind, string Key, DateTime OccurredUtc) : IDomainEvent;

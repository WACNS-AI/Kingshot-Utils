using Kingshot_Utils.DomainEvents;

namespace Kingshot_Utils.Features.SitePages;

/// <summary>
/// A tracked player filed a removal request that now waits for the owner in admin. Raised so a later notification can
/// tell the owner; it carries only the request id and governor ID (handlers load the contact and reason if they need them).
/// </summary>
public sealed record RemovalRequested(long RequestId, string GovernorId, DateTime OccurredUtc) : IDomainEvent;

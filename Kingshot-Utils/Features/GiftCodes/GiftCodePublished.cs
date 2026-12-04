using Kingshot_Utils.DomainEvents;

namespace Kingshot_Utils.Features.GiftCodes;

/// <summary>
/// A gift code appeared on the public list: the owner added it, a trusted source found it, or the owner approved it
/// from the review queue. Raised once per code; a bot or push notification announces it, and auto-redeem queues it.
/// </summary>
public sealed record GiftCodePublished(long CodeId, string Code, DateTime? ExpiresUtc, DateTime OccurredUtc) : IDomainEvent;

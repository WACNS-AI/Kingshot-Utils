using Kingshot_Utils.DomainEvents;

namespace Kingshot_Utils.Features.GiftCodes;

/// <summary>
/// A gift code appeared on the public list: the owner added it, a trusted source found it, or the owner approved it
/// from the review queue. Raised once per code; a bot or push notification announces it, and auto-redeem queues it.
/// </summary>
public sealed record GiftCodePublished(long CodeId, string Code, DateTime? ExpiresUtc, DateTime OccurredUtc) : IDomainEvent;

/// <summary>
/// An active code is within <paramref name="LeadHours"/> hours of its end (<c>notify.code_expiring.lead_hours</c>). Raised by
/// <c>GiftCodeExpiryReminderJob</c> once per code and lead; the notifier tells the people who have not claimed it.
/// </summary>
public sealed record GiftCodeExpiringSoon(long CodeId, string Code, DateTime ExpiresUtc, int LeadHours, DateTime OccurredUtc) : IDomainEvent;

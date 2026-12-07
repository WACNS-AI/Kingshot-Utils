using Kingshot_Utils.DomainEvents;

namespace Kingshot_Utils.Features.Me;

/// <summary>An account now holds the governor ID (raised by <c>GovernorLinkStore.LinkAsync</c>, not when it was already linked).</summary>
public sealed record GovernorLinked(long UserId, string GovernorId, DateTime OccurredUtc) : IDomainEvent;

/// <summary>An account no longer holds the governor ID: it unlinked, linked another, or lost it to an approved claim. Verification is not revoked by this.</summary>
public sealed record GovernorUnlinked(long UserId, string GovernorId, DateTime OccurredUtc) : IDomainEvent;

/// <summary>A verification was granted, or an existing one changed method (see <see cref="VerificationMethods"/>).</summary>
public sealed record GovernorVerified(long UserId, string GovernorId, string Method, DateTime OccurredUtc) : IDomainEvent;

/// <summary>A verification was revoked; <see cref="Reason"/> is one of <see cref="VerificationRevokeReasons"/>.</summary>
public sealed record GovernorVerificationRevoked(long UserId, string GovernorId, string Reason, DateTime OccurredUtc) : IDomainEvent;

/// <summary>A signed-in user's saved language or time zone changed (<c>user_locale</c>).</summary>
public sealed record UserLocaleChanged(long UserId, DateTime OccurredUtc) : IDomainEvent;

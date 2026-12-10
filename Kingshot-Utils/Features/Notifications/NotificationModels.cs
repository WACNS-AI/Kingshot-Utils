using Kingshot_Utils.DomainEvents;

namespace Kingshot_Utils.Features.Notifications;

/// <summary>Who a message is for; the fan-out job resolves it to delivery rows.</summary>
public enum NotifyScope
{
    /// <summary>Every user who has the type on for a channel (and passes the type's feature gate).</summary>
    Users,

    /// <summary>The one user named by <see cref="NotificationIntent.ScopeRef"/>.</summary>
    User,

    /// <summary>Alliance and site channels (Discord webhooks now, bots later).</summary>
    Targets,

    /// <summary>The users with the owner role.</summary>
    Owner,
}

/// <summary>
/// What a handler asks the notifier to send. Text is never in it: <see cref="Args"/> are culture-neutral values (codes, ids, times as
/// UTC ISO text), and the message is rendered at delivery time in the recipient's culture.
/// </summary>
/// <param name="DedupeKey">Idempotence key inside the type's dedupe window (see <c>notify.type.&lt;key&gt;.dedupe_minutes</c>), at most 100 characters.</param>
/// <param name="ScopeRef">For <see cref="NotifyScope.User"/> the user id; for source-driven types the source id (event id, hunt id).</param>
/// <param name="EventUtc">When the thing happens, shown as the message's time and used to judge whether a late send is still useful.</param>
/// <param name="ExpiresUtc">After this a deferred delivery is dropped. Null: the type's TTL (<c>notify.type.&lt;key&gt;.ttl_hours</c>) from now.</param>
public sealed record NotificationIntent(
    string TypeKey,
    string DedupeKey,
    NotifyScope Scope,
    string? ScopeRef,
    IReadOnlyDictionary<string, object?> Args,
    string? Url,
    string? SubjectGovernorId,
    DateTime? EventUtc,
    DateTime? ExpiresUtc
);

public enum NotifyOutcome
{
    /// <summary>A new message row was written.</summary>
    Created,

    /// <summary>The same (type, key) was published inside the dedupe window; nothing was written.</summary>
    Duplicate,

    /// <summary>The type is switched off by the owner; nothing was written.</summary>
    Disabled,
}

public sealed record NotifyResult(NotifyOutcome Outcome, long? MessageId)
{
    public bool Created => Outcome == NotifyOutcome.Created;
}

public enum ChannelKind
{
    /// <summary>Delivered to a signed-in user (in-app inbox, push, later email and bot DMs).</summary>
    User,

    /// <summary>Delivered to an alliance or site channel (Discord webhook now, bots later).</summary>
    Target,
}

public enum SendOutcome
{
    Sent,

    /// <summary>Try again later (network, 429, 5xx).</summary>
    Retry,

    /// <summary>Never retry this delivery.</summary>
    Permanent,

    /// <summary>The endpoint no longer exists (push 404/410): delete it and count the device as skipped.</summary>
    Gone,
}

public sealed record SendResult(SendOutcome Outcome, string? Error = null, TimeSpan? RetryAfter = null)
{
    public static SendResult Sent { get; } = new(SendOutcome.Sent);
}

/// <summary>Text length limits and pacing hints of a channel; the renderer cuts at a word below the limit.</summary>
/// <param name="MaxTitle">0 = no limit.</param>
public sealed record ChannelLimits(int MaxTitle, int MaxBody);

/// <summary>The owner's switches a channel reads to know whether it may send: the master switch and each channel's own.</summary>
public sealed record NotifyChannelSettings(bool MasterEnabled, IReadOnlyDictionary<string, bool> ChannelEnabled)
{
    public bool IsOn(string channelKey) => ChannelEnabled.TryGetValue(channelKey, out var on) && on;
}

/// <summary>The text a channel posts: already in the recipient's culture, cut to the channel's limits.</summary>
/// <param name="Tag">The message's dedupe key, so a repeat replaces the older banner on the device.</param>
public sealed record RenderedMessage(
    string TypeKey,
    string Title,
    string Body,
    string? Url,
    string Culture,
    bool IsRtl,
    string Tag,
    DateTime? EventUtc,
    int Count
);

/// <summary>Where a delivery goes: a user for user channels, a target for target channels.</summary>
/// <param name="ExpiresUtc">When the message stops being worth delivering; push uses it for the TTL header (spec 6.8). Null = no limit.</param>
public sealed record ChannelRecipient(long DeliveryId, long? UserId, long? TargetId, string Culture, string TimeZoneId, DateTime? ExpiresUtc = null);

public interface INotificationChannel
{
    /// <summary><c>inapp</c>, <c>push</c>, <c>discord_webhook</c>, later <c>discord_bot</c>, <c>telegram_bot</c>, <c>email</c>.</summary>
    string Key { get; }

    ChannelKind Kind { get; }

    /// <summary>The owner's switch is on and the channel has what it needs (push needs keys).</summary>
    bool IsAvailable(NotifyChannelSettings s);

    ChannelLimits Limits { get; }

    /// <summary>Sends one rendered message. Never throws for a delivery problem: it answers with the outcome.</summary>
    Task<SendResult> SendAsync(RenderedMessage m, ChannelRecipient r, CancellationToken ct);
}

/// <summary>
/// Implemented by a user channel that needs a registered device (push): the fan-out then creates rows only for users that have one,
/// instead of a "skipped (no device)" row per account.
/// </summary>
public interface IDeviceAwareChannel : INotificationChannel
{
    /// <summary>Of <paramref name="userIds"/>, the ones with at least one device on this channel.</summary>
    Task<IReadOnlySet<long>> UsersWithDeviceAsync(IReadOnlyCollection<long> userIds, CancellationToken ct);
}

/// <summary>One notification type: identity and shape. Every default value (on or off, batch window, lifetime) is a setting.</summary>
/// <param name="FeatureKey">The feature gate a recipient must pass; null means any signed-in user.</param>
/// <param name="ManyBodyKey">Resource key of the body for a merged batch ({count} {items} {more}).</param>
public sealed record NotificationType(
    string Key,
    string Group,
    string? FeatureKey,
    bool AllowsTargets,
    bool UserSelectable,
    string TitleKey,
    string BodyKey,
    string? ManyBodyKey
);

public interface INotificationCatalog
{
    IReadOnlyList<NotificationType> Types { get; }

    NotificationType? Find(string key);
}

public interface INotifier
{
    /// <summary>Writes one message row and returns. Idempotent on (TypeKey, DedupeKey) inside the type's dedupe window.</summary>
    Task<NotifyResult> PublishAsync(NotificationIntent intent, CancellationToken ct = default);

    /// <summary>Deletes the queued and deferred deliveries about a player (a single SQL delete).</summary>
    Task<int> CancelBySubjectAsync(string governorId, CancellationToken ct = default);

    /// <summary>Deletes a user's queued and deferred deliveries of one type, optionally only those about one governor.</summary>
    Task<int> CancelForUserAsync(long userId, string typeKey, string? governorId, CancellationToken ct = default);

    /// <summary>Cancels a message (and so its queued and deferred deliveries) by its dedupe key, for example a cancelled event.</summary>
    Task<int> CancelByDedupeAsync(string typeKey, string dedupeKey, CancellationToken ct = default);

    /// <summary>
    /// Get-or-creates the message for (TypeKey, DedupeKey) with scope User and inserts that user's deliveries with per-recipient
    /// arguments, skipping fan-out. Used by receipts and other one-user types fired in bulk.
    /// </summary>
    Task<NotifyResult> PublishToUserAsync(
        NotificationIntent intent,
        long userId,
        IReadOnlyDictionary<string, object?> recipientArgs,
        CancellationToken ct = default
    );
}

/// <summary>
/// A delivery job found that a target (alliance or site channel) can no longer be reached: the failure is permanent.
/// The owner's "Needs you" feed reads it (S8); nothing in the notifier switches the target off.
/// </summary>
public sealed record NotificationDeliveryFailed(long TargetId, string Error, DateTime OccurredUtc) : IDomainEvent;

/// <summary>Why a delivery was skipped (<c>notification_delivery.skip_reason</c>).</summary>
public static class SkipReasons
{
    public const string Quiet = "quiet";
    public const string Cap = "cap";
    public const string Expired = "expired";
    public const string NoDevice = "no_device";
    public const string OptedOut = "opted_out";
    public const string Off = "off";
    public const string Permanent = "permanent";

    /// <summary>Folded into the single message of a batch.</summary>
    public const string Merged = "merged";
}

/// <summary>The channel keys of the shipped channels.</summary>
public static class ChannelKeys
{
    public const string InApp = "inapp";
    public const string Push = "push";
    public const string DiscordWebhook = "discord_webhook";
}

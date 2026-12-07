using Kingshot_Utils.Settings;
using Microsoft.Extensions.Caching.Memory;

namespace Kingshot_Utils.Features.Notifications;

/// <summary>
/// Writes messages and nothing else: fan-out and delivery are jobs, so a code that reaches thousands of users never slows the request that
/// published it. Publishing is idempotent on (type, key) inside the type's dedupe window.
/// </summary>
public sealed class Notifier(
    NotificationStore store,
    INotificationCatalog catalog,
    NotifyTypeSettings typeSettings,
    NotificationRouting routing,
    IMemoryCache cache,
    TimeProvider time,
    ILogger<Notifier>? logger = null
) : INotifier
{
    public const int MaxKeyLength = 100;
    private static readonly TimeSpan MessageIdMemory = TimeSpan.FromMinutes(10);

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    public async Task<NotifyResult> PublishAsync(NotificationIntent intent, CancellationToken ct = default)
    {
        var (type, cfg) = await PrepareAsync(intent, ct).ConfigureAwait(false);
        if (!cfg.Enabled)
            return new NotifyResult(NotifyOutcome.Disabled, null);

        var now = Now;
        var key = intent.DedupeKey;
        if (await store.LatestForKeyAsync(type.Key, intent.DedupeKey, ct).ConfigureAwait(false) is { } existing)
        {
            // Inside the window (or with no window at all) the earlier message stands; after it, the same key goes out again under a new suffix.
            if (cfg.DedupeMinutes <= 0 || now - existing.CreatedUtc < TimeSpan.FromMinutes(cfg.DedupeMinutes))
                return new NotifyResult(NotifyOutcome.Duplicate, existing.Id);
            key = intent.DedupeKey + "#" + new DateTimeOffset(now).ToUnixTimeSeconds();
        }

        var id = await store
            .InsertMessageAsync(
                type.Key,
                key,
                ScopeName(intent.Scope),
                intent.ScopeRef,
                NotificationJson.Serialize(intent.Args),
                intent.Url,
                intent.SubjectGovernorId,
                intent.EventUtc,
                ExpiresOf(intent, cfg, now),
                "pending",
                now,
                ct
            )
            .ConfigureAwait(false);
        return id is { } created ? new NotifyResult(NotifyOutcome.Created, created) : new NotifyResult(NotifyOutcome.Duplicate, null);
    }

    public async Task<NotifyResult> PublishToUserAsync(
        NotificationIntent intent,
        long userId,
        IReadOnlyDictionary<string, object?> recipientArgs,
        CancellationToken ct = default
    )
    {
        var (type, cfg) = await PrepareAsync(intent, ct).ConfigureAwait(false);
        if (!cfg.Enabled)
            return new NotifyResult(NotifyOutcome.Disabled, null);

        var now = Now;
        var cacheKey = "notify:msg:" + type.Key + "|" + intent.DedupeKey;
        if (!cache.TryGetValue(cacheKey, out long messageId))
        {
            // The shared message carries no subject: the subject (the governor a receipt is about) is per delivery.
            var created = await store
                .InsertMessageAsync(
                    type.Key,
                    intent.DedupeKey,
                    ScopeName(NotifyScope.User),
                    null,
                    NotificationJson.Serialize(intent.Args),
                    intent.Url,
                    null,
                    intent.EventUtc,
                    ExpiresOf(intent, cfg, now),
                    "fanned",
                    now,
                    ct
                )
                .ConfigureAwait(false);
            var found = created ?? await store.FindMessageIdAsync(type.Key, intent.DedupeKey, ct).ConfigureAwait(false);
            if (found is not { } id)
                return new NotifyResult(NotifyOutcome.Duplicate, null);
            messageId = id;
            cache.Set(cacheKey, messageId, MessageIdMemory);
        }

        var settings = await routing.SettingsAsync(ct).ConfigureAwait(false);
        var perUser = await routing
            .ChannelsForAsync(type, cfg, routing.AvailableUserChannels(settings), [userId], ct)
            .ConfigureAwait(false);
        var rows = perUser[userId]
            .Select(c =>
                new DeliveryInsert(
                    messageId,
                    c.Key,
                    userId,
                    null,
                    NotificationJson.Serialize(recipientArgs),
                    intent.SubjectGovernorId,
                    cfg.Priority,
                    now.AddSeconds(cfg.BatchSeconds),
                    now
                )
            )
            .ToList();
        var written = await store.InsertDeliveriesAsync(rows, ct).ConfigureAwait(false);
        return new NotifyResult(written > 0 ? NotifyOutcome.Created : NotifyOutcome.Duplicate, messageId);
    }

    public Task<int> CancelBySubjectAsync(string governorId, CancellationToken ct = default) => store.CancelBySubjectAsync(governorId, ct);

    public Task<int> CancelForUserAsync(long userId, string typeKey, string? governorId, CancellationToken ct = default) =>
        store.CancelForUserAsync(userId, typeKey, governorId, ct);

    public Task<int> CancelByDedupeAsync(string typeKey, string dedupeKey, CancellationToken ct = default) =>
        store.CancelByDedupeAsync(typeKey, dedupeKey, ct);

    private async Task<(NotificationType Type, TypeConfig Cfg)> PrepareAsync(NotificationIntent intent, CancellationToken ct)
    {
        var type = catalog.Find(intent.TypeKey) ?? throw new ArgumentException($"'{intent.TypeKey}' is not a notification type.", nameof(intent));
        if (string.IsNullOrWhiteSpace(intent.DedupeKey) || intent.DedupeKey.Length > MaxKeyLength)
            throw new ArgumentException($"The dedupe key must be 1 to {MaxKeyLength} characters.", nameof(intent));
        if (intent.Url is { Length: > 300 } || (intent.Url is { } u && !u.StartsWith('/')))
            throw new ArgumentException("The link must be a site-relative path of at most 300 characters.", nameof(intent));
        return (type, await typeSettings.GetAsync(type.Key, ct).ConfigureAwait(false));
    }

    /// <summary>The source's own expiry, kept even when it is already past (the message is then dropped as expired); the type's lifetime from now only when none is given.</summary>
    private static DateTime ExpiresOf(NotificationIntent intent, TypeConfig cfg, DateTime now) =>
        intent.ExpiresUtc ?? now.AddHours(cfg.TtlHours);

    public static string ScopeName(NotifyScope scope) =>
        scope switch
        {
            NotifyScope.Users => "users",
            NotifyScope.User => "user",
            NotifyScope.Targets => "targets",
            _ => "owner",
        };
}

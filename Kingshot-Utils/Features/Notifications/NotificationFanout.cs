using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Plans;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Notifications;

/// <summary>One recipient a source-driven type resolves itself (a placed lineup member, a hunt entrant).</summary>
/// <param name="Args">Per-recipient arguments (slot, rank), stored on the delivery.</param>
public sealed record AudienceMember(long UserId, string? SubjectGovernorId = null, IReadOnlyDictionary<string, object?>? Args = null);

/// <summary>
/// For a type whose recipients come from source rows (lineup slots, sign-ups, hunt entries) instead of "everyone with it on": the fan-out
/// asks this for the members, then still applies each member's own choices. One per type key.
/// </summary>
public interface INotificationAudience
{
    string TypeKey { get; }

    Task<IReadOnlyList<AudienceMember>> ResolveAsync(MessageRow message, CancellationToken ct);
}

/// <summary>A channel of a target kind (alliance or site) the message goes to. Resolved by the target feature (Discord webhooks).</summary>
public sealed record TargetRecipient(long TargetId, string Channel, IReadOnlyDictionary<string, object?>? Args = null);

public interface INotificationTargetResolver
{
    Task<IReadOnlyList<TargetRecipient>> ResolveAsync(MessageRow message, NotificationType type, CancellationToken ct);
}

/// <summary>
/// Turns pending messages into delivery rows. Idempotent (a unique key guards every row), so a crash between inserting and marking the
/// message fanned only repeats work. The audience is read in id-ordered pages, so memory stays flat for any number of users.
/// </summary>
public sealed class NotificationFanout(
    NotificationStore store,
    INotificationCatalog catalog,
    NotifyTypeSettings typeSettings,
    NotificationRouting routing,
    FeatureAccessStore access,
    PlanService plans,
    ISettings settings,
    INotifyPrivacy privacy,
    IEnumerable<INotificationAudience> audiences,
    IEnumerable<INotificationTargetResolver> targetResolvers,
    TimeProvider time,
    IServiceScopeFactory scopes,
    ILogger<NotificationFanout>? logger = null
)
{
    private const int FlushAt = 1000;

    private readonly IReadOnlyList<INotificationAudience> _audiences = audiences.ToList();
    private readonly IReadOnlyList<INotificationTargetResolver> _targets = targetResolvers.ToList();

    /// <summary>One pass over the pending messages; returns how many were fanned (or cancelled).</summary>
    public async Task<int> RunOnceAsync(CancellationToken ct)
    {
        if (!await settings.GetAsync(NotifySettings.Enabled, ct).ConfigureAwait(false))
            return 0;
        var batch = await settings.GetAsync(NotifySettings.FanoutBatch, ct).ConfigureAwait(false);
        var pending = await store.PendingAsync(batch, ct).ConfigureAwait(false);
        var done = 0;
        foreach (var message in pending)
        {
            try
            {
                await FanOutAsync(message, ct).ConfigureAwait(false);
                done++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // The message stays pending and is tried again at the next tick; nothing it already wrote is written twice.
                logger?.LogWarning(ex, "Fan-out of notification message {MessageId} failed; it will be tried again", message.Id);
            }
        }

        return done;
    }

    private async Task FanOutAsync(MessageRow message, CancellationToken ct)
    {
        var now = time.GetUtcNow().UtcDateTime;
        if (catalog.Find(message.TypeKey) is not { } type)
        {
            await store.SetMessageStateAsync(message.Id, "cancelled", ct).ConfigureAwait(false);
            return;
        }

        var cfg = await typeSettings.GetAsync(type.Key, ct).ConfigureAwait(false);
        if (!cfg.Enabled || now > message.ExpiresUtc)
        {
            await store.SetMessageStateAsync(message.Id, "cancelled", ct).ConfigureAwait(false);
            return;
        }

        var channelSettings = await routing.SettingsAsync(ct).ConfigureAwait(false);
        var userChannels = routing.AvailableUserChannels(channelSettings);
        var rows = new List<DeliveryInsert>();

        async Task FlushAsync(bool force)
        {
            if (rows.Count >= FlushAt || (force && rows.Count > 0))
            {
                await store.InsertDeliveriesAsync(rows, ct).ConfigureAwait(false);
                rows.Clear();
            }
        }

        switch (message.Scope)
        {
            case "users" or "owner":
                if (await GateAsync(type, message.Scope == "owner", ct).ConfigureAwait(false) is not { } filter)
                {
                    await store.SetMessageStateAsync(message.Id, "cancelled", ct).ConfigureAwait(false);
                    return;
                }

                if (_audiences.FirstOrDefault(a => a.TypeKey == type.Key) is { } audience)
                {
                    var members = await audience.ResolveAsync(message, ct).ConfigureAwait(false);
                    // The feature's gate (owner only, a paid plan) applies to the people a source names as well.
                    if (filter.OwnerOnly || filter.MinPlanRank is not null)
                    {
                        var passing = await store.PassingAsync(filter, members.Select(m => m.UserId).Distinct().ToList(), now, ct).ConfigureAwait(false);
                        members = members.Where(m => passing.Contains(m.UserId)).ToList();
                    }

                    if (filter.PerUserFeature is { } memberFeature)
                    {
                        var allowed = await AllowedAsync(memberFeature, members.Select(m => m.UserId).Distinct().ToList(), ct).ConfigureAwait(false);
                        members = members.Where(m => allowed.Contains(m.UserId)).ToList();
                    }

                    await AddMembersAsync(message, type, cfg, userChannels, members, now, rows, ct).ConfigureAwait(false);
                    await FlushAsync(true).ConfigureAwait(false);
                    break;
                }

                var page = Math.Clamp(await settings.GetAsync(NotifySettings.FanoutPageSize, ct).ConfigureAwait(false), 50, 5000);
                var activeDays = await settings.GetAsync(NotifySettings.FanoutInAppActiveDays, ct).ConfigureAwait(false);
                // "Code expiring" goes only to people who have not claimed it; the message's source id is the code.
                long? unclaimedCode = type.Key == NotifyTypes.GiftCodeExpiring && long.TryParse(message.ScopeRef, out var codeId) ? codeId : null;
                var suppress = type.Key == NotifyTypes.GiftCodeNew && await settings.GetAsync(NotifySettings.GiftCodeSuppressWhenAutoClaim, ct).ConfigureAwait(false);
                foreach (var channel in userChannels)
                {
                    // Broadcast in-app rows only for users seen lately: someone away for weeks finds nothing they missed. Other channels have no such limit.
                    var f = filter with
                    {
                        SeenSince = channel.Key == ChannelKeys.InApp && activeDays > 0 ? now.AddDays(-activeDays) : null,
                        ExcludeAutoRedeem = suppress,
                        ExcludeClaimedCodeId = unclaimedCode,
                    };
                    long after = 0;
                    while (true)
                    {
                        var ids = await store.UserPageAsync(f, after, page, now, ct).ConfigureAwait(false);
                        if (ids.Count == 0)
                            break;
                        after = ids[^1];
                        var gated = f.PerUserFeature is { } pageFeature ? (await AllowedAsync(pageFeature, ids, ct).ConfigureAwait(false)).ToList() : ids;
                        var eligible = await EligibleAsync(type, cfg, channel, gated, ct).ConfigureAwait(false);
                        foreach (var id in eligible)
                            rows.Add(new DeliveryInsert(message.Id, channel.Key, id, null, null, message.SubjectGovernorId, cfg.Priority, now.AddSeconds(cfg.BatchSeconds), now));
                        await FlushAsync(false).ConfigureAwait(false);
                        if (ids.Count < page)
                            break;
                    }
                }

                await FlushAsync(true).ConfigureAwait(false);
                break;

            case "user":
                if (long.TryParse(message.ScopeRef, out var userId) && await store.UserExistsAsync(userId, ct).ConfigureAwait(false))
                {
                    var single = new AudienceMember(userId, message.SubjectGovernorId);
                    await AddMembersAsync(message, type, cfg, userChannels, [single], now, rows, ct).ConfigureAwait(false);
                    await FlushAsync(true).ConfigureAwait(false);
                }

                break;

            case "targets":
                if (cfg.AllowsTargets)
                {
                    // A message about one player never goes to an alliance or site channel.
                    var available = routing.Channels.Where(c => c.Kind == ChannelKind.Target && c.IsAvailable(channelSettings)).Select(c => c.Key).ToHashSet();
                    if (message.SubjectGovernorId is null)
                        foreach (var resolver in _targets)
                        foreach (var t in await resolver.ResolveAsync(message, type, ct).ConfigureAwait(false))
                            if (available.Contains(t.Channel))
                                rows.Add(new DeliveryInsert(message.Id, t.Channel, null, t.TargetId, NotificationJson.Serialize(t.Args), null, cfg.Priority, now.AddSeconds(cfg.BatchSeconds), now));
                    await FlushAsync(true).ConfigureAwait(false);
                }

                break;
        }

        await store.SetMessageStateAsync(message.Id, "fanned", ct).ConfigureAwait(false);
    }

    /// <summary>The users of the page who have the type on for the channel (and, for a device channel, a device).</summary>
    private async Task<IEnumerable<long>> EligibleAsync(NotificationType type, TypeConfig cfg, INotificationChannel channel, IReadOnlyList<long> ids, CancellationToken ct)
    {
        var chosen = await routing.ChannelsForAsync(type, cfg, [channel], ids, ct).ConfigureAwait(false);
        var on = ids.Where(id => chosen[id].Count > 0).ToList();
        if (on.Count > 0 && channel is IDeviceAwareChannel devices)
        {
            var withDevice = await devices.UsersWithDeviceAsync(on, ct).ConfigureAwait(false);
            on = on.Where(withDevice.Contains).ToList();
        }

        return on;
    }

    private async Task AddMembersAsync(
        MessageRow message,
        NotificationType type,
        TypeConfig cfg,
        IReadOnlyList<INotificationChannel> userChannels,
        IReadOnlyList<AudienceMember> members,
        DateTime now,
        List<DeliveryInsert> rows,
        CancellationToken ct
    )
    {
        if (members.Count == 0)
            return;
        var optedOut = await privacy
            .OptedOutAsync(members.Select(m => m.SubjectGovernorId).OfType<string>().ToList(), ct)
            .ConfigureAwait(false);
        var kept = members.Where(m => m.SubjectGovernorId is null || !optedOut.Contains(m.SubjectGovernorId)).ToList();
        var ids = kept.Select(m => m.UserId).Distinct().ToList();
        var chosen = await routing.ChannelsForAsync(type, cfg, userChannels, ids, ct).ConfigureAwait(false);
        foreach (var m in kept)
        foreach (var channel in chosen[m.UserId])
        {
            if (channel is IDeviceAwareChannel devices && !(await devices.UsersWithDeviceAsync([m.UserId], ct).ConfigureAwait(false)).Contains(m.UserId))
                continue;
            rows.Add(
                new DeliveryInsert(
                    message.Id,
                    channel.Key,
                    m.UserId,
                    null,
                    m.Args is null ? null : NotificationJson.Serialize(m.Args),
                    m.SubjectGovernorId,
                    cfg.Priority,
                    now.AddSeconds(cfg.BatchSeconds),
                    now
                )
            );
        }
    }

    /// <summary>
    /// The audience filter for the type's feature gate, in the grammar <see cref="AccessService"/> reads (<see cref="FeatureAudience"/>).
    /// Every recipient is signed in, so everyone, preview and signed-in need no check; owner is the owner role; a legacy <c>plan:x</c> is a
    /// rank test. Verified and officer (with or without a plan suffix) depend on each user's verification and role, so each candidate is
    /// asked of the access service itself. Null means nobody (the feature is off).
    /// </summary>
    private async Task<AudienceFilter?> GateAsync(NotificationType type, bool ownerScope, CancellationToken ct)
    {
        var open = new AudienceFilter(null, ownerScope, null, false);
        if (type.FeatureKey is not { } feature)
            return open;
        var all = await access.GetAllAsync(ct).ConfigureAwait(false);
        if (!all.TryGetValue(feature, out var text))
            return open;
        var audience = FeatureAudience.ParseOrOwner(text);
        switch (audience.Level)
        {
            case AudienceLevel.Off:
                return null;
            case AudienceLevel.Everyone or AudienceLevel.Preview or AudienceLevel.SignedIn:
                return open; // the level already lets any signed-in user in, so a plan suffix adds nobody
            case AudienceLevel.Verified or AudienceLevel.Officer:
                return open with { PerUserFeature = feature };
        }

        // Owner, alone or as the legacy owner-or-plan audience.
        if (audience.PlanKey is { } planKey)
        {
            var plan = (await plans.ListAsync(ct).ConfigureAwait(false)).FirstOrDefault(p => string.Equals(p.Key, planKey, StringComparison.Ordinal));
            // A plan that no longer exists fails closed: owner only (the same rule the access service applies).
            return plan is null ? open with { OwnerOnly = true } : open with { MinPlanRank = plan.Rank };
        }

        return open with { OwnerOnly = true };
    }

    /// <summary>The users the access service lets use <paramref name="feature"/>, each judged from their own Me context.</summary>
    private async Task<HashSet<long>> AllowedAsync(string feature, IReadOnlyList<long> ids, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var gate = scope.ServiceProvider.GetRequiredService<IAccessService>();
        var me = scope.ServiceProvider.GetRequiredService<Kingshot_Utils.Features.Me.IMeAccessor>();
        // The owner role is always in, as it is for the access service (a Me context built for a user id is a member's).
        var allowed = new HashSet<long>(await store.PassingAsync(new AudienceFilter(null, true, null, false), ids, time.GetUtcNow().UtcDateTime, ct).ConfigureAwait(false));
        foreach (var id in ids.Where(i => !allowed.Contains(i)))
        {
            if (await gate.GateForAsync(feature, await me.ForUserAsync(id, ct).ConfigureAwait(false), ct).ConfigureAwait(false) is FeatureGate.Allowed)
                allowed.Add(id);
        }

        return allowed;
    }
}

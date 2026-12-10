using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Notifications.Push;

/// <summary>
/// The push channel (spec 6.8): one message goes to every device the user has made for the current VAPID key. It is sent when at least one
/// device accepted it. A device the push service says is gone (404, 410) is deleted at once; other failures only count.
/// The owner's switch, quiet hours, daily cap, batching and retry are the notifier core's; this class only delivers.
/// </summary>
public sealed class PushChannel(IWebPushSender sender, PushSubscriptionStore store, PushKeyService keys, ISettings settings, TimeProvider time)
    : IDeviceAwareChannel
{
    public string Key => ChannelKeys.Push;

    public ChannelKind Kind => ChannelKind.User;

    public ChannelLimits Limits => new(settings.Current(NotifySettings.PushMaxTitle), settings.Current(NotifySettings.PushMaxBody));

    /// <summary>On, and the site has working keys (a channel with no keys shows "needs setup" in admin and receives nothing).</summary>
    public bool IsAvailable(NotifyChannelSettings s) => s.IsOn(Key) && keys.Current() is not null;

    public Task<IReadOnlySet<long>> UsersWithDeviceAsync(IReadOnlyCollection<long> userIds, CancellationToken ct) => store.UsersWithDeviceAsync(userIds, ct);

    public async Task<SendResult> SendAsync(RenderedMessage m, ChannelRecipient r, CancellationToken ct)
    {
        if (r.UserId is not { } userId)
            return new SendResult(SendOutcome.Permanent, "no user");
        var outcome = await SendToUserAsync(userId, m, ct, r.ExpiresUtc).ConfigureAwait(false);
        return outcome.Result;
    }

    /// <summary>The TTL header (spec 6.8): <c>min(message expiry, notify.push.max_ttl_seconds)</c>, never below zero.</summary>
    public static int Ttl(int maxSeconds, DateTime? expiresUtc, DateTime nowUtc)
    {
        if (expiresUtc is not { } expires)
            return maxSeconds;
        var left = (expires - nowUtc).TotalSeconds;
        return left <= 0 ? 0 : (int)Math.Min(maxSeconds, Math.Ceiling(left));
    }

    /// <summary>Sends to all of a user's devices and says how many took it. Used by the delivery job and by "Send a test".</summary>
    public async Task<(SendResult Result, int Accepted, int Devices)> SendToUserAsync(long userId, RenderedMessage m, CancellationToken ct, DateTime? expiresUtc = null)
    {
        var targets = await store.TargetsAsync(userId, ct).ConfigureAwait(false);
        if (targets.Count == 0)
            return (new SendResult(SendOutcome.Gone, "no device"), 0, 0);

        var payload = PushPayload.Build(m, time.GetUtcNow());
        var ttl = Ttl(settings.Current(NotifySettings.PushMaxTtlSeconds), expiresUtc, time.GetUtcNow().UtcDateTime);
        var urgency = settings.Current(NotifySettings.PushUrgency);
        var topic = PushPayload.Topic(m.Tag);

        var accepted = 0;
        SendResult? retry = null;
        SendResult? permanent = null;
        foreach (var target in targets)
        {
            var result = await sender.SendAsync(new PushRequest(target, payload, ttl, urgency, topic), ct).ConfigureAwait(false);
            switch (result.Outcome)
            {
                case SendOutcome.Sent:
                    accepted++;
                    await store.MarkOkAsync(target.Id, ct).ConfigureAwait(false);
                    break;
                case SendOutcome.Gone:
                    await store.DeleteAsync(target.Id, ct).ConfigureAwait(false);
                    break;
                case SendOutcome.Retry:
                    retry = retry is null || (result.RetryAfter ?? TimeSpan.Zero) > (retry.RetryAfter ?? TimeSpan.Zero) ? result : retry;
                    await store.MarkFailedAsync(target.Id, ct).ConfigureAwait(false);
                    break;
                default:
                    permanent ??= result;
                    await store.MarkFailedAsync(target.Id, ct).ConfigureAwait(false);
                    break;
            }
        }

        if (accepted > 0)
            return (SendResult.Sent, accepted, targets.Count);
        if (retry is not null)
            return (retry, 0, targets.Count);
        if (permanent is not null)
            return (permanent, 0, targets.Count);
        return (new SendResult(SendOutcome.Gone, "all devices gone"), 0, targets.Count);
    }
}

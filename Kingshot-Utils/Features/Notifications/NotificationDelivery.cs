using System.Text.Json;
using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Notifications;

/// <summary>
/// Sends the deliveries that are due, claimed first (<see cref="NotificationStore.ClaimDueAsync"/>) so each row is sent by one pass only.
/// Per row: expiry, channel switch, opt-out and quiet hours. Then rows of one user, channel and type that are due together are one group: the daily cap is checked for the group, a type that batches merges the group into one message, and the
/// message is rendered and sent. Every outcome is recorded; nothing here ever switches a channel or a target off.
/// </summary>
public sealed class NotificationDelivery(
    NotificationStore store,
    NotificationRouting routing,
    NotifyTypeSettings typeSettings,
    INotificationRenderer renderer,
    INotifyPrivacy privacy,
    INotificationCatalog catalog,
    ISettings settings,
    ISiteSettingsService siteSettings,
    IDomainEventPublisher events,
    TimeProvider time,
    ILogger<NotificationDelivery>? logger = null
)
{
    /// <summary>The longest error text kept on a row; channels answer with a short reason, never the exception text (it can hold an address).</summary>
    public const int MaxErrorLength = 200;

    /// <summary>What one pass decided, written back in a few statements.</summary>
    private sealed class Outcomes
    {
        public Dictionary<string, List<long>> Skipped { get; } = new(StringComparer.Ordinal);
        public List<long> Sent { get; } = [];
        public Dictionary<long, string> MergedArgs { get; } = [];
        public List<(long Id, DateTime At)> Deferred { get; } = [];
        public List<(long Id, string Status, int Attempts, DateTime? At, string? Error, string? Reason)> Changes { get; } = [];

        public void Skip(string reason, long id)
        {
            if (!Skipped.TryGetValue(reason, out var list))
                Skipped[reason] = list = [];
            list.Add(id);
        }
    }

    /// <summary>One pass over the due deliveries; returns how many rows it looked at.</summary>
    public async Task<int> RunOnceAsync(CancellationToken ct)
    {
        if (!await settings.GetAsync(NotifySettings.Enabled, ct).ConfigureAwait(false))
            return 0;
        var now = time.GetUtcNow().UtcDateTime;
        var batch = await settings.GetAsync(NotifySettings.DeliveryBatch, ct).ConfigureAwait(false);
        // The rows are claimed before anything is sent, so a pass running beside this one never sends them too. The lease outlasts the
        // slowest possible pass (every row of the batch waiting out the HTTP timeout); it only matters when a pass dies mid-way.
        var lease = TimeSpan.FromSeconds((double)batch * await settings.GetAsync(NotifySettings.HttpTimeoutSeconds, ct).ConfigureAwait(false));
        var due = await store.ClaimDueAsync(now, batch, now + lease, ct).ConfigureAwait(false);
        if (due.Count == 0)
            return 0;

        var site = await siteSettings.GetAsync(ct).ConfigureAwait(false);
        var channelSettings = await routing.SettingsAsync(ct).ConfigureAwait(false);
        var users = await store.UserInfoAsync(due.Where(d => d.UserId is not null).Select(d => d.UserId!.Value).Distinct().ToList(), ct).ConfigureAwait(false);
        var optedOut = await privacy.OptedOutAsync(due.Select(d => d.SubjectGovernorId).OfType<string>().ToList(), ct).ConfigureAwait(false);
        var configs = new Dictionary<string, TypeConfig>(StringComparer.Ordinal);
        var outcomes = new Outcomes();
        var survivors = new List<DueDelivery>();

        foreach (var d in due)
        {
            if (!configs.TryGetValue(d.TypeKey, out var cfg))
                configs[d.TypeKey] = cfg = await typeSettings.GetAsync(d.TypeKey, ct).ConfigureAwait(false);
            var channel = routing.Find(d.Channel);
            var user = d.UserId is { } id && users.TryGetValue(id, out var found) ? found : null;

            if (now > d.ExpiresUtc)
                outcomes.Skip(SkipReasons.Expired, d.Id);
            else if (channel is null || !channel.IsAvailable(channelSettings) || !cfg.Enabled || user is { Banned: true } || (channel.Kind == ChannelKind.User && user is null))
                outcomes.Skip(SkipReasons.Off, d.Id);
            else if (d.SubjectGovernorId is { } g && optedOut.Contains(g))
                outcomes.Skip(SkipReasons.OptedOut, d.Id);
            else if (channel.Kind == ChannelKind.User && channel.Key != ChannelKeys.InApp && !cfg.IgnoresQuiet && QuietEnd(user, site, now) is { } end)
                outcomes.Deferred.Add((d.Id, end));
            else
                survivors.Add(d);
        }

        var sentToday = await SentTodayAsync(survivors, now, ct).ConfigureAwait(false);
        var inTick = new Dictionary<(long, string), int>();
        // A row about a target has no user: it is its own group.
        foreach (var group in survivors.GroupBy(d => (d.UserId ?? -d.Id, d.Channel, d.TypeKey)))
        {
            var rows = group.OrderBy(d => d.Id).ToList();
            var channel = routing.Find(rows[0].Channel)!;
            var type = catalog.Find(rows[0].TypeKey);
            var cfg = configs[rows[0].TypeKey];

            var merge = rows.Count > 1 && cfg.BatchSeconds > 0 && type?.ManyBodyKey is not null && channel.Kind == ChannelKind.User;
            // The daily cap counts outgoing messages: one for a merged batch, one for each row that is sent alone.
            if (merge)
                await SendCappedAsync(rows, channel, sentToday, inTick, users, site, outcomes, now, ct).ConfigureAwait(false);
            else
                foreach (var row in rows)
                    await SendCappedAsync([row], channel, sentToday, inTick, users, site, outcomes, now, ct).ConfigureAwait(false);
        }

        await WriteAsync(outcomes, now, ct).ConfigureAwait(false);
        return due.Count;
    }

    private async Task SendCappedAsync(
        List<DueDelivery> group,
        INotificationChannel channel,
        Dictionary<string, (int Cap, IReadOnlyDictionary<long, int> Sent)> sentToday,
        Dictionary<(long, string), int> inTick,
        IReadOnlyDictionary<long, UserDeliveryInfo> users,
        SiteSettings site,
        Outcomes outcomes,
        DateTime now,
        CancellationToken ct
    )
    {
        if (group[0].UserId is { } uid && sentToday.TryGetValue(channel.Key, out var counts) && counts.Cap > 0)
        {
            var used = counts.Sent.GetValueOrDefault(uid) + inTick.GetValueOrDefault((uid, channel.Key));
            if (used >= counts.Cap)
            {
                foreach (var r in group)
                    outcomes.Skip(SkipReasons.Cap, r.Id);
                return;
            }

            inTick[(uid, channel.Key)] = inTick.GetValueOrDefault((uid, channel.Key)) + 1;
        }

        await SendGroupAsync(group, channel, users, site, outcomes, now, ct).ConfigureAwait(false);
    }

    private static DateTime? QuietEnd(UserDeliveryInfo? user, SiteSettings site, DateTime now) =>
        user is { QuietEnabled: true, QuietStartMin: { } s, QuietEndMin: { } e } ? QuietHours.DeferUntil(now, user.TimeZoneId, site.MeDefaultTimeZone, s, e) : null;

    /// <summary>Per channel with a daily cap: the cap and how many each user was sent in the last 24 hours.</summary>
    private async Task<Dictionary<string, (int Cap, IReadOnlyDictionary<long, int> Sent)>> SentTodayAsync(IReadOnlyList<DueDelivery> survivors, DateTime now, CancellationToken ct)
    {
        var result = new Dictionary<string, (int, IReadOnlyDictionary<long, int>)>(StringComparer.Ordinal);
        foreach (var channelKey in survivors.Where(d => d.UserId is not null && d.Channel != ChannelKeys.InApp).Select(d => d.Channel).Distinct())
        {
            var key = NotifySettings.CapKey(channelKey);
            if (SettingsCatalog.TryFind(key) is null)
                continue;
            var cap = await settings.GetAsync(new SettingKey<int>(key), ct).ConfigureAwait(false);
            if (cap <= 0)
                continue;
            var ids = survivors.Where(d => d.Channel == channelKey && d.UserId is not null).Select(d => d.UserId!.Value).Distinct().ToList();
            result[channelKey] = (cap, await store.SentCountsAsync(channelKey, ids, now.AddHours(-24), ct).ConfigureAwait(false));
        }

        return result;
    }

    /// <summary>
    /// Renders and sends one message for <paramref name="group"/> (more than one row when merged), then records the outcome on every row.
    /// A merged group is sent through its first row; if that fails, every row of the group gets the same outcome, so a retry never splits it.
    /// </summary>
    private async Task SendGroupAsync(
        List<DueDelivery> group,
        INotificationChannel channel,
        IReadOnlyDictionary<long, UserDeliveryInfo> users,
        SiteSettings site,
        Outcomes outcomes,
        DateTime now,
        CancellationToken ct
    )
    {
        var carrier = group[0];
        var user = carrier.UserId is { } uid && users.TryGetValue(uid, out var u) ? u : null;
        var culture = NotifyCultures.For(user?.Culture, site);
        var zone = QuietHours.Zone(user?.TimeZoneId) is not null ? user!.TimeZoneId! : site.MeDefaultTimeZone;
        var args = NotificationJson.Read(carrier.MessageArgs);
        foreach (var (k, v) in NotificationJson.Read(carrier.DeliveryArgs))
            args[k] = v;
        args = NotifyArgs.ForChannel(channel.Key, args);
        var items = group.SelectMany(g => ItemsOf(g)).ToList();
        var count = group.Count > 1 ? group.Count : int.TryParse(args.GetValueOrDefault("count"), out var c) && c > 1 ? c : 1;
        if (group.Count == 1 && count > 1 && NotificationJson.ReadItems(carrier.DeliveryArgs, "items") is { Count: > 0 } stored)
            items = stored;

        // Push hides the details on the lock screen when the user asked; the inbox keeps the real text.
        // A user who never saved the switch follows the owner's default; a saved choice (on or off) wins.
        var hide = channel.Key == ChannelKeys.Push
            && (user?.HideDetails ?? await settings.GetAsync(NotifySettings.PushHideDetailsDefault, ct).ConfigureAwait(false));
        SendResult result;
        try
        {
            var message = await renderer
                .RenderAsync(new RenderRequest(carrier.TypeKey, carrier.DedupeKey, args, items, count, carrier.Url, carrier.EventUtc, culture, zone, channel.Limits, hide, site.NameFor(culture)), ct)
                .ConfigureAwait(false);
            result = await channel.SendAsync(message, new ChannelRecipient(carrier.Id, carrier.UserId, carrier.TargetId, culture, zone, group.Min(g => g.ExpiresUtc)), ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Only the exception's type is kept: an HTTP exception's message can carry the address (a webhook token, a push endpoint).
            logger?.LogWarning("Delivery {DeliveryId} on {Channel} failed with {Error}", carrier.Id, channel.Key, ex.GetType().Name);
            result = new SendResult(SendOutcome.Retry, ex.GetType().Name);
        }

        switch (result.Outcome)
        {
            case SendOutcome.Sent:
                outcomes.Sent.Add(carrier.Id);
                if (group.Count > 1)
                {
                    outcomes.MergedArgs[carrier.Id] = JsonSerializer.Serialize(new Dictionary<string, object?> { ["count"] = group.Count, ["items"] = items });
                    foreach (var other in group.Where(g => g.Id != carrier.Id))
                        outcomes.Skip(SkipReasons.Merged, other.Id);
                }

                break;
            case SendOutcome.Gone:
                foreach (var r in group)
                    outcomes.Skip(SkipReasons.NoDevice, r.Id);
                break;
            case SendOutcome.Permanent:
                foreach (var r in group)
                    outcomes.Changes.Add((r.Id, "failed", r.Attempts + 1, null, Clean(result.Error), SkipReasons.Permanent));
                await AnnounceFailureAsync(channel, carrier, result.Error, now, ct).ConfigureAwait(false);
                break;
            default:
                await RetryAsync(group, channel, carrier, result, outcomes, now, ct).ConfigureAwait(false);
                break;
        }
    }

    private async Task RetryAsync(List<DueDelivery> group, INotificationChannel channel, DueDelivery carrier, SendResult result, Outcomes outcomes, DateTime now, CancellationToken ct)
    {
        var delays = await settings.GetAsync(NotifySettings.RetryDelaysMinutes, ct).ConfigureAwait(false);
        var maxAttempts = await settings.GetAsync(NotifySettings.RetryMaxAttempts, ct).ConfigureAwait(false);
        var attempts = carrier.Attempts + 1;
        if (attempts >= maxAttempts)
        {
            foreach (var r in group)
                outcomes.Changes.Add((r.Id, "failed", attempts, null, Clean(result.Error ?? "retries used up"), null));
            await AnnounceFailureAsync(channel, carrier, result.Error ?? "retries used up", now, ct).ConfigureAwait(false);
            return;
        }

        var delay = TimeSpan.FromMinutes(delays.Count == 0 ? 5 : delays[Math.Min(attempts - 1, delays.Count - 1)]);
        if (result.RetryAfter is { } after && after > delay)
            delay = after;
        foreach (var r in group)
            outcomes.Changes.Add((r.Id, "deferred", attempts, now + delay, Clean(result.Error), null));
    }

    /// <summary>A target that cannot be reached for good is reported (the owner's "Needs you" feed); the notifier itself never switches it off.</summary>
    private async Task AnnounceFailureAsync(INotificationChannel channel, DueDelivery row, string? error, DateTime now, CancellationToken ct)
    {
        if (channel.Kind != ChannelKind.Target || row.TargetId is not { } targetId)
            return;
        try
        {
            await events.PublishAsync(new NotificationDeliveryFailed(targetId, Clean(error) ?? "failed", now), ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogWarning(ex, "Announcing the failed target {TargetId} did not work", targetId);
        }
    }

    private static List<string> ItemsOf(DueDelivery d)
    {
        var items = NotificationJson.ReadItems(d.DeliveryArgs, "item");
        return items.Count > 0 ? items : NotificationJson.ReadItems(d.MessageArgs, "item");
    }

    private static string? Clean(string? error) => error is null ? null : error.Length <= MaxErrorLength ? error : error[..MaxErrorLength];

    private async Task WriteAsync(Outcomes o, DateTime now, CancellationToken ct)
    {
        foreach (var (reason, ids) in o.Skipped)
            await store.SetStatusAsync(ids, "skipped", reason, null, null, null, null, null, ct).ConfigureAwait(false);
        await store.SetStatusAsync(o.Sent.Where(id => !o.MergedArgs.ContainsKey(id)).ToList(), "sent", null, now, null, null, null, null, ct).ConfigureAwait(false);
        foreach (var (id, argsJson) in o.MergedArgs)
            await store.SetStatusAsync([id], "sent", null, now, null, null, null, argsJson, ct).ConfigureAwait(false);
        foreach (var byTime in o.Deferred.GroupBy(d => d.At))
            await store.SetStatusAsync(byTime.Select(d => d.Id).ToList(), "deferred", SkipReasons.Quiet, null, null, null, byTime.Key, null, ct).ConfigureAwait(false);
        foreach (var (id, status, attempts, at, error, reason) in o.Changes)
            await store.SetStatusAsync([id], status, reason, null, error, attempts, at, null, ct).ConfigureAwait(false);
    }
}

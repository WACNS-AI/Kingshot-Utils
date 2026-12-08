using System.Globalization;
using Kingshot_Utils.Paging;
using Kingshot_Utils.Settings;
using Microsoft.Extensions.Caching.Memory;

namespace Kingshot_Utils.Features.Notifications;

/// <summary>One line of the inbox, already in the reader's language and time zone.</summary>
/// <param name="Url">The site-relative page the alert is about; null when it has none.</param>
public sealed record InboxItem(long Id, string TypeKey, string Title, string Body, string? Url, bool Unread, DateTime CreatedUtc);

public sealed record InboxPage(KeysetPage<InboxItem> Page, int Unread);

/// <summary>How many unread inbox items a user has (the number beside "Notifications" in the account menu), cached for a short while.</summary>
public interface IInboxCounter
{
    Task<int> UnreadAsync(long userId, CancellationToken ct = default);

    /// <summary>Drops the cached number of a user, so the next read counts again (after marking read, or when a delivery lands).</summary>
    void Forget(long userId);
}

public sealed class InboxCounter(InboxStore store, ISettings settings, IMemoryCache cache) : IInboxCounter
{
    private static string Key(long userId) => "notify:unread:" + userId.ToString(CultureInfo.InvariantCulture);

    public async Task<int> UnreadAsync(long userId, CancellationToken ct = default)
    {
        var seconds = await settings.GetAsync(NotifySettings.InboxCountCacheSeconds, ct).ConfigureAwait(false);
        if (seconds > 0 && cache.TryGetValue(Key(userId), out int cached))
            return cached;
        var count = await store.UnreadCountAsync(userId, ct).ConfigureAwait(false);
        if (seconds > 0)
            cache.Set(Key(userId), count, TimeSpan.FromSeconds(seconds));
        return count;
    }

    public void Forget(long userId) => cache.Remove(Key(userId));
}

/// <summary>Reads a user's inbox and turns each stored entry into text in the reader's language, the same way the channels render a message.</summary>
public sealed class InboxService(
    InboxStore store,
    INotificationRenderer renderer,
    ISiteSettingsService site,
    ISettings settings,
    IInboxCounter counter,
    TimeProvider time
)
{
    public async Task<InboxPage> PageAsync(
        long userId,
        string? before,
        string? after,
        CultureInfo culture,
        string timeZoneId,
        CancellationToken ct
    )
    {
        var size = Math.Clamp(await settings.GetAsync(NotifySettings.InboxPageSize, ct).ConfigureAwait(false), 1, PageRequest.MaxSize);
        var page = await store.PageAsync(userId, KeysetRequest.From(before, after, size), ct).ConfigureAwait(false);
        var siteName = (await site.GetAsync(ct).ConfigureAwait(false)).NameFor(culture.Name);
        var items = new List<InboxItem>(page.Items.Count);
        foreach (var row in page.Items)
            items.Add(await RenderAsync(row, culture, timeZoneId, siteName, ct).ConfigureAwait(false));
        var unread = await counter.UnreadAsync(userId, ct).ConfigureAwait(false);
        return new InboxPage(page.With<InboxItem>(items), unread);
    }

    private async Task<InboxItem> RenderAsync(InboxRow row, CultureInfo culture, string timeZoneId, string siteName, CancellationToken ct)
    {
        var args = NotificationJson.Read(row.MessageArgs);
        foreach (var (k, v) in NotificationJson.Read(row.DeliveryArgs))
            args[k] = v;
        args = NotifyArgs.ForChannel(ChannelKeys.InApp, args);
        var count =
            int.TryParse(args.GetValueOrDefault("count"), NumberStyles.None, CultureInfo.InvariantCulture, out var c) && c > 1 ? c : 1;
        var items = NotificationJson.ReadItems(row.DeliveryArgs, "items");
        if (items.Count == 0)
        {
            items = NotificationJson.ReadItems(row.DeliveryArgs, "item");
            if (items.Count == 0)
                items = NotificationJson.ReadItems(row.MessageArgs, "item");
        }

        var message = await renderer
            .RenderAsync(
                new RenderRequest(
                    row.TypeKey,
                    row.DedupeKey,
                    args,
                    items,
                    count,
                    row.Url,
                    row.EventUtc,
                    culture.Name,
                    timeZoneId,
                    new ChannelLimits(0, 0),
                    false,
                    siteName
                ),
                ct
            )
            .ConfigureAwait(false);
        return new InboxItem(row.Id, row.TypeKey, message.Title, message.Body, SafeUrl(row.Url), row.ReadUtc is null, row.CreatedUtc);
    }

    /// <summary>Only a site-relative address is offered as a link (a stored address is trusted no further than that).</summary>
    public static string? SafeUrl(string? url) =>
        !string.IsNullOrWhiteSpace(url) && url.Length <= 300 && url[0] == '/' && (url.Length == 1 || (url[1] != '/' && url[1] != (char)92))
            ? url
            : null;

    /// <summary>Marks one item read and returns the address it points to (null when it has none or is not this user's).</summary>
    public async Task<string?> OpenAsync(long userId, long id, CancellationToken ct)
    {
        var row = await store.FindAsync(userId, id, ct).ConfigureAwait(false);
        if (row is null)
            return null;
        await store.MarkReadAsync(userId, id, time.GetUtcNow().UtcDateTime, ct).ConfigureAwait(false);
        counter.Forget(userId);
        return SafeUrl(row.Url);
    }

    public async Task MarkReadAsync(long userId, long id, CancellationToken ct)
    {
        await store.MarkReadAsync(userId, id, time.GetUtcNow().UtcDateTime, ct).ConfigureAwait(false);
        counter.Forget(userId);
    }

    public async Task MarkAllReadAsync(long userId, CancellationToken ct)
    {
        await store.MarkAllReadAsync(userId, time.GetUtcNow().UtcDateTime, ct).ConfigureAwait(false);
        counter.Forget(userId);
    }
}

using Kingshot_Utils.Admin;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Features.Notifications.Controllers;

/// <summary>
/// The owner's Notifications pages: Channels (one card per registered channel, with its switch, status and 24-hour counts, then the
/// notifier's own settings) and Alert types (every type's defaults, and the global alert rules). Saving goes through the generic settings
/// group form (<c>/admin/settings/group/{group}</c>, owner only); only the per-row reset is posted here.
/// </summary>
[Route("admin/notifications")]
[Authorize(Policy = AdminAuth.StaffPolicy)]
public sealed class AdminNotificationsController(NotificationRouting routing, NotificationStore store, ISettings settings, TimeProvider time) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Channels(CancellationToken ct)
    {
        var channelSettings = await routing.SettingsAsync(ct);
        var counts = (await store.CountsSinceAsync(time.GetUtcNow().UtcDateTime.AddHours(-24), ct)).ToDictionary(c => c.Channel);
        var errors = await store.LastErrorsAsync(ct);
        var cards = routing
            .Channels.Select(c =>
            {
                var on = channelSettings.IsOn(c.Key);
                var status = !on ? "off" : c.IsAvailable(channelSettings) ? "ready" : "setup";
                counts.TryGetValue(c.Key, out var n);
                errors.TryGetValue(c.Key, out var err);
                return new ChannelCard(c.Key, on, status, n?.Sent ?? 0, n?.Failed ?? 0, n?.Skipped ?? 0, n?.Queued ?? 0, err.Error, err.Error is null ? null : err.Utc);
            })
            .ToList();
        return View(new ChannelsPage(channelSettings.MasterEnabled, cards));
    }

    [HttpGet("types")]
    public async Task<IActionResult> Types(CancellationToken ct)
    {
        var typeSettings = new NotifyTypeSettings(settings);
        var changed = (await settings.ListAsync(NotifySettings.TypesGroup, null, ct)).Where(s => s.Modified).Select(s => s.Def.Key).ToList();
        var rows = new List<TypeRow>();
        foreach (var type in NotificationCatalog.All)
        {
            var prefix = "notify.type." + type.Key + ".";
            rows.Add(new TypeRow(type, await typeSettings.GetAsync(type.Key, ct), changed.Any(k => k.StartsWith(prefix, StringComparison.Ordinal))));
        }

        return View(new TypesPage(rows));
    }

    /// <summary>Puts every setting of one type back to its default.</summary>
    [HttpPost("types/{key}/reset")]
    [Authorize(Policy = AdminAuth.OwnerPolicy)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Reset(string key, CancellationToken ct)
    {
        if (NotificationCatalog.All.All(t => t.Key != key))
            return NotFound();
        foreach (var field in NotifySettings.Fields.All)
            await settings.ResetAsync(NotifySettings.TypeKey(key, field), "owner", ct);
        return Redirect("/admin/notifications/types?done=reset");
    }
}

public sealed record ChannelCard(string Key, bool Enabled, string Status, int Sent, int Failed, int Skipped, int Queued, string? LastError, DateTime? LastErrorUtc);

public sealed record ChannelsPage(bool MasterEnabled, IReadOnlyList<ChannelCard> Cards);

public sealed record TypeRow(NotificationType Type, TypeConfig Config, bool Modified);

public sealed record TypesPage(IReadOnlyList<TypeRow> Rows);

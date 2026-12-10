using System.Globalization;
using System.Text;
using Kingshot_Utils.Admin;
using Kingshot_Utils.Features.Notifications.Push;
using Kingshot_Utils.Localization;
using Kingshot_Utils.Paging;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;

namespace Kingshot_Utils.Features.Notifications.Controllers;

/// <summary>
/// The owner's Notifications pages: Channels (one card per registered channel, with its switch, status and 24-hour counts, then the
/// notifier's own settings), Alert types (every type's defaults, and the global alert rules), Templates (the owner's text per type and
/// language, with a preview) and the Send log (what went where, filterable, with a CSV export). Settings save through the generic settings
/// group form (<c>/admin/settings/group/{group}</c>, owner only); the per-row reset and the template saves are posted here (owner only).
/// </summary>
[Route("admin/notifications")]
[Authorize(Policy = AdminAuth.StaffPolicy)]
public sealed class AdminNotificationsController(
    NotificationRouting routing,
    NotificationStore store,
    ISettings settings,
    ISiteSettingsService siteSettings,
    IMemoryCache cache,
    TimeProvider time,
    PushKeyService pushKeys,
    PushSubscriptionStore pushDevices,
    PushChannel pushChannel,
    PushRateGate pushGate,
    Accounts.CurrentVisitor visitor,
    Microsoft.Extensions.Localization.IStringLocalizer<SharedResource> l
) : Controller
{
    private static readonly string[] LogStatuses = ["queued", "deferred", "sent", "failed", "skipped"];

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

    // ---- Web push ----

    /// <summary>Keys, devices and the push settings. The private key is never shown: only that it exists and the public key's fingerprint.</summary>
    [HttpGet("push")]
    public async Task<IActionResult> Push(bool generated, string? test, int accepted, int devices, CancellationToken ct)
    {
        var vapid = pushKeys.Current();
        var stale = vapid is null ? 0 : await pushDevices.StaleCountAsync(ct);
        var total = await pushDevices.TotalCountAsync(ct);
        var hasStoredKey = settings.Current(NotifySettings.PushVapidPublic).Length > 0;
        var channelOn = (await routing.SettingsAsync(ct)).IsOn(ChannelKeys.Push);
        var testResult = test is "sent" or "none" or "wait" or "off" or "nouser" ? test : null;
        return View(
            new PushPage(
                vapid?.PublicKey,
                vapid?.Fingerprint,
                hasStoredKey && vapid is null,
                total,
                stale,
                generated,
                channelOn,
                pushKeys.HasSubject(),
                visitor.UserId is not null,
                testResult,
                Math.Max(0, accepted),
                Math.Max(0, devices)
            )
        );
    }

    /// <summary>
    /// "Send test to me" (spec 8.1): a real push to the signed-in owner's own devices through the push channel, with the same cooldown as
    /// the Notifications page's test. The break-glass admin login has no site account, so it is told to sign in with one.
    /// </summary>
    [HttpPost("push/test")]
    [Authorize(Policy = AdminAuth.OwnerPolicy)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SendPushTest(CancellationToken ct)
    {
        if (visitor.UserId is not { } userId)
            return Redirect("/admin/notifications/push?test=nouser");
        if (!pushChannel.IsAvailable(await routing.SettingsAsync(ct)))
            return Redirect("/admin/notifications/push?test=off");
        var cooldown = await settings.GetAsync(NotifySettings.PushTestCooldownSeconds, ct);
        if (!pushGate.TryTake(PushController.TestGateKey(userId), 1, TimeSpan.FromSeconds(cooldown)))
            return Redirect("/admin/notifications/push?test=wait");
        var (_, accepted, devices) = await pushChannel.SendToUserAsync(userId, PushController.TestMessage(l), ct);
        return Redirect(
            string.Create(CultureInfo.InvariantCulture, $"/admin/notifications/push?test={(accepted > 0 ? "sent" : "none")}&accepted={accepted}&devices={devices}")
        );
    }

    /// <summary>Makes a new VAPID pair on the server. Devices made for the old key must turn alerts on again, and the page says how many.</summary>
    [HttpPost("push/generate")]
    [Authorize(Policy = AdminAuth.OwnerPolicy)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> GeneratePushKeys(CancellationToken ct)
    {
        await pushKeys.GenerateAsync("owner", $"{Request.Scheme}://{Request.Host}", ct);
        return Redirect("/admin/notifications/push?generated=true");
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

    // ---- Templates ----

    [HttpGet("templates")]
    public async Task<IActionResult> Templates(CancellationToken ct) => View(await TemplatesPageAsync(null, null, null, ct));

    /// <summary>
    /// Saves, previews or clears one type's text. Preview shows what the typed text would send without saving it (no script needed: the
    /// page comes back with the same boxes filled and the sample message under each).
    /// </summary>
    [HttpPost("templates/{key}")]
    [Authorize(Policy = AdminAuth.OwnerPolicy)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveTemplate(string key, [FromForm] string? action, CancellationToken ct)
    {
        if (NotificationCatalog.All.FirstOrDefault(t => t.Key == key) is not { } type)
            return NotFound();
        var languages = await LanguagesAsync(ct);
        var typed = languages.ToDictionary(l => l, l => (Title: Request.Form["title-" + l].ToString(), Body: Request.Form["body-" + l].ToString()));

        if (action == "reset")
        {
            foreach (var l in languages)
                await store.SaveTemplateAsync(type.Key, l, "", "", time.GetUtcNow().UtcDateTime, ct);
            cache.Remove(NotificationRenderer.TemplateCacheKey);
            return Redirect("/admin/notifications/templates?done=reset#t-" + type.Key.Replace('.', '-'));
        }

        var problem = typed.Values.Select(v => NotifyTemplatePreview.Problem(v.Title, v.Body)).FirstOrDefault(p => p is not null);
        if (action == "preview" || problem is not null)
            return View("Templates", await TemplatesPageAsync(type.Key, typed, problem, ct));

        foreach (var (language, text) in typed)
            await store.SaveTemplateAsync(type.Key, language, text.Title, text.Body, time.GetUtcNow().UtcDateTime, ct);
        // The renderer keeps the templates for 30 seconds; the next message already reads the new text on this node.
        cache.Remove(NotificationRenderer.TemplateCacheKey);
        return Redirect("/admin/notifications/templates?done=saved#t-" + type.Key.Replace('.', '-'));
    }

    private async Task<IReadOnlyList<string>> LanguagesAsync(CancellationToken ct) =>
        SiteCultures.Enabled(await siteSettings.GetAsync(ct)).Select(c => c.TwoLetterISOLanguageName).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    private async Task<TemplatesPage> TemplatesPageAsync(string? previewKey, Dictionary<string, (string Title, string Body)>? typed, string? error, CancellationToken ct)
    {
        var languages = await LanguagesAsync(ct);
        var saved = (await store.TemplatesAsync(ct)).ToDictionary(t => (t.TypeKey, t.Culture.ToLowerInvariant()));
        var rows = new List<TemplateTypeRow>();
        foreach (var type in NotificationCatalog.All)
        {
            var perLanguage = new List<TemplateLang>();
            foreach (var l in languages)
            {
                var (title, body) = saved.TryGetValue((type.Key, l.ToLowerInvariant()), out var row) ? (row.Title, row.Body) : ("", "");
                if (typed is not null && type.Key == previewKey && typed.TryGetValue(l, out var t))
                    (title, body) = t;
                var (defaultTitle, defaultBody) = NotifyTemplatePreview.Default(type, l);
                var (previewTitle, previewBody) = NotifyTemplatePreview.Render(type, l, title, body);
                var unknown = NotifyTemplatePreview.UnknownPlaceholders(title).Concat(NotifyTemplatePreview.UnknownPlaceholders(body)).Distinct().ToList();
                perLanguage.Add(new TemplateLang(l, NotifyCultures.IsRtl(l), title, body, defaultTitle, defaultBody, previewTitle, previewBody, unknown));
            }

            rows.Add(new TemplateTypeRow(type, perLanguage, NotifyTemplatePreview.HasGap(perLanguage.Select(p => (p.Title, p.Body)).ToList()), perLanguage.Any(p => p.Title.Length > 0 || p.Body.Length > 0)));
        }

        return new TemplatesPage(rows, previewKey, error);
    }

    // ---- Send log ----

    [HttpGet("log")]
    public async Task<IActionResult> Log(string? type, string? channel, string? status, string? user, string? before, string? after, CancellationToken ct)
    {
        var (query, userText) = ParseLogQuery(type, channel, status, user);
        var days = await settings.GetAsync(NotifySettings.LogRetentionDays, ct);
        var size = await settings.GetAsync(NotifySettings.LogPageSize, ct);
        var page = await store.LogPageAsync(query, time.GetUtcNow().UtcDateTime.AddDays(-days), KeysetRequest.From(before, after, size), ct);
        return View(new LogPage(page, query, NotificationCatalog.All.Select(t => t.Key).ToList(), routing.Channels.Select(c => c.Key).ToList(), LogStatuses, userText, days));
    }

    /// <summary>The filtered rows as a CSV file (the page's columns only), at most <c>notify.log.export_max_rows</c>.</summary>
    [HttpGet("log.csv")]
    public async Task<IActionResult> LogCsv(string? type, string? channel, string? status, string? user, CancellationToken ct)
    {
        var (query, _) = ParseLogQuery(type, channel, status, user);
        var days = await settings.GetAsync(NotifySettings.LogRetentionDays, ct);
        var max = await settings.GetAsync(NotifySettings.LogExportMaxRows, ct);
        var now = time.GetUtcNow().UtcDateTime;
        var rows = await store.LogExportAsync(query, now.AddDays(-days), max, ct);
        var csv = NotifyLogCsv.Build(rows);
        var name = "notification-log-" + now.ToString("yyyy-MM-dd-HHmm", CultureInfo.InvariantCulture) + ".csv";
        return File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv)).ToArray(), "text/csv; charset=utf-8", name);
    }

    /// <summary>Only values the log can hold narrow it; anything else (a type that does not exist, a word for an id) is ignored.</summary>
    private (LogQuery Query, string? UserText) ParseLogQuery(string? type, string? channel, string? status, string? user)
    {
        var userText = string.IsNullOrWhiteSpace(user) ? null : user.Trim();
        long? userId = userText is not null && long.TryParse(userText, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : null;
        return (
            new LogQuery(
                NotificationCatalog.All.Any(t => t.Key == type) ? type : null,
                routing.Channels.Any(c => c.Key == channel) ? channel : null,
                LogStatuses.Contains(status) ? status : null,
                userId
            ),
            userText
        );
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

/// <summary>The Web push page: the public key in use (null when none), whether a stored key is unusable, and how many devices need to turn alerts on again.</summary>
public sealed record PushPage(
    string? PublicKey,
    string? Fingerprint,
    bool KeyBroken,
    int Devices,
    int Stale,
    bool Generated,
    bool ChannelOn,
    bool HasSubject,
    bool HasAccount,
    string? TestResult,
    int TestAccepted,
    int TestDevices
)
{
    /// <summary>The notice kind and resource key for the result of "Send test to me", or null when no test was sent.</summary>
    public (string Kind, string Key)? TestNotice =>
        TestResult switch
        {
            "sent" => ("success", "Admin.Notify.Push.Test.Sent"),
            "none" => ("warn", "Admin.Notify.Push.Test.None"),
            "wait" => ("info", "Admin.Notify.Push.Test.Wait"),
            "off" => ("warn", "Admin.Notify.Push.Test.Off"),
            "nouser" => ("info", "Admin.Notify.Push.Test.NoAccount"),
            _ => null,
        };
}

public sealed record ChannelsPage(bool MasterEnabled, IReadOnlyList<ChannelCard> Cards);

public sealed record TypeRow(NotificationType Type, TypeConfig Config, bool Modified);

public sealed record TypesPage(IReadOnlyList<TypeRow> Rows);

/// <summary>One language of one type on the Templates page: the owner's text, the resource text under it, and the sample message.</summary>
public sealed record TemplateLang(
    string Language,
    bool Rtl,
    string Title,
    string Body,
    string DefaultTitle,
    string DefaultBody,
    string PreviewTitle,
    string PreviewBody,
    IReadOnlyList<string> Unknown
);

public sealed record TemplateTypeRow(NotificationType Type, IReadOnlyList<TemplateLang> Languages, bool Gap, bool Modified);

public sealed record TemplatesPage(IReadOnlyList<TemplateTypeRow> Rows, string? PreviewKey, string? Error);

public sealed record LogPage(KeysetPage<LogRow> Page, LogQuery Query, IReadOnlyList<string> Types, IReadOnlyList<string> Channels, IReadOnlyList<string> Statuses, string? UserText, int Days);

using System.Globalization;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.Me;
using Kingshot_Utils.Features.Notifications.Push;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Features.Notifications.Controllers;

/// <summary>What the inbox tab shows.</summary>
public sealed record InboxPageVm(InboxPage Inbox, int RetentionDays, bool AlertsOff, string TimeZoneId, string ReturnUrl);

/// <summary>What the settings tab shows. <see cref="PostedOn"/> is set when a failed save re-draws the form, so the reader's switches are kept.</summary>
public sealed record SettingsPageVm(
    PrefsView Prefs,
    int Unread,
    string QuietStart,
    string QuietEnd,
    string TimeZoneId,
    string? QuietError,
    bool Saved,
    bool SaveFailed,
    IReadOnlySet<string>? PostedOn,
    UserNotifySettings Effective,
    PushCardVm Push
);

/// <summary>The "This device" card: whether the user may use push, and their devices (the browser's own state is read by the page script).</summary>
public sealed record PushCardVm(bool Allowed, IReadOnlyList<PushDevice> Devices, int MaxDevices);

/// <summary>
/// The Notifications page (spec 4.2): the inbox, and the per-type choices, quiet hours and lock-screen privacy. Signed-in readers only
/// (<see cref="NotifyFeatures.Manage"/>). Marking read and saving are plain form posts, so the page needs no script.
/// </summary>
[Route("notifications")]
[Authorize(AuthenticationSchemes = AuthSchemes.User)]
[RequireFeature(NotifyFeatures.Manage)]
public sealed class NotificationsController(
    InboxService inbox,
    NotifyPreferences prefs,
    IInboxCounter counter,
    IMeAccessor me,
    CurrentVisitor visitor,
    ISettings settings,
    IAccessService access,
    PushSubscriptionStore pushDevices,
    Microsoft.Extensions.Localization.IStringLocalizer<SharedResource> l,
    ILogger<NotificationsController> logger
) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(string? before, string? after, CancellationToken ct)
    {
        if (visitor.UserId is not { } userId)
            return LocalRedirect("/signin");
        var zone = (await me.GetAsync(ct)).TimeZoneId;
        var page = await inbox.PageAsync(userId, before, after, CultureInfo.CurrentUICulture, zone, ct);
        var view = await prefs.BuildAsync(userId, ct);
        var retention = await settings.GetAsync(NotifySettings.InboxRetentionDays, ct);
        return View(new InboxPageVm(page, retention, view.AlertsOff, zone, Request.Path + Request.QueryString));
    }

    /// <summary>
    /// Marks one item read (<paramref name="id"/>) or all of them (<paramref name="all"/>). With <paramref name="go"/> it then opens the item's
    /// page: a row of the inbox is one button, so opening an alert and reading it are the same click.
    /// </summary>
    [HttpPost("read")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Read(long? id, bool all, bool go, string? returnUrl, CancellationToken ct)
    {
        if (visitor.UserId is not { } userId)
            return LocalRedirect("/signin");
        if (all)
            await inbox.MarkAllReadAsync(userId, ct);
        else if (id is { } one)
        {
            if (go && await inbox.OpenAsync(userId, one, ct) is { } target)
                return LocalRedirect(target);
            if (!go)
                await inbox.MarkReadAsync(userId, one, ct);
        }

        return LocalRedirect(returnUrl is not null && Url.IsLocalUrl(returnUrl) ? returnUrl : "/notifications");
    }

    [HttpGet("settings")]
    public async Task<IActionResult> Settings(bool saved, CancellationToken ct)
    {
        if (visitor.UserId is not { } userId)
            return LocalRedirect("/signin");
        return View(await BuildSettingsAsync(userId, saved, false, null, null, null, null, ct));
    }

    [HttpPost("settings")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveSettings(
        [FromForm] bool quietEnabled,
        [FromForm] string? quietStart,
        [FromForm] string? quietEnd,
        [FromForm] bool hideDetails,
        [FromForm] string? scope,
        CancellationToken ct
    )
    {
        if (visitor.UserId is not { } userId)
            return LocalRedirect("/signin");
        var posted = Request.Form.Keys.Where(k => k.StartsWith("pref.", StringComparison.Ordinal)).ToHashSet(StringComparer.Ordinal);
        var chosenScope = UserNotifySettings.Scopes.Contains(scope ?? "") ? scope! : ""; // not posted: the stored scope stays
        var start = NotifyPreferences.ParseMinutes(quietStart);
        var end = NotifyPreferences.ParseMinutes(quietEnd);
        var effective = new UserNotifySettings(quietEnabled, start, end, hideDetails, chosenScope);

        // Quiet hours that are switched on need both times; switched off, bad times are ignored and the stored ones stay.
        if (quietEnabled && (start is null || end is null))
            return View("Settings", await BuildSettingsAsync(userId, false, false, quietStart, quietEnd, l["Notify.Error.QuietTimes"].Value, posted, ct, effective));

        try
        {
            var defaultStart = await DefaultMinutesAsync(NotifySettings.QuietDefaultStart, ct);
            var defaultEnd = await DefaultMinutesAsync(NotifySettings.QuietDefaultEnd, ct);
            await prefs.SaveAsync(userId, posted, effective, start, end, defaultStart, defaultEnd, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Saving the notification settings of user {UserId} failed", userId);
            return View("Settings", await BuildSettingsAsync(userId, false, true, quietStart, quietEnd, null, posted, ct, effective));
        }

        return RedirectToAction(nameof(Settings), new { saved = true });
    }

    private async Task<int> DefaultMinutesAsync(SettingKey<TimeOnly> key, CancellationToken ct)
    {
        var t = await settings.GetAsync(key, ct);
        return t.Hour * 60 + t.Minute;
    }

    private async Task<SettingsPageVm> BuildSettingsAsync(
        long userId,
        bool saved,
        bool failed,
        string? quietStart,
        string? quietEnd,
        string? error,
        IReadOnlySet<string>? posted,
        CancellationToken ct,
        UserNotifySettings? effective = null
    )
    {
        var view = await prefs.BuildAsync(userId, ct);
        var zone = (await me.GetAsync(ct)).TimeZoneId;
        var start = quietStart ?? NotifyPreferences.FormatMinutes(view.Settings.QuietStartMin ?? await DefaultMinutesAsync(NotifySettings.QuietDefaultStart, ct));
        var end = quietEnd ?? NotifyPreferences.FormatMinutes(view.Settings.QuietEndMin ?? await DefaultMinutesAsync(NotifySettings.QuietDefaultEnd, ct));
        var shown = effective is null || UserNotifySettings.Scopes.Contains(effective.ScheduleScope) ? effective ?? view.Settings : effective with { ScheduleScope = view.Settings.ScheduleScope };
        // A user who never saved this page follows the owner's lock-screen default, so the switch shows it (and a first save keeps it).
        if (effective is null && ReferenceEquals(view.Settings, UserNotifySettings.Default))
            shown = shown with { HideDetails = await settings.GetAsync(NotifySettings.PushHideDetailsDefault, ct) };
        var pushAllowed = await access.CanAsync(NotifyFeatures.Push, ct);
        var push = new PushCardVm(
            pushAllowed,
            pushAllowed ? await pushDevices.DevicesAsync(userId, ct) : [],
            await settings.GetAsync(NotifySettings.PushMaxPerUser, ct)
        );
        return new SettingsPageVm(view, await counter.UnreadAsync(userId, ct), start, end, zone, error, saved, failed, posted, shown, push);
    }
}

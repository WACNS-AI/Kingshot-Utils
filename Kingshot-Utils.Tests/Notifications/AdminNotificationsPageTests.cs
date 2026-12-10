using System.Net;
using Kingshot_Utils.Features.Notifications;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Admin;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Notifications;

/// <summary>The owner's Channels and Alert types pages: what they show, and that saving goes through the generic settings form.</summary>
public sealed class AdminNotificationsPageTests
{
    private static async Task<string> BodyAsync(HttpResponseMessage r) => await r.Content.ReadAsStringAsync();

    [Fact]
    public async Task The_pages_need_a_signed_in_owner_or_manager()
    {
        using var f = new Infrastructure.SiteFactory();
        var anonymous = new AdminSession(f);
        Assert.NotEqual(HttpStatusCode.OK, (await anonymous.GetAsync("/admin/notifications")).StatusCode);
        Assert.NotEqual(HttpStatusCode.OK, (await anonymous.GetAsync("/admin/notifications/types")).StatusCode);
    }

    [Fact]
    public async Task The_channels_page_shows_a_card_for_the_in_app_channel_with_its_status_and_the_notifier_settings()
    {
        using var f = new Infrastructure.SiteFactory();
        var admin = await AdminSession.SignedInAsync(f);
        var response = await admin.GetAsync("/admin/notifications");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await BodyAsync(response);
        Assert.Contains("data-channel=\"inapp\"", html);
        Assert.Contains("data-channel-status=\"ready\"", html);
        Assert.Contains("data-channel-counts", html);
        Assert.Contains("data-setting=\"notify.fanout.tick_seconds\"", html);
        Assert.Contains("data-setting=\"notify.cap.push.per_user_per_day\"", html);
        // Web push (S6-4) has its card, off until the owner switches it on; Discord is not registered yet.
        Assert.Contains("data-channel=\"push\"", html);
        Assert.DoesNotContain("data-channel=\"discord_webhook\"", html);
        // The channel switches are not duplicated in the settings form.
        Assert.DoesNotContain("data-setting=\"notify.channel.inapp.enabled\"", html);
        Assert.DoesNotContain("data-notify-master-off", html);
    }

    [Fact]
    public async Task Switching_a_channel_off_from_its_card_saves_the_setting_and_the_card_says_off_and_the_master_switch_warns()
    {
        using var f = new Infrastructure.SiteFactory();
        var admin = await AdminSession.SignedInAsync(f);
        var post = await admin.PostFormAsync(
            "/admin/notifications",
            "/admin/settings/group/notifychannels",
            new() { ["setting:notify.channel.inapp.enabled"] = "false", ["returnUrl"] = "/admin/notifications" }
        );
        Assert.Equal(HttpStatusCode.Redirect, post.StatusCode);
        Assert.False(await f.Services.GetRequiredService<ISettings>().GetAsync(new SettingKey<bool>("notify.channel.inapp.enabled")));
        Assert.Contains("data-channel-status=\"off\"", await BodyAsync(await admin.GetAsync("/admin/notifications")));

        await admin.PostFormAsync(
            "/admin/notifications",
            "/admin/settings/group/notifications",
            new() { ["setting:notify.enabled"] = "false", ["returnUrl"] = "/admin/notifications" }
        );
        Assert.Contains("data-notify-master-off", await BodyAsync(await admin.GetAsync("/admin/notifications")));
    }

    [Fact]
    public async Task A_bad_value_in_the_notifier_settings_saves_nothing()
    {
        using var f = new Infrastructure.SiteFactory();
        var admin = await AdminSession.SignedInAsync(f);
        await admin.PostFormAsync(
            "/admin/notifications",
            "/admin/settings/group/notifications",
            new()
            {
                ["setting:notify.fanout.tick_seconds"] = "0",
                ["setting:notify.delivery.tick_seconds"] = "9",
                ["returnUrl"] = "/admin/notifications",
            }
        );
        var settings = f.Services.GetRequiredService<ISettings>();
        Assert.Equal(5, await settings.GetAsync(NotifySettings.FanoutTickSeconds));
        Assert.Equal(5, await settings.GetAsync(NotifySettings.DeliveryTickSeconds));
    }

    [Fact]
    public async Task The_alert_types_page_lists_every_type_and_a_saved_change_shows_as_modified_until_it_is_reset()
    {
        using var f = new Infrastructure.SiteFactory();
        var admin = await AdminSession.SignedInAsync(f);
        var html = await BodyAsync(await admin.GetAsync("/admin/notifications/types"));
        foreach (var type in NotificationCatalog.All)
            Assert.Contains($"data-type=\"{type.Key}\"", html);
        Assert.Contains("data-setting=\"notify.giftcode.reconcile_minutes\"", html);
        Assert.DoesNotContain("/admin/notifications/types/gift.code.new/reset", html);

        var key = NotifySettings.TypeKey(NotifyTypes.GiftCodeNew, NotifySettings.Fields.BatchSeconds);
        var post = await admin.PostFormAsync(
            "/admin/notifications/types",
            "/admin/settings/group/notifytypes",
            new() { ["setting:" + key] = "30", ["returnUrl"] = "/admin/notifications/types" }
        );
        Assert.Equal("/admin/notifications/types", post.Headers.Location!.OriginalString);
        var settings = f.Services.GetRequiredService<ISettings>();
        Assert.Equal(30, await settings.GetAsync(new SettingKey<int>(key)));
        var after = await BodyAsync(await admin.GetAsync("/admin/notifications/types"));
        Assert.Contains("/admin/notifications/types/gift.code.new/reset", after);

        var reset = await admin.PostFormAsync("/admin/notifications/types", "/admin/notifications/types/gift.code.new/reset", new());
        Assert.Equal(HttpStatusCode.Redirect, reset.StatusCode);
        Assert.Equal(120, await settings.GetAsync(new SettingKey<int>(key)));
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await admin.PostFormAsync("/admin/notifications/types", "/admin/notifications/types/no.such/reset", new())).StatusCode
        );
    }

    [Fact]
    public async Task An_out_of_range_type_value_is_refused_and_nothing_in_the_form_is_saved()
    {
        using var f = new Infrastructure.SiteFactory();
        var admin = await AdminSession.SignedInAsync(f);
        var good = NotifySettings.TypeKey(NotifyTypes.EventNew, NotifySettings.Fields.TtlHours);
        var bad = NotifySettings.TypeKey(NotifyTypes.EventNew, NotifySettings.Fields.Priority);
        await admin.PostFormAsync(
            "/admin/notifications/types",
            "/admin/settings/group/notifytypes",
            new()
            {
                ["setting:" + good] = "10",
                ["setting:" + bad] = "42",
                ["returnUrl"] = "/admin/notifications/types",
            }
        );
        var settings = f.Services.GetRequiredService<ISettings>();
        Assert.Equal(72, await settings.GetAsync(new SettingKey<int>(good)));
        Assert.Equal(5, await settings.GetAsync(new SettingKey<int>(bad)));
    }
}

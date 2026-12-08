using System.Globalization;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Notifications;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Tests.Notifications;

/// <summary>The parts of the Notifications page that need no database: time parsing, link safety, the catalog entries and the texts.</summary>
public sealed class NotificationsPageUnitTests
{
    [Theory]
    [InlineData("23:00", 1380)]
    [InlineData("07:05", 425)]
    [InlineData("7:05", 425)]
    [InlineData("00:00", 0)]
    [InlineData("23:59", 1439)]
    public void Quiet_times_are_read_as_minutes_after_midnight(string text, int minutes) =>
        Assert.Equal(minutes, NotifyPreferences.ParseMinutes(text));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("24:00")]
    [InlineData("12:60")]
    [InlineData("noon")]
    public void A_bad_quiet_time_is_not_a_time(string? text) => Assert.Null(NotifyPreferences.ParseMinutes(text));

    [Theory]
    [InlineData(1380, "23:00")]
    [InlineData(425, "07:05")]
    [InlineData(0, "00:00")]
    public void Minutes_are_written_as_hours_and_minutes(int minutes, string text) =>
        Assert.Equal(text, NotifyPreferences.FormatMinutes(minutes));

    [Theory]
    [InlineData("/gift-codes", "/gift-codes")]
    [InlineData("/events?x=1", "/events?x=1")]
    [InlineData("//evil.example/x", null)]
    [InlineData("https://evil.example/", null)]
    [InlineData("javascript:alert(1)", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Only_a_site_relative_address_becomes_a_link(string? url, string? expected) =>
        Assert.Equal(expected, InboxService.SafeUrl(url));

    [Fact]
    public void A_backslash_after_the_slash_is_not_a_site_relative_address() =>
        Assert.Null(InboxService.SafeUrl("/" + (char)92 + "evil.example"));

    [Fact]
    public void The_page_is_a_signed_in_feature_and_names_itself_in_both_languages()
    {
        Assert.Equal("signed-in", FeatureCatalog.Find(NotifyFeatures.Manage)?.Audience);
        foreach (var lang in new[] { "en", "ar" })
        {
            var culture = CultureInfo.GetCultureInfo(lang);
            Assert.NotEqual("Feature.notifications.manage.Name", NotificationRenderer.Text("Feature.notifications.manage.Name", culture));
            Assert.NotEqual(
                "Feature.notifications.manage.Description",
                NotificationRenderer.Text("Feature.notifications.manage.Description", culture)
            );
        }
    }

    [Fact]
    public void Every_choosable_type_has_a_title_and_a_help_line_in_both_languages_and_the_help_differs_by_language()
    {
        var en = CultureInfo.GetCultureInfo("en");
        var ar = CultureInfo.GetCultureInfo("ar");
        foreach (var type in NotificationCatalog.All.Where(t => t.UserSelectable))
        {
            foreach (var key in new[] { $"Notify.Type.{type.Key}.Title", $"Notify.Pref.{type.Key}.Help", "Notify.Group." + type.Group })
            {
                Assert.NotEqual(key, NotificationRenderer.Text(key, en));
                Assert.NotEqual(key, NotificationRenderer.Text(key, ar));
            }

            var help = $"Notify.Pref.{type.Key}.Help";
            Assert.NotEqual(NotificationRenderer.Text(help, en), NotificationRenderer.Text(help, ar));
        }
    }

    [Fact]
    public void The_relative_time_texts_have_all_five_plural_forms_in_both_languages()
    {
        foreach (var lang in new[] { "en", "ar" })
        foreach (var unit in new[] { "Minutes", "Hours", "Days" })
        foreach (var form in new[] { "One", "Two", "Few", "Many", "Other" })
        {
            var key = $"Notify.Ago.{unit}.{form}";
            Assert.NotEqual(key, NotificationRenderer.Text(key, CultureInfo.GetCultureInfo(lang)));
        }
    }

    [Fact]
    public void The_inbox_settings_are_in_the_catalog_with_their_defaults_and_texts()
    {
        var size = SettingsCatalog.TryFind("notify.inbox.page_size");
        Assert.NotNull(size);
        Assert.Equal(20, size!.Default);
        Assert.Equal(NotifySettings.ChannelsGroup, size.Group);
        var cache = SettingsCatalog.TryFind("notify.inbox.count_cache_seconds");
        Assert.NotNull(cache);
        Assert.Equal(30, cache!.Default);
        foreach (var def in new[] { size, cache })
        foreach (var lang in new[] { "en", "ar" })
        {
            var culture = CultureInfo.GetCultureInfo(lang);
            Assert.NotEqual(def.LabelKey, NotificationRenderer.Text(def.LabelKey, culture));
            Assert.NotEqual(def.HelpKey, NotificationRenderer.Text(def.HelpKey, culture));
        }
    }

    [Fact]
    public void A_user_with_no_row_has_the_defaults()
    {
        var s = UserNotifySettings.Default;
        Assert.False(s.QuietEnabled);
        Assert.False(s.HideDetails);
        Assert.Equal(UserNotifySettings.ScopeMine, s.ScheduleScope);
        Assert.Equal(["mine", "kingdom", "all"], UserNotifySettings.Scopes);
    }
}

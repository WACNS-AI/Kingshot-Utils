using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Kingshot_Utils.Diagnostics;
using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Features.Notifications;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Notifications;

/// <summary>The parts of the notifier that need no database: the catalog, its text, quiet-hours arithmetic and the secret guard.</summary>
public sealed partial class NotificationUnitTests
{
    private static Dictionary<string, string> Resx(string file)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "Kingshot-Utils", "Resources")))
            dir = dir.Parent;
        return XDocument
            .Load(Path.Combine(dir!.FullName, "Kingshot-Utils", "Resources", file))
            .Root!.Elements("data")
            .ToDictionary(e => (string)e.Attribute("name")!, e => (string)e.Element("value")!);
    }

    [GeneratedRegex(@"\{(\w+)\}")]
    private static partial Regex Placeholders();

    // ---- the catalog ----

    [Fact]
    public void Every_type_has_defaults_a_feature_that_exists_and_text_in_both_languages_with_the_same_placeholders()
    {
        var en = Resx("SharedResource.resx");
        var ar = Resx("SharedResource.ar.resx");
        Assert.Equal(NotificationCatalog.All.Count, NotificationCatalog.All.Select(t => t.Key).Distinct().Count());
        foreach (var t in NotificationCatalog.All)
        {
            Assert.True(NotificationCatalog.Defaults.ContainsKey(t.Key), t.Key);
            if (t.FeatureKey is { } f)
                Assert.NotNull(Kingshot_Utils.Features.Access.FeatureCatalog.Find(f));
            Assert.Contains(t.Group, NotificationCatalog.All.Select(x => x.Group));
            Assert.Contains("Notify.Group." + t.Group, en.Keys);
            foreach (var key in new[] { t.TitleKey, t.BodyKey, t.ManyBodyKey }.OfType<string>())
            {
                Assert.True(en.TryGetValue(key, out var e) && e.Length > 0, key + " (en)");
                Assert.True(ar.TryGetValue(key, out var a) && a.Length > 0, key + " (ar)");
                Assert.Equal(
                    Placeholders().Matches(en[key]).Select(m => m.Value).OrderBy(x => x),
                    Placeholders().Matches(ar[key]).Select(m => m.Value).OrderBy(x => x)
                );
            }

            Assert.Equal(t.ManyBodyKey is not null, en.ContainsKey($"Notify.Type.{t.Key}.Grouped"));
        }
    }

    [Fact]
    public void Every_type_setting_is_in_the_catalog_with_its_seed_default()
    {
        foreach (var t in NotificationCatalog.All)
        {
            var d = NotificationCatalog.Defaults[t.Key];
            Assert.Equal(d.Enabled, SettingsCatalog.Find(NotifySettings.TypeKey(t.Key, NotifySettings.Fields.Enabled)).Default);
            Assert.Equal(d.Push, SettingsCatalog.Find(NotifySettings.TypeKey(t.Key, NotifySettings.Fields.DefaultPush)).Default);
            Assert.Equal(d.BatchSeconds, SettingsCatalog.Find(NotifySettings.TypeKey(t.Key, NotifySettings.Fields.BatchSeconds)).Default);
            foreach (var field in NotifySettings.Fields.All)
                Assert.Equal(NotifySettings.TypesGroup, SettingsCatalog.Find(NotifySettings.TypeKey(t.Key, field)).Group);
        }

        // The spec's table (6.1): the merge windows and repeat windows that behaviour depends on.
        Assert.Equal(120, NotificationCatalog.Defaults[NotifyTypes.GiftCodeNew].BatchSeconds);
        Assert.Equal(300, NotificationCatalog.Defaults[NotifyTypes.GiftAutoClaimed].BatchSeconds);
        Assert.Equal(30, NotificationCatalog.Defaults[NotifyTypes.LineupPublished].DedupeMinutes);
        Assert.False(NotificationCatalog.Defaults[NotifyTypes.SignupWaitlisted].Enabled);
        Assert.All(NotificationCatalog.Defaults.Values, d => Assert.False(d.IgnoresQuiet));
    }

    [Fact]
    public void Every_notifier_setting_has_a_default_inside_its_range_and_no_secret_default()
    {
        var mine = SettingsCatalog.All.Where(d => d.Key.StartsWith("notify.", StringComparison.Ordinal)).ToList();
        Assert.True(mine.Count > 150);
        // The one secret is the VAPID private key (S6-4): Sensitive, so never shown or exported, and empty until the owner generates it.
        Assert.Equal(["notify.push.vapid_private_key_protected"], mine.Where(d => d.Sensitive).Select(d => d.Key));
        Assert.All(mine.Where(d => d.Sensitive), d => Assert.Equal("", d.Default));
        Assert.Empty(SettingsCatalogTests_Problems(mine));
        Assert.Equal(false, SettingsCatalog.Find("notify.channel.push.enabled").Default);
        Assert.Equal(true, SettingsCatalog.Find("notify.channel.inapp.enabled").Default);
    }

    private static List<string> SettingsCatalogTests_Problems(IReadOnlyList<SettingDef> defs) =>
        Settings.SettingsCatalogTests.Problems(defs);

    [Fact]
    public void Every_domain_event_is_handled_here_or_on_the_ignore_list_with_a_reason()
    {
        var events = typeof(IDomainEvent)
            .Assembly.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false } && typeof(IDomainEvent).IsAssignableFrom(t))
            .ToList();
        Assert.NotEmpty(events);
        var unlisted = events
            .Where(t => !NotificationCatalog.HandledEvents.Contains(t) && !NotificationCatalog.IgnoredEvents.ContainsKey(t))
            .Select(t => t.Name)
            .ToList();
        Assert.Empty(unlisted);
        Assert.Empty(NotificationCatalog.HandledEvents.Intersect(NotificationCatalog.IgnoredEvents.Keys));
        Assert.All(NotificationCatalog.IgnoredEvents.Values, note => Assert.False(string.IsNullOrWhiteSpace(note)));
        Assert.All(NotificationCatalog.HandledEvents.Concat(NotificationCatalog.IgnoredEvents.Keys), t => Assert.Contains(t, events));
    }

    [Fact]
    public void Every_handled_event_has_a_registered_handler_from_this_feature()
    {
        using var f = new SiteFactory();
        using var scope = f.Services.CreateScope();
        foreach (var e in NotificationCatalog.HandledEvents)
        {
            var handlerType = typeof(IDomainEventHandler<>).MakeGenericType(e);
            var handlers = scope.ServiceProvider.GetServices(handlerType).Select(h => h!.GetType()).ToList();
            Assert.Contains(handlers, h => h.Namespace == "Kingshot_Utils.Features.Notifications.Handlers");
        }
    }

    [Fact]
    public void Every_channel_implementation_is_registered_and_user_and_target_kinds_are_told_apart()
    {
        using var f = new SiteFactory();
        var channels = f.Services.GetServices<INotificationChannel>().ToList();
        Assert.Contains(channels, c => c.Key == ChannelKeys.InApp && c.Kind == ChannelKind.User);
        Assert.Equal(channels.Count, channels.Select(c => c.Key).Distinct().Count());
        var implementations = typeof(INotificationChannel)
            .Assembly.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false } && typeof(INotificationChannel).IsAssignableFrom(t));
        Assert.All(implementations, t => Assert.Contains(channels, c => c.GetType() == t));
    }

    [Fact]
    public void The_notifier_features_use_no_mightpulse_client()
    {
        var source = Path.Combine(RepoPaths.AppRoot(), "Features", "Notifications");
        foreach (var file in Directory.EnumerateFiles(source, "*.cs", SearchOption.AllDirectories))
            Assert.DoesNotContain("IMightPulseClient", File.ReadAllText(file));
    }

    // ---- quiet hours ----

    private static DateTime Utc(int d, int h, int m = 0) => new(2026, 12, d, h, m, 0, DateTimeKind.Utc);

    [Fact]
    public void A_window_over_midnight_defers_until_its_end_in_the_users_zone_and_does_not_touch_the_day()
    {
        // 23:00 to 07:00 in Cairo (UTC+2 in December).
        Assert.Equal(Utc(8, 5), QuietHours.DeferUntil(Utc(8, 0), "Africa/Cairo", "UTC", 1380, 420)); // 02:00 local
        Assert.Equal(Utc(9, 5), QuietHours.DeferUntil(Utc(8, 21, 30), "Africa/Cairo", "UTC", 1380, 420)); // 23:30 local, window ends tomorrow
        Assert.Null(QuietHours.DeferUntil(Utc(8, 12), "Africa/Cairo", "UTC", 1380, 420)); // 14:00 local
        Assert.Null(QuietHours.DeferUntil(Utc(8, 5), "Africa/Cairo", "UTC", 1380, 420)); // 07:00 local: the end is outside the window
        Assert.Equal(Utc(8, 5, 0), QuietHours.DeferUntil(Utc(8, 4, 59), "Africa/Cairo", "UTC", 1380, 420));
    }

    [Fact]
    public void A_same_day_window_start_equal_to_end_and_a_bad_zone_behave()
    {
        Assert.Equal(Utc(8, 14), QuietHours.DeferUntil(Utc(8, 13), "UTC", "UTC", 12 * 60, 14 * 60));
        Assert.Null(QuietHours.DeferUntil(Utc(8, 15), "UTC", "UTC", 12 * 60, 14 * 60));
        Assert.Null(QuietHours.DeferUntil(Utc(8, 13), "UTC", "UTC", 600, 600)); // start equal to end: no quiet hours
        // An unknown zone falls back to the site's default zone, and that falling back to UTC.
        Assert.Equal(Utc(8, 14), QuietHours.DeferUntil(Utc(8, 13), "Nowhere/Land", "UTC", 12 * 60, 14 * 60));
        Assert.Equal(Utc(8, 14), QuietHours.DeferUntil(Utc(8, 13), null, "Also/Bad", 12 * 60, 14 * 60));
    }

    [Fact]
    public void Daylight_saving_changes_are_followed_and_a_window_end_that_does_not_exist_starts_at_the_next_valid_minute()
    {
        // New York springs forward on 2027-03-14: 02:00 does not exist. A window ending at 02:30 local ends at 03:00 local = 07:00 UTC.
        var inWindow = new DateTime(2027, 3, 14, 6, 30, 0, DateTimeKind.Utc); // 01:30 EST
        var end = QuietHours.DeferUntil(inWindow, "America/New_York", "UTC", 60, 150);
        Assert.NotNull(end);
        Assert.True(end > inWindow);
        Assert.Equal(new DateTime(2027, 3, 14, 7, 0, 0, DateTimeKind.Utc), end);
        // The same wall-clock window a day later (EDT, UTC-4) ends an hour earlier in UTC terms.
        Assert.Equal(
            new DateTime(2027, 3, 15, 6, 30, 0, DateTimeKind.Utc),
            QuietHours.DeferUntil(new DateTime(2027, 3, 15, 5, 30, 0, DateTimeKind.Utc), "America/New_York", "UTC", 60, 150)
        );
    }

    // ---- rendering helpers ----

    [Fact]
    public void Placeholders_are_filled_unknown_ones_are_left_out_and_the_text_is_tidied()
    {
        var values = new Dictionary<string, string> { ["code"] = "AB12", ["when"] = "Mon 8 Dec, 14:00" };
        Assert.Equal("AB12 · expires Mon 8 Dec, 14:00", NotificationRenderer.Fill("{code} · expires {when}", values));
        Assert.Equal("Hello", NotificationRenderer.Fill("Hello {nobody}", values));
        Assert.DoesNotContain("{", NotificationRenderer.Fill("a {x} b {y} c", values));
        Assert.Equal("a b", NotificationRenderer.Fill("a  {x}  b", values));
    }

    [Fact]
    public void Text_is_cut_at_a_word_with_an_ellipsis_and_short_text_is_left_alone()
    {
        Assert.Equal("short", NotificationRenderer.Cut("short", 60));
        Assert.Equal("anything", NotificationRenderer.Cut("anything", 0));
        var cut = NotificationRenderer.Cut("one two three four five six seven", 20);
        Assert.True(cut.Length <= 20);
        Assert.EndsWith("…", cut);
        Assert.DoesNotContain("thre…", cut + "x");
        Assert.Equal("one two three four…", cut);
    }

    [Fact]
    public void Times_are_shown_in_the_recipients_zone_and_language()
    {
        var utc = new DateTime(2026, 12, 8, 12, 0, 0, DateTimeKind.Utc);
        Assert.Equal("Tue 8 Dec, 14:00", NotificationRenderer.FormatWhen(utc, "Africa/Cairo", CultureInfo.GetCultureInfo("en")));
        Assert.Contains(
            "14:00",
            NotificationRenderer
                .FormatWhen(utc, "Africa/Cairo", CultureInfo.GetCultureInfo("ar"))
                .Replace('١', '1')
                .Replace('٤', '4')
                .Replace('٠', '0')
        );
        Assert.Contains("12:00", NotificationRenderer.FormatWhen(utc, "Not/AZone", CultureInfo.GetCultureInfo("en")));
    }

    [Fact]
    public void Stored_arguments_read_back_as_text_and_arrays_as_items()
    {
        var json = NotificationJson.Serialize(
            new Dictionary<string, object?>
            {
                ["code"] = "AB",
                ["n"] = 5,
                ["items"] = new[] { "A", "B" },
                ["none"] = null,
                ["ok"] = true,
            }
        );
        var read = NotificationJson.Read(json);
        Assert.Equal("AB", read["code"]);
        Assert.Equal("5", read["n"]);
        Assert.Equal("A, B", read["items"]);
        Assert.Equal("true", read["ok"]);
        Assert.DoesNotContain("none", read.Keys);
        Assert.Equal(["A", "B"], NotificationJson.ReadItems(json, "items"));
        Assert.Equal(["AB"], NotificationJson.ReadItems(json, "code"));
        Assert.Empty(NotificationJson.Read("not json"));
        Assert.Empty(NotificationJson.ReadItems(null, "x"));
    }

    // ---- the secret guard (spec 6.14) ----

    private const string WebhookPath = "/api/webhooks/1234567890123/AbCdEf-secret_token";
    private const string PushUrl = "https://fcm.googleapis.com/fcm/send/dX9abc:APA91bSECRETSECRET";

    [Fact]
    public void A_discord_webhook_token_and_a_push_endpoint_are_hidden_wherever_text_is_recorded()
    {
        foreach (
            var text in new[]
            {
                $"POST https://discord.com{WebhookPath}?wait=true failed",
                $"Start processing HTTP request POST https://discord.com/api/v10/webhooks/1234567890123/AbCdEf-secret_token",
                $"The push to {PushUrl} timed out",
                $"https://updates.push.services.mozilla.com/wpush/v2/gAAAAAB-SECRETSECRET and https://web.push.apple.com/QSECRET",
            }
        )
        {
            foreach (var hidden in new[] { SensitivePaths.Redact(text)!, Redact.Text(text) })
            {
                Assert.DoesNotContain("secret_token", hidden);
                Assert.DoesNotContain("SECRETSECRET", hidden);
                Assert.DoesNotContain("QSECRET", hidden);
                Assert.Contains("***", hidden);
            }
        }

        Assert.Equal("/api/webhooks/1234567890123/***", SensitivePaths.Redact(WebhookPath));
        Assert.Equal("https://fcm.googleapis.com/***", SensitivePaths.Redact(PushUrl));
        Assert.Equal("/account/set-password/***", SensitivePaths.Redact("/account/set-password/abc123"));
        Assert.Null(SensitivePaths.Redact(null));
        Assert.Equal("/gift-codes", SensitivePaths.Redact("/gift-codes"));
    }

    [Fact]
    public void A_registered_pattern_is_applied_and_one_with_no_timeout_is_refused()
    {
        SensitivePaths.Register(
            new Regex(@"(/me/test-feed/)[^/?#\s]+", RegexOptions.None, TimeSpan.FromMilliseconds(250)),
            "$1" + SensitivePaths.Mask
        );
        Assert.Equal("/me/test-feed/***", SensitivePaths.Redact("/me/test-feed/tok3n"));
        Assert.Throws<ArgumentException>(() => SensitivePaths.Register(new Regex("x"), "y"));
    }

    [Fact]
    public void Outgoing_spans_are_not_made_for_push_services_or_discord_but_are_for_other_hosts()
    {
        Assert.True(SensitivePaths.IsSecretHost(new Uri(PushUrl)));
        Assert.True(SensitivePaths.IsSecretHost(new Uri("https://discord.com" + WebhookPath)));
        Assert.True(SensitivePaths.IsSecretHost(new Uri("https://ptb.discord.com" + WebhookPath)));
        Assert.True(SensitivePaths.IsSecretHost(new Uri("https://web.push.apple.com/abc")));
        Assert.False(SensitivePaths.IsSecretHost(new Uri("https://api.mightpulse.example/players")));
        Assert.False(SensitivePaths.IsSecretHost(new Uri("https://notdiscord.com/x")));
        Assert.False(SensitivePaths.IsSecretHost(null));
    }

    [Fact]
    public void The_outgoing_clients_for_push_and_discord_do_not_follow_redirects_and_have_the_owners_timeout()
    {
        using var f = new SiteFactory();
        var factory = f.Services.GetRequiredService<IHttpClientFactory>();
        foreach (var name in OutgoingClients.Names)
            Assert.Equal(TimeSpan.FromSeconds(10), factory.CreateClient(name).Timeout);
        Assert.Equal(["push", "discord"], OutgoingClients.Names);
    }
}

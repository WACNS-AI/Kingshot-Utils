using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Kingshot_Utils.Diagnostics;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Notifications;
using Kingshot_Utils.Features.Notifications.Push;
using Kingshot_Utils.Settings;
using Microsoft.Extensions.Time.Testing;

namespace Kingshot_Utils.Tests.Notifications.Push;

/// <summary>The rules of web push that need no database: which endpoints are accepted, the payload, how answers count, the settings and the texts.</summary>
public sealed class PushRulesTests
{
    private static readonly string[] Hosts = SensitivePaths.DefaultPushHosts.ToArray();

    [Theory]
    [InlineData("https://fcm.googleapis.com/fcm/send/abc")]
    [InlineData("https://updates.push.services.mozilla.com/wpush/v2/xyz")]
    [InlineData("https://web.push.apple.com/QWERTY")]
    [InlineData("https://wns2-par02p.notify.windows.com/w/?token=abc")]
    public void The_known_push_services_are_accepted(string endpoint) => Assert.NotNull(PushEndpointRules.Accept(endpoint, Hosts, 2000));

    [Theory]
    [InlineData("http://fcm.googleapis.com/fcm/send/abc")] // not https
    [InlineData("https://fcm.googleapis.com:8443/fcm/send/abc")] // not port 443
    [InlineData("https://evil.example/fcm.googleapis.com")] // host is not an allowed one
    [InlineData("https://fcm.googleapis.com.evil.example/x")] // look-alike suffix
    [InlineData("https://notfcm.googleapis.com.example/x")]
    [InlineData("https://xfcm.googleapis.com/x")] // not a subdomain, just a longer name
    [InlineData("https://user:pw@fcm.googleapis.com/x")] // credentials in the address
    [InlineData("https://127.0.0.1/x")]
    [InlineData("https://[::1]/x")]
    [InlineData("https://169.254.169.254/latest/meta-data")]
    [InlineData("ftp://fcm.googleapis.com/x")]
    [InlineData("/relative/path")]
    [InlineData("")]
    [InlineData(null)]
    public void Anything_else_is_refused_so_the_server_cannot_be_aimed_at_other_hosts(string? endpoint) =>
        Assert.Null(PushEndpointRules.Accept(endpoint, Hosts, 2000));

    [Fact]
    public void A_too_long_endpoint_is_refused_and_the_owners_list_decides()
    {
        var longOne = "https://fcm.googleapis.com/" + new string('a', 2100);
        Assert.Null(PushEndpointRules.Accept(longOne, Hosts, 2000));
        Assert.NotNull(PushEndpointRules.Accept(longOne, Hosts, 4000));
        Assert.Null(PushEndpointRules.Accept("https://push.example.test/x", Hosts, 2000));
        Assert.NotNull(PushEndpointRules.Accept("https://push.example.test/x", ["example.test"], 2000));
    }

    [Fact]
    public void Browser_keys_must_have_the_right_sizes()
    {
        var key = WebPushCrypto.PublicPoint(System.Security.Cryptography.ECDiffieHellman.Create(System.Security.Cryptography.ECCurve.NamedCurves.nistP256));
        var auth = new byte[16];
        Assert.True(PushEndpointRules.KeysAreValid(WebPushCrypto.ToBase64Url(key), WebPushCrypto.ToBase64Url(auth)));
        Assert.False(PushEndpointRules.KeysAreValid(WebPushCrypto.ToBase64Url(key[..64]), WebPushCrypto.ToBase64Url(auth)));
        Assert.False(PushEndpointRules.KeysAreValid(WebPushCrypto.ToBase64Url(key), WebPushCrypto.ToBase64Url(new byte[15])));
        Assert.False(PushEndpointRules.KeysAreValid(null, null));
        Assert.False(PushEndpointRules.KeysAreValid("%%%", "%%%"));
    }

    [Theory]
    [InlineData("Mozilla/5.0 (Linux; Android 14; Pixel 8) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/126.0.0.0 Mobile Safari/537.36", "Chrome on Android")]
    [InlineData("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/126.0.0.0 Safari/537.36 Edg/126.0.0.0", "Edge on Windows")]
    [InlineData("Mozilla/5.0 (Windows NT 10.0; Win64; x64; rv:128.0) Gecko/20100101 Firefox/128.0", "Firefox on Windows")]
    [InlineData("Mozilla/5.0 (iPhone; CPU iPhone OS 17_5 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/17.5 Mobile/15E148 Safari/604.1", "Safari on iPhone")]
    [InlineData("curl/8.0", null)]
    [InlineData("", null)]
    public void The_device_label_is_a_browser_and_system_never_the_raw_user_agent(string ua, string? expected) =>
        Assert.Equal(expected, PushEndpointRules.Label(ua));

    private static RenderedMessage Message(string? url = "/gift-codes", string body = "A new code") =>
        new("gift.new", "New code", body, url, "ar", true, "gift:ABC", null, 1);

    [Fact]
    public void The_payload_carries_the_fields_of_the_spec_and_the_language_and_direction()
    {
        var bytes = PushPayload.Build(Message(), new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero));
        using var doc = JsonDocument.Parse(bytes);
        var root = doc.RootElement;
        Assert.Equal("New code", root.GetProperty("title").GetString());
        Assert.Equal("A new code", root.GetProperty("body").GetString());
        Assert.Equal("/gift-codes", root.GetProperty("url").GetString());
        Assert.Equal("gift:ABC", root.GetProperty("tag").GetString());
        Assert.Equal("ar", root.GetProperty("lang").GetString());
        Assert.Equal("rtl", root.GetProperty("dir").GetString());
        Assert.Equal(PushPayload.Icon, root.GetProperty("icon").GetString());
        Assert.Equal(new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds(), root.GetProperty("ts").GetInt64());
    }

    [Theory]
    [InlineData("/events?x=1", "/events?x=1")]
    [InlineData("https://evil.example/", "/")]
    [InlineData("//evil.example/x", "/")]
    [InlineData("javascript:alert(1)", "/")]
    [InlineData(null, "/")]
    public void The_address_in_a_push_is_site_relative_only(string? url, string expected) => Assert.Equal(expected, PushPayload.SafeUrl(url));

    [Fact]
    public void A_huge_body_is_cut_to_fit_and_still_fits_one_record()
    {
        var bytes = PushPayload.Build(Message(body: new string('x', 8000)), DateTimeOffset.UtcNow);
        Assert.True(bytes.Length <= PushPayload.MaxBytes);
        Assert.True(bytes.Length <= WebPushCrypto.MaxPlaintext);
    }

    [Fact]
    public void The_topic_is_short_url_safe_and_the_same_for_the_same_tag()
    {
        var topic = PushPayload.Topic("gift:ABC");
        Assert.NotNull(topic);
        Assert.Equal(22, topic!.Length);
        Assert.Matches("^[A-Za-z0-9_-]+$", topic);
        Assert.Equal(topic, PushPayload.Topic("gift:ABC"));
        Assert.NotEqual(topic, PushPayload.Topic("gift:XYZ"));
        Assert.Null(PushPayload.Topic(""));
    }

    [Theory]
    [InlineData(HttpStatusCode.Created, SendOutcome.Sent)]
    [InlineData(HttpStatusCode.OK, SendOutcome.Sent)]
    [InlineData(HttpStatusCode.Accepted, SendOutcome.Sent)]
    [InlineData(HttpStatusCode.NotFound, SendOutcome.Gone)]
    [InlineData(HttpStatusCode.Gone, SendOutcome.Gone)]
    [InlineData(HttpStatusCode.TooManyRequests, SendOutcome.Retry)]
    [InlineData(HttpStatusCode.InternalServerError, SendOutcome.Retry)]
    [InlineData(HttpStatusCode.ServiceUnavailable, SendOutcome.Retry)]
    [InlineData(HttpStatusCode.BadRequest, SendOutcome.Permanent)]
    [InlineData(HttpStatusCode.Forbidden, SendOutcome.Permanent)]
    [InlineData(HttpStatusCode.RequestEntityTooLarge, SendOutcome.Permanent)]
    public void An_answer_of_the_push_service_counts_as_the_spec_says(HttpStatusCode status, SendOutcome expected) =>
        Assert.Equal(expected, WebPushSender.Classify(status, null, DateTimeOffset.UtcNow).Outcome);

    [Fact]
    public void A_retry_honours_Retry_After_in_seconds_or_as_a_date()
    {
        var now = new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);
        Assert.Equal(TimeSpan.FromSeconds(90), WebPushSender.Classify(HttpStatusCode.TooManyRequests, new RetryConditionHeaderValue(TimeSpan.FromSeconds(90)), now).RetryAfter);
        Assert.Equal(TimeSpan.FromMinutes(5), WebPushSender.Classify(HttpStatusCode.ServiceUnavailable, new RetryConditionHeaderValue(now.AddMinutes(5)), now).RetryAfter);
        Assert.Null(WebPushSender.Classify(HttpStatusCode.ServiceUnavailable, null, now).RetryAfter);
    }

    [Fact]
    public void The_error_text_of_a_failed_send_never_holds_an_address()
    {
        var result = WebPushSender.Classify(HttpStatusCode.Forbidden, null, DateTimeOffset.UtcNow);
        Assert.DoesNotContain("http", result.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void The_rate_gate_allows_the_limit_then_waits_for_the_window()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var gate = new PushRateGate(clock);
        for (var i = 0; i < 3; i++)
            Assert.True(gate.TryTake("a", 3, TimeSpan.FromHours(1)));
        Assert.False(gate.TryTake("a", 3, TimeSpan.FromHours(1)));
        Assert.True(gate.TryTake("b", 3, TimeSpan.FromHours(1))); // another key has its own allowance
        clock.Advance(TimeSpan.FromMinutes(61));
        Assert.True(gate.TryTake("a", 3, TimeSpan.FromHours(1)));
        Assert.True(gate.TryTake("a", 0, TimeSpan.FromHours(1))); // 0 means no limit
    }

    [Fact]
    public void Every_push_setting_has_a_default_a_label_and_help_in_both_languages_and_the_keys_are_secret_or_plain_as_the_spec_says()
    {
        var defs = SettingsCatalog.All.Where(d => d.Group == NotifySettings.PushGroup).ToList();
        Assert.True(defs.Count >= 14);
        foreach (var def in defs)
        {
            Assert.Matches("^[a-z0-9_.]+$", def.Key);
            foreach (var lang in new[] { "en", "ar" })
            {
                var culture = System.Globalization.CultureInfo.GetCultureInfo(lang);
                Assert.NotEqual(def.LabelKey, NotificationRenderer.Text(def.LabelKey, culture));
                Assert.NotEqual(def.HelpKey, NotificationRenderer.Text(def.HelpKey, culture));
            }
        }

        Assert.True(SettingsCatalog.Find("notify.push.vapid_private_key_protected").Sensitive);
        Assert.False(SettingsCatalog.Find("notify.push.vapid_public_key").Sensitive);
        Assert.Equal("", SettingsCatalog.Find("notify.push.vapid_private_key_protected").Default);
        Assert.Equal(60, SettingsCatalog.Find("notify.push.max_title").Default);
        Assert.Equal(140, SettingsCatalog.Find("notify.push.max_body").Default);
        Assert.Equal(5, SettingsCatalog.Find("notify.push.max_per_user").Default);
        Assert.Equal(20, SettingsCatalog.Find("notify.push.subscribe_per_hour").Default);
        Assert.Equal(86400, SettingsCatalog.Find("notify.push.max_ttl_seconds").Default);
        Assert.Equal("normal", SettingsCatalog.Find("notify.push.urgency").Default);
        Assert.Equal(Hosts, (IEnumerable<string>)SettingsCatalog.Find("notify.push.allowed_hosts").Default);
    }

    [Fact]
    public void The_vapid_subject_must_be_empty_or_a_mailto_or_https_address()
    {
        var def = SettingsCatalog.Find("notify.push.vapid_subject");
        Assert.NotNull(SettingValues.Parse(def, JsonSerializer.Serialize("http://x.example")).Error);
        Assert.NotNull(SettingValues.Parse(def, JsonSerializer.Serialize("owner@example.test")).Error);
        Assert.Null(SettingValues.Parse(def, JsonSerializer.Serialize("mailto:owner@example.test")).Error);
        Assert.Null(SettingValues.Parse(def, JsonSerializer.Serialize("https://example.test")).Error);
        Assert.Null(SettingValues.Parse(def, JsonSerializer.Serialize("")).Error);
    }

    [Fact]
    public void The_push_page_texts_and_the_feature_exist_in_both_languages()
    {
        Assert.Equal("signed-in", FeatureCatalog.Find(NotifyFeatures.Push)?.Audience);
        var keys = new[]
        {
            "Feature.notifications.push.Name", "Feature.notifications.push.Description", "Notify.Push.Test.Title", "Notify.Push.Test.Body",
            "Notify.Device.Title", "Notify.Device.Unsupported", "Notify.Device.IosInstall", "Notify.Device.Blocked", "Notify.Device.On",
            "Notify.Device.TurnOn", "Notify.Device.SendTest", "Notify.Device.Remove", "Admin.Tab.NotifyPush", "Admin.Notify.Push.Heading",
            "Admin.Notify.Push.Generate", "Admin.Notify.Push.Stale", "Notify.Error.VapidSubject", "Admin.Notify.Push.Test.Button", "Admin.Notify.Push.Test.NoAccount",
            "Admin.Notify.Push.ChannelOff", "Admin.Notify.Push.NoSubject",
        };
        foreach (var key in keys)
        {
            var en = NotificationRenderer.Text(key, System.Globalization.CultureInfo.GetCultureInfo("en"));
            var ar = NotificationRenderer.Text(key, System.Globalization.CultureInfo.GetCultureInfo("ar"));
            Assert.NotEqual(key, en);
            Assert.NotEqual(key, ar);
            Assert.NotEqual(en, ar);
        }
    }

    [Fact]
    public void The_service_worker_loads_the_push_handlers_and_the_handlers_file_defines_the_three_events()
    {
        Assert.Contains("/js/k/sw-push.js", Kingshot_Utils.Features.Pwa.PwaWorker.ExtensionScripts);
        var path = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..");
        var file = FindUp("Kingshot-Utils/wwwroot/js/k/sw-push.js");
        var js = File.ReadAllText(file, Encoding.UTF8);
        foreach (var ev in new[] { "\"push\"", "\"notificationclick\"", "\"pushsubscriptionchange\"" })
            Assert.Contains(ev, js, StringComparison.Ordinal);
        Assert.DoesNotContain("\"fetch\"", js, StringComparison.Ordinal);
        Assert.Contains("/notifications/push/renew", js, StringComparison.Ordinal);
        Assert.Contains("credentials: \"omit\"", js, StringComparison.Ordinal);
        _ = path;
    }

    [Fact]
    public void The_ttl_is_the_message_expiry_capped_by_the_setting()
    {
        var now = new DateTime(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);
        Assert.Equal(86400, PushChannel.Ttl(86400, null, now));
        Assert.Equal(3600, PushChannel.Ttl(86400, now.AddHours(1), now));
        Assert.Equal(86400, PushChannel.Ttl(86400, now.AddDays(3), now));
        Assert.Equal(0, PushChannel.Ttl(86400, now.AddMinutes(-1), now));
    }

    [Fact]
    public void The_setting_keys_are_the_spec_names()
    {
        Assert.Equal("notify.push.vapid_public_key", NotifySettings.PushVapidPublic.Key);
        Assert.Equal("notify.push.vapid_private_key_protected", NotifySettings.PushVapidPrivate.Key);
    }

    [Theory]
    [InlineData("sent", "success", "Admin.Notify.Push.Test.Sent")]
    [InlineData("none", "warn", "Admin.Notify.Push.Test.None")]
    [InlineData("nouser", "info", "Admin.Notify.Push.Test.NoAccount")]
    public void The_admin_test_result_picks_a_notice(string result, string kind, string key)
    {
        var page = new Kingshot_Utils.Features.Notifications.Controllers.PushPage(null, null, false, 0, 0, false, false, false, true, result, 1, 2);
        Assert.Equal((kind, key), page.TestNotice);
    }

    [Fact]
    public void The_admin_test_result_ignores_unknown_values() =>
        Assert.Null(new Kingshot_Utils.Features.Notifications.Controllers.PushPage(null, null, false, 0, 0, false, false, false, true, null, 0, 0).TestNotice);

    private static string FindUp(string relative)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, relative);
            if (File.Exists(candidate))
                return candidate;
            dir = dir.Parent;
        }

        throw new FileNotFoundException(relative);
    }
}

using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Features.GiftCodes;
using Kingshot_Utils.Features.Notifications;
using Kingshot_Utils.Features.Notifications.Push;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using static Kingshot_Utils.Tests.Accounts.SignInFlowTests;

namespace Kingshot_Utils.Tests.Notifications;

/// <summary>A sender that records what would be posted and answers from a script (accepted when the script is empty).</summary>
internal sealed class FakeWebPushSender : IWebPushSender
{
    public ConcurrentQueue<SendResult> Script { get; } = new();
    public ConcurrentQueue<PushRequest> Posted { get; } = new();

    public Task<SendResult> SendAsync(PushRequest request, CancellationToken ct)
    {
        Posted.Enqueue(request);
        return Task.FromResult(Script.TryDequeue(out var next) ? next : SendResult.Sent);
    }
}

/// <summary>
/// The exit check of stage 0 in miniature: a new gift code becomes a push on the user's device through the real push channel, store and
/// notifier core, with a fake sender in place of the network. Runs on a throwaway test database.
/// </summary>
public sealed class PushPipelineTests
{
    private static readonly DateTime Now = NotifyKit.Start.UtcDateTime;

    private static (NotifyKit Kit, FakeWebPushSender Sender) NewKit()
    {
        var sender = new FakeWebPushSender();
        var kit = new NotifyKit(s =>
        {
            // The real push channel replaces the kit's fake one, and posts go to the fake sender.
            foreach (var fake in s.Where(d => d.ServiceType == typeof(INotificationChannel) && d.ImplementationInstance is FakePush).ToList())
                s.Remove(fake);
            s.AddSingleton<INotificationChannel>(sp => sp.GetRequiredService<PushChannel>());
            s.AddSingleton<IWebPushSender>(sender);
        });
        return (kit, sender);
    }

    private static (string P256dh, string Auth) BrowserKeys()
    {
        using var key = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        return (WebPushCrypto.ToBase64Url(WebPushCrypto.PublicPoint(key)), WebPushCrypto.ToBase64Url(RandomNumberGenerator.GetBytes(16)));
    }

    private static async Task<long> DeviceAsync(NotifyKit k, long userId, string name = "a")
    {
        var (p, a) = BrowserKeys();
        await k.Get<PushSubscriptionStore>().UpsertAsync(userId, "https://fcm.googleapis.com/fcm/send/" + name, p, a, "Chrome on Android", 5, CancellationToken.None);
        return await k.Db.ExecuteScalarAsync<long>("SELECT id FROM push_subscription WHERE user_id = @userId ORDER BY id DESC LIMIT 1", new { userId });
    }

    private static async Task ReadyAsync(NotifyKit k)
    {
        await k.Get<PushKeyService>().GenerateAsync("test", "https://site.test", CancellationToken.None);
        await k.PushOnAsync();
    }

    [Fact]
    public async Task A_new_gift_code_reaches_the_users_device_as_a_push_and_marks_it_worked()
    {
        var (k, sender) = NewKit();
        using var _ = k;
        await ReadyAsync(k);
        var user = await k.UserAsync("phone");
        var device = await DeviceAsync(k, user);
        await k.Get<IDomainEventPublisher>().PublishAsync(new GiftCodePublished(1, "SPRING7", Now.AddDays(2), Now));
        await k.RunAllAsync();

        var post = Assert.Single(sender.Posted);
        Assert.Equal("https://fcm.googleapis.com/fcm/send/a", post.To.Endpoint);
        using var doc = System.Text.Json.JsonDocument.Parse(post.Payload);
        Assert.Contains("SPRING7", doc.RootElement.GetProperty("body").GetString());
        Assert.Equal("/gift-codes", doc.RootElement.GetProperty("url").GetString());
        var push = Assert.Single(await k.DeliveriesAsync("push", user));
        Assert.Equal("sent", push.Status);
        Assert.NotNull(await k.Db.ExecuteScalarAsync<DateTime?>("SELECT last_ok_utc FROM push_subscription WHERE id = @device", new { device }));
    }

    [Fact]
    public async Task A_user_with_no_device_gets_no_push_row_and_a_stale_device_after_new_keys_counts_for_nothing()
    {
        var (k, sender) = NewKit();
        using var _ = k;
        await ReadyAsync(k);
        var without = await k.UserAsync("without");
        var stale = await k.UserAsync("stale");
        await DeviceAsync(k, stale);
        var store = k.Get<PushSubscriptionStore>();
        Assert.Equal(1, await store.CountForUserAsync(stale));
        await k.Get<PushKeyService>().GenerateAsync("test", "https://site.test", CancellationToken.None);
        Assert.Equal(0, await store.CountForUserAsync(stale));
        Assert.Equal(1, await store.StaleCountAsync(CancellationToken.None));
        Assert.True((await store.DevicesAsync(stale, CancellationToken.None)).Single().Stale);

        await k.Get<IDomainEventPublisher>().PublishAsync(new GiftCodePublished(2, "AAA", Now.AddDays(1), Now));
        await k.RunAllAsync();
        Assert.Empty(sender.Posted);
        Assert.Empty(await k.DeliveriesAsync("push", without));
        Assert.Empty(await k.DeliveriesAsync("push", stale));
    }

    [Fact]
    public async Task A_404_or_410_removes_the_device_at_once_and_other_failures_only_count()
    {
        var (k, sender) = NewKit();
        using var _ = k;
        await ReadyAsync(k);
        var user = await k.UserAsync("u");
        var gone = await DeviceAsync(k, user, "gone");
        var flaky = await DeviceAsync(k, user, "flaky");
        sender.Script.Enqueue(new SendResult(SendOutcome.Gone, "subscription gone")); // first device: removed
        sender.Script.Enqueue(new SendResult(SendOutcome.Permanent, "push service answered 403")); // second device: counted, kept
        await k.Get<IDomainEventPublisher>().PublishAsync(new GiftCodePublished(3, "BBB", Now.AddDays(1), Now));
        await k.RunAllAsync();

        Assert.Equal(0, await k.Db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM push_subscription WHERE id = @gone", new { gone }));
        Assert.Equal(1, await k.Db.ExecuteScalarAsync<int>("SELECT fail_count FROM push_subscription WHERE id = @flaky", new { flaky }));
        var push = Assert.Single(await k.DeliveriesAsync("push", user));
        Assert.Equal("failed", push.Status); // no device accepted it
    }

    [Fact]
    public async Task A_message_is_sent_when_one_of_two_devices_takes_it()
    {
        var (k, sender) = NewKit();
        using var _ = k;
        await ReadyAsync(k);
        var user = await k.UserAsync("two");
        await DeviceAsync(k, user, "one");
        await DeviceAsync(k, user, "two");
        sender.Script.Enqueue(new SendResult(SendOutcome.Retry, "push service answered 503"));
        await k.Get<IDomainEventPublisher>().PublishAsync(new GiftCodePublished(4, "CCC", Now.AddDays(1), Now));
        await k.RunAllAsync();
        Assert.Equal(2, sender.Posted.Count);
        Assert.Equal("sent", Assert.Single(await k.DeliveriesAsync("push", user)).Status);
    }

    [Fact]
    public async Task The_oldest_device_is_replaced_past_the_limit_and_the_same_endpoint_is_one_device()
    {
        var (k, _) = NewKit();
        using var _ = k;
        await ReadyAsync(k);
        var user = await k.UserAsync("max");
        var store = k.Get<PushSubscriptionStore>();
        var (p, a) = BrowserKeys();
        for (var i = 0; i < 4; i++)
        {
            k.Clock.Advance(TimeSpan.FromMinutes(1));
            await store.UpsertAsync(user, "https://fcm.googleapis.com/fcm/send/d" + i, p, a, null, 3, CancellationToken.None);
        }

        var devices = await store.TargetsAsync(user, CancellationToken.None);
        Assert.Equal(3, devices.Count);
        Assert.DoesNotContain(devices, d => d.Endpoint.EndsWith("/d0", StringComparison.Ordinal)); // the oldest went
        await store.UpsertAsync(user, "https://fcm.googleapis.com/fcm/send/d3", p, a, "Chrome", 3, CancellationToken.None);
        Assert.Equal(3, (await store.TargetsAsync(user, CancellationToken.None)).Count);
    }

    [Fact]
    public async Task The_endpoint_and_keys_are_stored_encrypted_and_renew_swaps_them_by_the_old_endpoint()
    {
        var (k, _) = NewKit();
        using var _ = k;
        await ReadyAsync(k);
        var user = await k.UserAsync("renew");
        await DeviceAsync(k, user, "old");
        var stored = await k.Db.ExecuteScalarAsync<string>("SELECT endpoint_protected FROM push_subscription WHERE user_id = @user", new { user });
        var hash = await k.Db.ExecuteScalarAsync<string>("SELECT endpoint_hash FROM push_subscription WHERE user_id = @user", new { user });
        Assert.DoesNotContain("fcm.googleapis.com", stored, StringComparison.Ordinal);
        Assert.Equal(PushSubscriptionStore.HashEndpoint("https://fcm.googleapis.com/fcm/send/old"), hash);

        var store = k.Get<PushSubscriptionStore>();
        var (p, a) = BrowserKeys();
        Assert.False(await store.RenewAsync("https://fcm.googleapis.com/fcm/send/unknown", "https://fcm.googleapis.com/fcm/send/x", p, a, CancellationToken.None));
        Assert.True(await store.RenewAsync("https://fcm.googleapis.com/fcm/send/old", "https://fcm.googleapis.com/fcm/send/new", p, a, CancellationToken.None));
        Assert.Equal("https://fcm.googleapis.com/fcm/send/new", Assert.Single(await store.TargetsAsync(user, CancellationToken.None)).Endpoint);
    }

    [Fact]
    public async Task Deleting_the_account_deletes_its_devices_and_a_user_can_only_remove_their_own()
    {
        var (k, _) = NewKit();
        using var _ = k;
        await ReadyAsync(k);
        var mine = await k.UserAsync("mine");
        var theirs = await k.UserAsync("theirs");
        var device = await DeviceAsync(k, theirs);
        var store = k.Get<PushSubscriptionStore>();
        Assert.False(await store.RemoveAsync(mine, device, CancellationToken.None));
        await k.Db.ExecuteAsync("DELETE FROM users WHERE id = @theirs", new { theirs });
        Assert.Equal(0, await k.Db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM push_subscription WHERE id = @device", new { device }));
    }

    [Fact]
    public async Task A_renewal_made_for_older_keys_stays_stale_so_home_still_asks()
    {
        var (k, _) = NewKit();
        using var _ = k;
        await ReadyAsync(k);
        var user = await k.UserAsync("renew-stale");
        await DeviceAsync(k, user, "before");
        var store = k.Get<PushSubscriptionStore>();
        await k.Get<PushKeyService>().GenerateAsync("test", "https://site.test", CancellationToken.None);
        Assert.Equal(0, await store.CountForUserAsync(user));

        // The worker renews with the old subscription's options, i.e. the old key: the row must not start counting as current.
        var (p, a) = BrowserKeys();
        Assert.True(await store.RenewAsync("https://fcm.googleapis.com/fcm/send/before", "https://fcm.googleapis.com/fcm/send/after", p, a, CancellationToken.None));
        Assert.Equal(0, await store.CountForUserAsync(user));
        Assert.True(Assert.Single(await store.DevicesAsync(user, CancellationToken.None)).Stale);
    }

    [Fact]
    public async Task The_lock_screen_default_applies_only_to_users_who_never_saved_the_switch()
    {
        var (k, sender) = NewKit();
        using var _ = k;
        await ReadyAsync(k);
        await k.SetAsync("notify.push.hide_details_default", "true");
        var unset = await k.UserAsync("hide-unset");
        var saidNo = await k.UserAsync("hide-no");
        await DeviceAsync(k, unset, "unset");
        await DeviceAsync(k, saidNo, "no");
        await k.Db.ExecuteAsync("INSERT INTO notification_user_settings (user_id, quiet_enabled, hide_details, updated_utc) VALUES (@saidNo, 0, 0, @now)", new { saidNo, now = Now });

        await k.Get<IDomainEventPublisher>().PublishAsync(new GiftCodePublished(9, "HIDE9", Now.AddDays(1), Now));
        await k.RunAllAsync();

        string Body(string device)
        {
            var post = sender.Posted.Single(p => p.To.Endpoint.EndsWith("/" + device, StringComparison.Ordinal));
            using var doc = System.Text.Json.JsonDocument.Parse(post.Payload);
            return doc.RootElement.GetProperty("body").GetString() ?? "";
        }

        Assert.DoesNotContain("HIDE9", Body("unset"), StringComparison.Ordinal);
        Assert.Contains("HIDE9", Body("no"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Push_has_no_keys_until_the_owner_generates_them_and_the_private_key_never_appears_in_a_listing()
    {
        var (k, _) = NewKit();
        using var _ = k;
        var keys = k.Get<PushKeyService>();
        Assert.Null(keys.Current());
        var pub = await keys.GenerateAsync("test", "https://site.test", CancellationToken.None);
        // With no subject set, generating saves the site's https address as the subject, so a restart still signs with it.
        Assert.Equal("https://site.test", k.Settings.Current(NotifySettings.PushVapidSubject));
        await k.Settings.ResetAsync("notify.push.vapid_subject", "test");
        Assert.Equal(pub, keys.Current()!.PublicKey);
        var private_ = keys.Current()!.PrivateKey;
        foreach (var s in await k.Settings.ListAsync("notifypush", null))
            Assert.DoesNotContain(private_, s.Value?.ToString() ?? "", StringComparison.Ordinal);
        Assert.Null(await k.Db.ExecuteScalarAsync<string?>("SELECT value_json FROM app_settings WHERE setting_key = 'notify.push.vapid_private_key_protected' AND CAST(value_json AS CHAR) LIKE @p", new { p = "%" + private_ + "%" }));
    }

    // ---- the endpoints, as a signed-in browser calls them ----

    private static SiteFactory NewSite(IWebPushSender? sender = null) =>
        TestSignInStartupFilter.UseTestSignIn(new SiteFactory().ConfigureTestServices(s =>
        {
            if (sender is not null)
                s.AddSingleton(sender);
        }));

    [Fact]
    public async Task The_config_endpoint_is_off_without_keys_and_gives_the_public_key_once_push_is_ready()
    {
        using var f = NewSite();
        var s = await UserSession.SignedInAsync(f, Id("Google", "p1", name: "Push One"));
        var off = await (await s.GetAsync("/notifications/push/config")).Content.ReadAsStringAsync();
        Assert.Contains("\"enabled\":false", off);
        var settings = f.Services.GetRequiredService<Kingshot_Utils.Settings.ISettings>();
        var pub = await f.Services.GetRequiredService<PushKeyService>().GenerateAsync("test", "https://site.test", CancellationToken.None);
        await settings.SetAsync("notify.channel.push.enabled", "true", "test");
        var on = await (await s.GetAsync("/notifications/push/config")).Content.ReadAsStringAsync();
        Assert.Contains("\"enabled\":true", on);
        Assert.Contains(pub, on, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_guest_cannot_use_the_device_endpoints_and_renew_answers_404_for_an_unknown_endpoint()
    {
        using var f = NewSite();
        var guest = new UserSession(f);
        Assert.NotEqual(HttpStatusCode.OK, (await guest.GetAsync("/notifications/push/config")).StatusCode);
        var renew = new StringContent("""{"oldEndpoint":"https://fcm.googleapis.com/fcm/send/none","subscription":{"endpoint":"https://fcm.googleapis.com/fcm/send/new","keys":{"p256dh":"x","auth":"y"}}}""", System.Text.Encoding.UTF8, "application/json");
        Assert.Equal(HttpStatusCode.NotFound, (await guest.Client.PostAsync("/notifications/push/renew", renew)).StatusCode);
    }

    [Fact]
    public async Task The_settings_page_shows_the_device_card_and_lists_devices_with_a_remove_button()
    {
        using var f = NewSite();
        var s = await UserSession.SignedInAsync(f, Id("Google", "p2", name: "Push Two"));
        var settings = f.Services.GetRequiredService<Kingshot_Utils.Settings.ISettings>();
        await f.Services.GetRequiredService<PushKeyService>().GenerateAsync("test", "https://site.test", CancellationToken.None);
        var (p, a) = BrowserKeys();
        await f.Services.GetRequiredService<PushSubscriptionStore>().UpsertAsync(s.UserId!.Value, "https://fcm.googleapis.com/fcm/send/page", p, a, "Chrome on Android", 5, CancellationToken.None);
        var html = await (await s.GetAsync("/notifications/settings")).Content.ReadAsStringAsync();
        Assert.Contains("data-push-card", html);
        Assert.Contains("notify-push.js", html);
        var script = await (await s.GetAsync("/js/k/notify-push.js")).Content.ReadAsStringAsync();
        Assert.DoesNotContain("sessionStorage", script, StringComparison.Ordinal); // a per-tab "synced" marker would outlive a sign-out and keep the device on the old account
        Assert.Contains("Chrome on Android", html);
        Assert.Contains("/notifications/push/remove", html);
        Assert.DoesNotContain("fcm.googleapis.com", html, StringComparison.Ordinal); // the endpoint is a secret and never in a page
        _ = settings;
    }

    private static async Task<HttpResponseMessage> PostJsonAsync(UserSession s, string url, string json)
    {
        var html = await (await s.GetAsync("/notifications/settings")).Content.ReadAsStringAsync();
        var token = System.Text.RegularExpressions.Regex.Match(html, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;
        Assert.NotEmpty(token);
        using var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json") };
        req.Headers.Add("RequestVerificationToken", token);
        return await s.SendAsync(req);
    }

    [Fact]
    public async Task With_the_master_switch_off_subscribe_and_test_refuse_like_config_does()
    {
        using var f = NewSite(new FakeWebPushSender());
        var s = await UserSession.SignedInAsync(f, Id("Google", "p3", name: "Push Three"));
        var settings = f.Services.GetRequiredService<Kingshot_Utils.Settings.ISettings>();
        await f.Services.GetRequiredService<PushKeyService>().GenerateAsync("test", "https://site.test", CancellationToken.None);
        await settings.SetAsync("notify.channel.push.enabled", "true", "test");
        await settings.SetAsync("notify.enabled", "false", "test");
        var (p, a) = BrowserKeys();
        var body = "{\"endpoint\":\"https://fcm.googleapis.com/fcm/send/off\",\"keys\":{\"p256dh\":\"" + p + "\",\"auth\":\"" + a + "\"}}";

        Assert.Contains("\"enabled\":false", await (await s.GetAsync("/notifications/push/config")).Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await PostJsonAsync(s, "/notifications/push/subscribe", body)).StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await PostJsonAsync(s, "/notifications/push/test", "{}")).StatusCode);
        Assert.Equal(0, await f.Services.GetRequiredService<PushSubscriptionStore>().CountForUserAsync(s.UserId!.Value));

        await settings.SetAsync("notify.enabled", "true", "test");
        Assert.Equal(HttpStatusCode.OK, (await PostJsonAsync(s, "/notifications/push/subscribe", body)).StatusCode);
    }

    [Fact]
    public async Task Signing_out_drops_this_browsers_device_and_keeps_the_users_other_devices()
    {
        using var f = NewSite(new FakeWebPushSender());
        var s = await UserSession.SignedInAsync(f, Id("Google", "p4", name: "Push Four"));
        await f.Services.GetRequiredService<PushKeyService>().GenerateAsync("test", "https://site.test", CancellationToken.None);
        var store = f.Services.GetRequiredService<PushSubscriptionStore>();
        var (p, a) = BrowserKeys();
        var user = s.UserId!.Value;
        await store.UpsertAsync(user, "https://fcm.googleapis.com/fcm/send/laptop", p, a, "Chrome", 5, CancellationToken.None);
        await store.UpsertAsync(user, "https://fcm.googleapis.com/fcm/send/phone", p, a, "Chrome", 5, CancellationToken.None);
        Assert.Equal(2, await store.CountForUserAsync(user));

        var res = await s.PostFormAsync("/account", "/signout", new() { ["pushEndpoint"] = "https://fcm.googleapis.com/fcm/send/laptop" });

        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.False(s.HasCookie(UserSession.UserCookie));
        Assert.Equal(1, await store.CountForUserAsync(user));
        Assert.False(await store.RemoveByEndpointAsync(user, "https://fcm.googleapis.com/fcm/send/laptop", CancellationToken.None)); // already gone
        var audit = await f.Services.GetRequiredService<Kingshot_Utils.Audit.AuditLog>()
            .SearchAsync(new Kingshot_Utils.Audit.AuditQuery(Action: "auth.signout"), Kingshot_Utils.Paging.KeysetRequest.FirstPage(50));
        var row = Assert.Single(audit.Rows);
        Assert.Contains("pushEndpoint=***", row.Details); // the endpoint is a secret send address and never lands in the audit log
        Assert.DoesNotContain("fcm.googleapis.com", row.Details!, StringComparison.Ordinal);
    }
}

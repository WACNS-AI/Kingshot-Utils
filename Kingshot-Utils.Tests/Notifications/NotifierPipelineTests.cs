using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Features.GiftCodes;
using Kingshot_Utils.Features.Notifications;
using Kingshot_Utils.Features.Notifications.Handlers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Kingshot_Utils.Tests.Notifications;

/// <summary>Message to fan-out to delivery, against the test schema with a fake clock and fake channels.</summary>
public sealed class NotifierPipelineTests
{
    private static readonly DateTime Now = NotifyKit.Start.UtcDateTime;

    private static Task PublishCodeAsync(NotifyKit k, long id, string code, DateTime? expires = null) =>
        k.Get<IDomainEventPublisher>().PublishAsync(new GiftCodePublished(id, code, expires, Now));

    private static Task<IReadOnlyList<MessageRow>> MessagesAsync(NotifyKit k) =>
        k.Db.QueryAsync<MessageRow>("SELECT * FROM notification_message ORDER BY id");

    [Fact]
    public async Task A_published_code_writes_one_message_and_a_second_publish_of_the_same_code_writes_none()
    {
        using var k = new NotifyKit();
        await PublishCodeAsync(k, 7, "SPRING7", Now.AddDays(2));
        await PublishCodeAsync(k, 7, "SPRING7", Now.AddDays(2));

        var m = Assert.Single(await MessagesAsync(k));
        Assert.Equal(NotifyTypes.GiftCodeNew, m.TypeKey);
        Assert.Equal("code:7", m.DedupeKey);
        Assert.Equal("users", m.Scope);
        Assert.Equal("pending", m.State);
        Assert.Equal(Now.AddDays(2), m.ExpiresUtc);
        Assert.Equal("/gift-codes", m.Url);
    }

    [Fact]
    public async Task A_supplied_expiry_is_kept_even_when_it_is_already_past()
    {
        using var k = new NotifyKit();
        var past = Now.AddHours(-1);
        await k.Notifier.PublishAsync(NotifyKit.Intent(NotifyTypes.GiftCodeNew, "code:99", item: "GONE", expires: past));
        Assert.Equal(past, Assert.Single(await MessagesAsync(k)).ExpiresUtc);
    }

    [Fact]
    public async Task The_reconcile_sweep_skips_codes_that_have_already_expired()
    {
        using var k = new NotifyKit();
        await k.Db.ExecuteAsync(
            "INSERT INTO gift_codes (code, status, first_seen_utc, published_utc, expires_utc, origin) VALUES ('DEAD1', 'active', @now, @now, @past, 'owner')",
            new { now = Now, past = Now.AddMinutes(-5) }
        );
        Assert.Equal(0, await k.Get<GiftCodeReconciler>().RunOnceAsync(CancellationToken.None));
        Assert.Equal(0, await k.MessageCountAsync());
    }

    [Fact]
    public async Task A_code_with_no_expiry_lives_for_the_types_ttl()
    {
        using var k = new NotifyKit();
        await PublishCodeAsync(k, 8, "NOEXPIRY");
        var m = Assert.Single(await MessagesAsync(k));
        Assert.Equal(Now.AddHours(24), m.ExpiresUtc);
    }

    [Fact]
    public async Task Fan_out_gives_each_active_user_one_in_app_row_and_skips_banned_and_long_absent_users()
    {
        using var k = new NotifyKit();
        var active = await k.UserAsync("active");
        var away = await k.UserAsync("away", lastSeen: Now.AddDays(-60));
        var banned = await k.UserAsync("banned", banned: true);
        await PublishCodeAsync(k, 1, "AAA");
        await k.Fanout.RunOnceAsync(CancellationToken.None);

        var rows = await k.DeliveriesAsync();
        Assert.Contains(rows, r => r.UserId == active && r.Channel == "inapp" && r.Status == "queued");
        Assert.DoesNotContain(rows, r => r.UserId == away);
        Assert.DoesNotContain(rows, r => r.UserId == banned);
        Assert.Equal("fanned", Assert.Single(await MessagesAsync(k)).State);

        // A second pass changes nothing (the message is fanned, and a unique key guards each row anyway).
        var before = rows.Count;
        await k.Fanout.RunOnceAsync(CancellationToken.None);
        Assert.Equal(before, (await k.DeliveriesAsync()).Count);
    }

    [Fact]
    public async Task Fan_out_makes_push_rows_only_for_users_with_a_device_and_who_have_the_type_on()
    {
        using var k = new NotifyKit();
        await k.PushOnAsync();
        var withDevice = await k.UserAsync("device");
        var noDevice = await k.UserAsync("nodevice");
        var optedOff = await k.UserAsync("off");
        k.Push.Devices.Add(withDevice);
        k.Push.Devices.Add(optedOff);
        await k.PrefAsync(optedOff, NotifyTypes.GiftCodeNew, "push", false);
        await PublishCodeAsync(k, 2, "BBB");
        await k.Fanout.RunOnceAsync(CancellationToken.None);

        var push = await k.DeliveriesAsync("push");
        Assert.Equal([withDevice], push.Select(p => p.UserId!.Value).ToList());
        var inbox = (await k.DeliveriesAsync("inapp")).Select(r => r.UserId!.Value).ToHashSet();
        Assert.Contains(withDevice, inbox);
        Assert.Contains(noDevice, inbox);
        Assert.Contains(optedOff, inbox);
    }

    [Fact]
    public async Task A_user_who_turned_in_app_off_for_the_type_gets_no_inbox_row()
    {
        using var k = new NotifyKit();
        var u = await k.UserAsync("quiet-inbox");
        await k.PrefAsync(u, NotifyTypes.GiftCodeNew, "inapp", false);
        await PublishCodeAsync(k, 3, "CCC");
        await k.Fanout.RunOnceAsync(CancellationToken.None);
        Assert.Empty(await k.DeliveriesAsync(userId: u));
    }

    [Fact]
    public async Task In_app_delivery_waits_for_the_merge_window_then_is_sent()
    {
        using var k = new NotifyKit();
        var u = await k.UserAsync("inbox");
        await PublishCodeAsync(k, 4, "DDD");
        await k.Fanout.RunOnceAsync(CancellationToken.None);
        await k.Delivery.RunOnceAsync(CancellationToken.None);
        Assert.Equal("queued", Assert.Single(await k.DeliveriesAsync(userId: u)).Status);

        k.Clock.Advance(TimeSpan.FromSeconds(121));
        await k.Delivery.RunOnceAsync(CancellationToken.None);
        var d = Assert.Single(await k.DeliveriesAsync(userId: u));
        Assert.Equal("sent", d.Status);
        Assert.NotNull(d.SentUtc);
    }

    [Fact]
    public async Task Three_codes_in_one_window_become_one_merged_push_and_one_inbox_row_per_user()
    {
        using var k = new NotifyKit();
        await k.PushOnAsync();
        var u = await k.UserAsync("merge");
        k.Push.Devices.Add(u);
        await PublishCodeAsync(k, 11, "AAA");
        await PublishCodeAsync(k, 12, "BBB");
        await PublishCodeAsync(k, 13, "CCC");
        await k.RunAllAsync();

        var push = Assert.Single(k.Push.Sent);
        Assert.Contains("3 new gift codes", push.Message.Body);
        Assert.Contains("AAA", push.Message.Body);
        Assert.Contains("CCC", push.Message.Body);
        Assert.Equal(3, push.Message.Count);

        foreach (var channel in new[] { "push", "inapp" })
        {
            var rows = await k.DeliveriesAsync(channel, u);
            Assert.Equal(3, rows.Count);
            Assert.Equal(1, rows.Count(r => r.Status == "sent"));
            Assert.Equal(2, rows.Count(r => r is { Status: "skipped", SkipReason: SkipReasons.Merged }));
            Assert.Contains("\"count\"", rows.Single(r => r.Status == "sent").Args);
        }
    }

    [Fact]
    public async Task A_single_code_renders_with_its_expiry_time_in_the_users_zone()
    {
        using var k = new NotifyKit();
        await k.PushOnAsync();
        var u = await k.UserAsync("zone", zone: "Africa/Cairo");
        k.Push.Devices.Add(u);
        await PublishCodeAsync(k, 21, "ZONE1", Now.AddDays(1)); // 2026-12-08 12:00 UTC = 14:00 in Cairo
        await k.RunAllAsync();
        var sent = Assert.Single(k.Push.Sent);
        Assert.Equal("New gift code", sent.Message.Title);
        Assert.Contains("ZONE1", sent.Message.Body);
        Assert.Contains("14:00", sent.Message.Body);
    }

    [Fact]
    public async Task A_user_whose_language_is_arabic_gets_arabic_text_marked_right_to_left()
    {
        using var k = new NotifyKit();
        await k.PushOnAsync();
        var u = await k.UserAsync("arabic", culture: "ar");
        k.Push.Devices.Add(u);
        await PublishCodeAsync(k, 22, "ARAB1", Now.AddDays(1));
        await k.RunAllAsync();
        var sent = Assert.Single(k.Push.Sent);
        Assert.Equal("رمز هدية جديد", sent.Message.Title);
        Assert.True(sent.Message.IsRtl);
        Assert.Equal("ar", sent.Message.Culture);
    }

    [Fact]
    public async Task Quiet_hours_hold_push_until_they_end_while_the_inbox_is_unaffected()
    {
        using var k = new NotifyKit();
        await k.PushOnAsync();
        await k.SetAsync("notify.type.claim.decided.default.push", "true");
        // 02:00 in Cairo (UTC+2 in December) is 00:00 UTC.
        k.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 8, 0, 0, 0, TimeSpan.Zero));
        var u = await k.UserAsync("night", zone: "Africa/Cairo");
        await k.QuietAsync(u, 23 * 60, 7 * 60);
        k.Push.Devices.Add(u);
        await k.Notifier.PublishAsync(NotifyKit.Intent(NotifyTypes.ClaimDecided, "claim:1", NotifyScope.User, u.ToString()));
        await k.Fanout.RunOnceAsync(CancellationToken.None);
        await k.Delivery.RunOnceAsync(CancellationToken.None);

        var push = Assert.Single(await k.DeliveriesAsync("push", u));
        Assert.Equal("deferred", push.Status);
        Assert.Equal(new DateTime(2026, 12, 8, 5, 0, 0, DateTimeKind.Utc), push.DeliverAfterUtc); // 07:00 Cairo
        Assert.Equal("sent", Assert.Single(await k.DeliveriesAsync("inapp", u)).Status);
        Assert.Empty(k.Push.Sent);

        k.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 8, 5, 0, 1, TimeSpan.Zero));
        await k.Delivery.RunOnceAsync(CancellationToken.None);
        Assert.Equal("sent", Assert.Single(await k.DeliveriesAsync("push", u)).Status);
        Assert.Single(k.Push.Sent);
    }

    [Fact]
    public async Task A_deferred_push_that_expired_before_quiet_hours_end_is_dropped_never_sent_late()
    {
        using var k = new NotifyKit();
        await k.PushOnAsync();
        await k.SetAsync("notify.type.claim.decided.default.push", "true");
        k.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 8, 0, 0, 0, TimeSpan.Zero));
        var u = await k.UserAsync("late", zone: "Africa/Cairo");
        await k.QuietAsync(u, 23 * 60, 7 * 60);
        k.Push.Devices.Add(u);
        var now = k.Clock.GetUtcNow().UtcDateTime;
        await k.Notifier.PublishAsync(
            NotifyKit.Intent(NotifyTypes.ClaimDecided, "claim:2", NotifyScope.User, u.ToString(), expires: now.AddHours(2))
        );
        await k.Fanout.RunOnceAsync(CancellationToken.None);
        await k.Delivery.RunOnceAsync(CancellationToken.None);
        Assert.Equal("deferred", Assert.Single(await k.DeliveriesAsync("push", u)).Status);

        k.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 8, 5, 0, 1, TimeSpan.Zero));
        await k.Delivery.RunOnceAsync(CancellationToken.None);
        var d = Assert.Single(await k.DeliveriesAsync("push", u));
        Assert.Equal(("skipped", SkipReasons.Expired), (d.Status, d.SkipReason));
        Assert.Empty(k.Push.Sent);
    }

    [Fact]
    public async Task The_daily_push_cap_skips_the_extra_push_and_keeps_the_inbox_copy()
    {
        using var k = new NotifyKit();
        await k.PushOnAsync();
        await k.SetAsync("notify.type.claim.decided.default.push", "true");
        await k.SetAsync("notify.cap.push.per_user_per_day", "1");
        var u = await k.UserAsync("capped");
        k.Push.Devices.Add(u);
        await k.Notifier.PublishAsync(NotifyKit.Intent(NotifyTypes.ClaimDecided, "claim:10", NotifyScope.User, u.ToString()));
        await k.Notifier.PublishAsync(NotifyKit.Intent(NotifyTypes.ClaimDecided, "claim:11", NotifyScope.User, u.ToString()));
        await k.RunAllAsync();

        var push = await k.DeliveriesAsync("push", u);
        Assert.Equal(1, push.Count(p => p.Status == "sent"));
        Assert.Equal(1, push.Count(p => p is { Status: "skipped", SkipReason: SkipReasons.Cap }));
        Assert.All(await k.DeliveriesAsync("inapp", u), d => Assert.Equal("sent", d.Status));
    }

    [Fact]
    public async Task A_retry_waits_then_succeeds_a_permanent_error_fails_and_a_gone_endpoint_is_skipped()
    {
        using var k = new NotifyKit();
        await k.PushOnAsync();
        await k.SetAsync("notify.type.claim.decided.default.push", "true");
        var u = await k.UserAsync("retry");
        k.Push.Devices.Add(u);
        k.Push.Script.Enqueue(new SendResult(SendOutcome.Retry, "HttpRequestException"));
        await k.Notifier.PublishAsync(NotifyKit.Intent(NotifyTypes.ClaimDecided, "claim:20", NotifyScope.User, u.ToString()));
        await k.RunAllAsync(TimeSpan.FromSeconds(1));

        var d = Assert.Single(await k.DeliveriesAsync("push", u));
        Assert.Equal(("deferred", 1, "HttpRequestException"), (d.Status, d.Attempts, d.LastError));
        Assert.Equal(Now.AddSeconds(1).AddMinutes(1), d.DeliverAfterUtc);

        k.Clock.Advance(TimeSpan.FromMinutes(1.1));
        await k.Delivery.RunOnceAsync(CancellationToken.None);
        Assert.Equal("sent", Assert.Single(await k.DeliveriesAsync("push", u)).Status);

        k.Push.Script.Enqueue(new SendResult(SendOutcome.Permanent, "bad request"));
        k.Push.Script.Enqueue(new SendResult(SendOutcome.Gone));
        await k.Notifier.PublishAsync(NotifyKit.Intent(NotifyTypes.ClaimDecided, "claim:21", NotifyScope.User, u.ToString()));
        await k.Notifier.PublishAsync(NotifyKit.Intent(NotifyTypes.ClaimDecided, "claim:22", NotifyScope.User, u.ToString()));
        await k.RunAllAsync(TimeSpan.FromSeconds(1));
        var all = (await k.DeliveriesAsync("push", u)).Skip(1).ToList();
        Assert.Contains(all, x => x is { Status: "failed", SkipReason: SkipReasons.Permanent, LastError: "bad request" });
        Assert.Contains(all, x => x is { Status: "skipped", SkipReason: SkipReasons.NoDevice });
    }

    [Fact]
    public async Task A_send_that_keeps_failing_is_marked_failed_after_the_owners_attempt_limit_and_never_pauses_the_channel()
    {
        using var k = new NotifyKit();
        await k.PushOnAsync();
        await k.SetAsync("notify.type.claim.decided.default.push", "true");
        await k.SetAsync("notify.retry.max_attempts", "2");
        var u = await k.UserAsync("giveup");
        k.Push.Devices.Add(u);
        k.Push.Script.Enqueue(new SendResult(SendOutcome.Retry, "e1"));
        k.Push.Script.Enqueue(new SendResult(SendOutcome.Retry, "e2"));
        await k.Notifier.PublishAsync(NotifyKit.Intent(NotifyTypes.ClaimDecided, "claim:30", NotifyScope.User, u.ToString()));
        await k.RunAllAsync(TimeSpan.FromSeconds(1));
        k.Clock.Advance(TimeSpan.FromMinutes(2));
        await k.Delivery.RunOnceAsync(CancellationToken.None);
        var d = Assert.Single(await k.DeliveriesAsync("push", u));
        Assert.Equal(("failed", 2), (d.Status, d.Attempts));
        // The channel is still on: the owner's switch is the only thing that turns it off.
        Assert.True(await k.Settings.GetAsync(new Kingshot_Utils.Settings.SettingKey<bool>("notify.channel.push.enabled")));
    }

    [Fact]
    public async Task A_channel_the_owner_switched_off_skips_its_rows_and_the_master_switch_stops_the_jobs_but_not_the_writing()
    {
        using var k = new NotifyKit();
        var u = await k.UserAsync("off");
        await PublishCodeAsync(k, 40, "OFF1");
        await k.Fanout.RunOnceAsync(CancellationToken.None);
        await k.SetAsync("notify.channel.inapp.enabled", "false");
        k.Clock.Advance(TimeSpan.FromSeconds(125));
        await k.Delivery.RunOnceAsync(CancellationToken.None);
        var d = Assert.Single(await k.DeliveriesAsync(userId: u));
        Assert.Equal(("skipped", SkipReasons.Off), (d.Status, d.SkipReason));

        await k.SetAsync("notify.enabled", "false");
        await PublishCodeAsync(k, 41, "OFF2");
        Assert.Equal(2, await k.MessageCountAsync());
        Assert.Equal(0, await k.Fanout.RunOnceAsync(CancellationToken.None));
        Assert.Equal("pending", (await MessagesAsync(k)).Single(m => m.DedupeKey == "code:41").State);
    }

    [Fact]
    public async Task A_type_the_owner_switched_off_writes_no_message()
    {
        using var k = new NotifyKit();
        await k.SetAsync("notify.type.gift.code.new.enabled", "false");
        var result = await k.Notifier.PublishAsync(NotifyKit.Intent(NotifyTypes.GiftCodeNew, "code:50", item: "X"));
        Assert.Equal(NotifyOutcome.Disabled, result.Outcome);
        Assert.Equal(0, await k.MessageCountAsync());
    }

    [Fact]
    public async Task A_windowed_type_ignores_a_repeat_inside_the_window_and_goes_out_again_after_it()
    {
        using var k = new NotifyKit();
        var intent = NotifyKit.Intent(NotifyTypes.LineupPublished, "lineup:5");
        Assert.Equal(NotifyOutcome.Created, (await k.Notifier.PublishAsync(intent)).Outcome);
        k.Clock.Advance(TimeSpan.FromMinutes(10));
        Assert.Equal(NotifyOutcome.Duplicate, (await k.Notifier.PublishAsync(intent)).Outcome);
        k.Clock.Advance(TimeSpan.FromMinutes(25));
        Assert.Equal(NotifyOutcome.Created, (await k.Notifier.PublishAsync(intent)).Outcome);
        k.Clock.Advance(TimeSpan.FromMinutes(5));
        Assert.Equal(NotifyOutcome.Duplicate, (await k.Notifier.PublishAsync(intent)).Outcome);
        Assert.Equal(2, await k.MessageCountAsync());
    }

    [Fact]
    public async Task Publishing_refuses_an_unknown_type_a_long_key_and_an_absolute_link()
    {
        using var k = new NotifyKit();
        await Assert.ThrowsAsync<ArgumentException>(() => k.Notifier.PublishAsync(NotifyKit.Intent("no.such", "k")));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            k.Notifier.PublishAsync(NotifyKit.Intent(NotifyTypes.SiteChangelog, new string('k', 101)))
        );
        await Assert.ThrowsAsync<ArgumentException>(() =>
            k.Notifier.PublishAsync(NotifyKit.Intent(NotifyTypes.SiteChangelog, "k") with { Url = "https://evil.example/x" })
        );
    }

    [Fact]
    public async Task A_user_scoped_message_goes_to_that_user_only_and_the_owner_scope_to_owners_only()
    {
        using var k = new NotifyKit();
        var a = await k.UserAsync("a");
        var b = await k.UserAsync("b");
        var owner = await k.UserAsync("owner");
        await k.Db.ExecuteAsync("INSERT INTO user_roles (user_id, role_id) VALUES (@owner, 2)", new { owner });
        var first = await k.Notifier.PublishAsync(
            NotifyKit.Intent(NotifyTypes.AccountVerified, "verified:a", NotifyScope.User, a.ToString())
        );
        var second = await k.Notifier.PublishAsync(NotifyKit.Intent(NotifyTypes.AdminRemoval, "removal:1", NotifyScope.Owner));
        await k.Fanout.RunOnceAsync(CancellationToken.None);
        var rows = await k.DeliveriesAsync();
        Assert.Equal([a], rows.Where(r => r.MessageId == first.MessageId).Select(r => r.UserId!.Value).ToList());
        Assert.Equal([owner], rows.Where(r => r.MessageId == second.MessageId).Select(r => r.UserId!.Value).ToList());
        Assert.DoesNotContain(rows, r => r.UserId == b);
    }

    [Fact]
    public async Task A_feature_the_owner_turned_off_cancels_the_alert_and_an_owner_only_feature_reaches_the_owner_alone()
    {
        using var k = new NotifyKit();
        var user = await k.UserAsync("user");
        var owner = await k.UserAsync("owner");
        await k.Db.ExecuteAsync("INSERT INTO user_roles (user_id, role_id) VALUES (@owner, 2)", new { owner });
        var access = k.Get<Kingshot_Utils.Features.Access.FeatureAccessStore>();

        await access.SaveAsync("giftcodes.list", "owner");
        await PublishCodeAsync(k, 60, "OWN1");
        await k.Fanout.RunOnceAsync(CancellationToken.None);
        Assert.Equal([owner], (await k.DeliveriesAsync()).Select(r => r.UserId!.Value).Distinct().ToList());

        await access.SaveAsync("giftcodes.list", "off");
        await PublishCodeAsync(k, 61, "OFF1");
        await k.Fanout.RunOnceAsync(CancellationToken.None);
        Assert.Equal("cancelled", (await MessagesAsync(k)).Single(m => m.DedupeKey == "code:61").State);
        Assert.DoesNotContain(await k.DeliveriesAsync(), r => r.UserId == user);
    }

    [Fact]
    public async Task The_new_audience_grammar_reaches_the_users_the_access_service_lets_in()
    {
        using var k = new NotifyKit();
        var plain = await k.UserAsync("plain");
        var verified = await k.UserAsync("verified");
        await k.Get<Kingshot_Utils.Features.Accounts.GovernorLinkStore>().LinkAsync(verified, "424242");
        await k.Get<Kingshot_Utils.Features.Me.IGovernorVerification>().GrantAsync(verified, "424242", Kingshot_Utils.Features.Me.VerificationMethods.Claim);
        var access = k.Get<Kingshot_Utils.Features.Access.FeatureAccessStore>();
        async Task<List<long>> ReachedAsync(long codeId)
        {
            await PublishCodeAsync(k, codeId, "AUD" + codeId);
            await k.Fanout.RunOnceAsync(CancellationToken.None);
            var message = (await MessagesAsync(k)).Single(m => m.DedupeKey == "code:" + codeId);
            return (await k.DeliveriesAsync()).Where(r => r.MessageId == message.Id).Select(r => r.UserId!.Value).Distinct().Order().ToList();
        }

        // Levels every signed-in user passes, with or without a plan suffix: not owner-only.
        await access.SaveAsync("giftcodes.list", "preview");
        Assert.Equal([plain, verified], await ReachedAsync(70));
        await access.SaveAsync("giftcodes.list", "signed-in|plan:supporter");
        Assert.Equal([plain, verified], await ReachedAsync(71));

        // Verified: only the user the access service judges verified.
        await access.SaveAsync("giftcodes.list", "verified");
        Assert.Equal([verified], await ReachedAsync(72));
    }

    [Fact]
    public async Task A_user_with_active_auto_claim_gets_no_new_code_alert_unless_the_owner_turns_the_rule_off()
    {
        using var k = new NotifyKit();
        var auto = await k.UserAsync("auto");
        var manual = await k.UserAsync("manual");
        await k.Db.ExecuteAsync(
            "INSERT INTO governor_links (user_id, governor_id, linked_utc) VALUES (@auto, '910000777', @now)",
            new { auto, now = Now }
        );
        await k.Db.ExecuteAsync(
            "INSERT INTO gift_code_players (governor_id, source, created_utc, updated_utc) VALUES ('910000777', 'self', @now, @now)",
            new { now = Now }
        );
        await PublishCodeAsync(k, 70, "AUTO1");
        await k.Fanout.RunOnceAsync(CancellationToken.None);
        var ids = (await k.DeliveriesAsync()).Select(r => r.UserId!.Value).ToList();
        Assert.Contains(manual, ids);
        Assert.DoesNotContain(auto, ids);

        await k.SetAsync("notify.giftcode.suppress_when_auto_claim", "false");
        await PublishCodeAsync(k, 71, "AUTO2");
        await k.Fanout.RunOnceAsync(CancellationToken.None);
        Assert.Single(await k.DeliveriesAsync(userId: auto));
    }

    [Fact]
    public async Task An_opted_out_players_queued_deliveries_are_cancelled_and_new_ones_for_them_are_never_made()
    {
        using var k = new NotifyKit();
        var u = await k.UserAsync("player");
        var intent = NotifyKit.Intent(NotifyTypes.ClaimDecided, "claim:80", NotifyScope.User, u.ToString(), governor: "910000888");
        await k.Notifier.PublishAsync(intent);
        await k.Fanout.RunOnceAsync(CancellationToken.None);
        Assert.NotEmpty(await k.DeliveriesAsync(userId: u));

        Assert.True(await k.Notifier.CancelBySubjectAsync("910000888") > 0);
        Assert.Empty(await k.DeliveriesAsync(userId: u));

        await k.Db.ExecuteAsync("INSERT INTO player_removals (governor_id, removed_utc) VALUES ('910000888', @now)", new { now = Now });
        k.Clock.Advance(TimeSpan.FromMinutes(5)); // the removal list is cached for a minute
        await k.Notifier.PublishAsync(intent with { DedupeKey = "claim:81" });
        await k.Fanout.RunOnceAsync(CancellationToken.None);
        Assert.Empty(await k.DeliveriesAsync(userId: u));
    }

    [Fact]
    public async Task A_player_who_opts_out_after_fan_out_has_the_delivery_skipped_at_send_time()
    {
        using var k = new NotifyKit();
        var u = await k.UserAsync("late-optout");
        await k.Notifier.PublishAsync(
            NotifyKit.Intent(NotifyTypes.ClaimDecided, "claim:90", NotifyScope.User, u.ToString(), governor: "910000999")
        );
        await k.Fanout.RunOnceAsync(CancellationToken.None);
        await k.Db.ExecuteAsync("INSERT INTO player_removals (governor_id, removed_utc) VALUES ('910000999', @now)", new { now = Now });
        k.Clock.Advance(TimeSpan.FromMinutes(5)); // the removal list is cached for a minute
        await k.Delivery.RunOnceAsync(CancellationToken.None);
        var d = Assert.Single(await k.DeliveriesAsync(userId: u));
        Assert.Equal(("skipped", SkipReasons.OptedOut), (d.Status, d.SkipReason));
    }

    [Fact]
    public async Task Cancelling_by_dedupe_key_and_for_one_user_deletes_only_queued_rows_of_that_message_or_user()
    {
        using var k = new NotifyKit();
        var a = await k.UserAsync("a");
        var b = await k.UserAsync("b");
        await k.Notifier.PublishAsync(NotifyKit.Intent(NotifyTypes.ClaimDecided, "claim:100", NotifyScope.User, a.ToString()));
        await k.Notifier.PublishAsync(NotifyKit.Intent(NotifyTypes.ClaimDecided, "claim:101", NotifyScope.User, b.ToString()));
        await k.Fanout.RunOnceAsync(CancellationToken.None);
        Assert.True(await k.Notifier.CancelByDedupeAsync(NotifyTypes.ClaimDecided, "claim:100") > 0);
        Assert.Empty(await k.DeliveriesAsync(userId: a));
        Assert.NotEmpty(await k.DeliveriesAsync(userId: b));
        Assert.True(await k.Notifier.CancelForUserAsync(b, NotifyTypes.ClaimDecided, null) > 0);
        Assert.Empty(await k.DeliveriesAsync(userId: b));
    }

    [Fact]
    public async Task Publish_to_user_makes_one_shared_message_and_a_delivery_per_user_and_subject_with_its_own_arguments()
    {
        using var k = new NotifyKit();
        var u = await k.UserAsync("receipts");
        NotificationIntent Receipt(string governor) =>
            NotifyKit.Intent(NotifyTypes.GiftAutoClaimed, "redeem:5", NotifyScope.User, governor: governor, item: "CODE5");
        var first = await k.Notifier.PublishToUserAsync(Receipt("g1"), u, new Dictionary<string, object?> { ["variant"] = "success" });
        var second = await k.Notifier.PublishToUserAsync(Receipt("g2"), u, new Dictionary<string, object?> { ["variant"] = "success" });
        var again = await k.Notifier.PublishToUserAsync(Receipt("g1"), u, new Dictionary<string, object?> { ["variant"] = "success" });

        Assert.Equal(first.MessageId, second.MessageId);
        Assert.Equal(NotifyOutcome.Duplicate, again.Outcome);
        Assert.Equal(1, await k.MessageCountAsync());
        var rows = await k.DeliveriesAsync("inapp", u);
        Assert.Equal(2, rows.Count); // one per governor
        Assert.Contains("success", rows[0].Args);
        Assert.Null(Assert.Single(await MessagesAsync(k)).SubjectGovernorId);
    }

    [Fact]
    public async Task The_reconcile_sweep_publishes_the_alert_for_a_recent_active_code_that_lost_its_event_and_only_once()
    {
        using var k = new NotifyKit();
        await k.Db.ExecuteAsync(
            "INSERT INTO gift_codes (code, status, first_seen_utc, published_utc, origin) VALUES ('LOST1', 'active', @now, @now, 'owner'), ('OLD1', 'active', @old, @old, 'owner'), ('ENDED1', 'ended', @now, @now, 'owner')",
            new { now = Now, old = Now.AddHours(-5) }
        );
        var sweep = k.Get<GiftCodeReconciler>();
        Assert.Equal(1, await sweep.RunOnceAsync(CancellationToken.None));
        Assert.Equal(0, await sweep.RunOnceAsync(CancellationToken.None));
        Assert.StartsWith("code:", Assert.Single(await MessagesAsync(k)).DedupeKey);

        await k.SetAsync("notify.giftcode.reconcile_minutes", "0");
        await k.Db.ExecuteAsync(
            "INSERT INTO gift_codes (code, status, first_seen_utc, published_utc, origin) VALUES ('LOST2', 'active', @now, @now, 'owner')",
            new { now = Now }
        );
        Assert.Equal(0, await sweep.RunOnceAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Retention_deletes_old_inbox_rows_and_log_rows_and_the_message_with_its_last_delivery()
    {
        using var k = new NotifyKit();
        var u = await k.UserAsync("old");
        var old = Now.AddDays(-40);
        await k.Db.ExecuteAsync(
            """
            INSERT INTO notification_message (id, type_key, dedupe_key, scope, args, expires_utc, state, created_utc) VALUES
              (1, 'gift.code.new', 'code:1', 'users', '{}', @old, 'fanned', @old),
              (2, 'gift.code.new', 'code:2', 'users', '{}', @now, 'fanned', @now);
            INSERT INTO notification_delivery (message_id, channel, user_id, status, deliver_after_utc, created_utc) VALUES
              (1, 'inapp', @u, 'sent', @old, @old),
              (1, 'push', @u, 'sent', @old, @old),
              (2, 'inapp', @u, 'sent', @now, @now),
              (2, 'push', @u, 'failed', @now, @now);
            """,
            new
            {
                old,
                now = Now,
                u,
            }
        );
        var job = new NotificationRetentionJob(
            k.Get<NotificationStore>(),
            k.Settings,
            k.Clock,
            NullLogger<NotificationRetentionJob>.Instance
        );
        await k.SetAsync("notify.retention.batch_size", "100");
        Assert.Equal(3, await job.RunOnceAsync(CancellationToken.None)); // two old deliveries and the orphaned message
        Assert.Equal(2, (await k.DeliveriesAsync()).Count);
        Assert.Equal(1, await k.MessageCountAsync());

        await k.SetAsync("notify.jobs.retention.enabled", "false");
        k.Clock.Advance(TimeSpan.FromDays(60));
        Assert.Equal(0, await job.RunOnceAsync(CancellationToken.None));
        Assert.Equal(2, (await k.DeliveriesAsync()).Count);
    }

    [Fact]
    public async Task A_target_message_goes_through_a_registered_resolver_and_never_when_it_is_about_a_player()
    {
        var target = new FakeChannel(ChannelKeys.DiscordWebhook, ChannelKind.Target);
        using var k = new NotifyKit(s =>
        {
            s.AddSingleton<INotificationChannel>(target);
            s.AddSingleton<INotificationTargetResolver>(new FixedTargets(new TargetRecipient(5, ChannelKeys.DiscordWebhook)));
        });
        var first = await k.Notifier.PublishAsync(NotifyKit.Intent(NotifyTypes.GiftCodeNew, "code:200", NotifyScope.Targets, item: "T1"));
        await k.Notifier.PublishAsync(
            NotifyKit.Intent(NotifyTypes.GiftCodeNew, "code:201", NotifyScope.Targets, governor: "910000001", item: "T2")
        );
        await k.Fanout.RunOnceAsync(CancellationToken.None);
        var rows = await k.DeliveriesAsync(ChannelKeys.DiscordWebhook);
        Assert.Single(rows);
        Assert.Equal(first.MessageId, rows[0].MessageId);

        k.Clock.Advance(TimeSpan.FromSeconds(125));
        await k.Delivery.RunOnceAsync(CancellationToken.None);
        Assert.Single(target.Sent);
        Assert.Equal(5, target.Sent.Single().To.TargetId);
    }

    [Fact]
    public async Task Two_delivery_runs_at_once_send_each_row_exactly_once()
    {
        using var k = new NotifyKit();
        await k.PushOnAsync();
        for (var i = 0; i < 4; i++)
            k.Push.Devices.Add(await k.UserAsync("race" + i));
        await PublishCodeAsync(k, 21, "RACE1");
        await k.Fanout.RunOnceAsync(CancellationToken.None);
        k.Clock.Advance(TimeSpan.FromSeconds(125));

        // Two workers (a second node, or a pass that outlives its tick) over the same due rows; each send takes a while, so they overlap.
        k.Push.SendDelay = TimeSpan.FromMilliseconds(150);
        var other = ActivatorUtilities.CreateInstance<NotificationDelivery>(k.Factory.Services);
        await Task.WhenAll(
            Task.Run(() => k.Delivery.RunOnceAsync(CancellationToken.None)),
            Task.Run(() => other.RunOnceAsync(CancellationToken.None))
        );

        var push = await k.DeliveriesAsync(ChannelKeys.Push);
        Assert.Equal(4, push.Count);
        Assert.All(push, r => Assert.Equal("sent", r.Status));
        Assert.Equal(push.Select(r => r.Id).Order().ToList(), k.Push.Sent.Select(s => s.To.DeliveryId).Order().ToList());
        Assert.All(await k.DeliveriesAsync(ChannelKeys.InApp), r => Assert.Equal("sent", r.Status));
    }

    [Fact]
    public async Task A_source_driven_type_resolves_its_own_members_with_their_arguments_and_opted_out_members_are_dropped()
    {
        var members = new List<AudienceMember>();
        using var k = new NotifyKit(s =>
        {
            // Fan-out uses the first audience of a type, so the product's own lineup audience makes way for the fixed one.
            foreach (var d in s.Where(d => d.ServiceType == typeof(INotificationAudience) && d.ImplementationType == typeof(LineupAudience)).ToList())
                s.Remove(d);
            s.AddSingleton<INotificationAudience>(new FixedAudience(NotifyTypes.LineupPublished, () => members));
        });
        var a = await k.UserAsync("placed");
        var b = await k.UserAsync("optedout");
        members.Add(new AudienceMember(a, "910001", new Dictionary<string, object?> { ["team"] = "B" }));
        members.Add(new AudienceMember(b, "910002"));
        await k.Db.ExecuteAsync("INSERT INTO player_removals (governor_id, removed_utc) VALUES ('910002', @now)", new { now = Now });
        await k.Notifier.PublishAsync(NotifyKit.Intent(NotifyTypes.LineupPublished, "lineup:1"));
        await k.Fanout.RunOnceAsync(CancellationToken.None);
        var only = Assert.Single(await k.DeliveriesAsync("inapp"));
        Assert.Equal(a, only.UserId);
        Assert.Matches(@"""team"": ?""B""", only.Args!);
    }

    private sealed class FixedTargets(params TargetRecipient[] recipients) : INotificationTargetResolver
    {
        public Task<IReadOnlyList<TargetRecipient>> ResolveAsync(MessageRow message, NotificationType type, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<TargetRecipient>>(recipients);
    }

    private sealed class FixedAudience(string typeKey, Func<IReadOnlyList<AudienceMember>> members) : INotificationAudience
    {
        public string TypeKey { get; } = typeKey;

        public Task<IReadOnlyList<AudienceMember>> ResolveAsync(MessageRow message, CancellationToken ct) => Task.FromResult(members());
    }
}

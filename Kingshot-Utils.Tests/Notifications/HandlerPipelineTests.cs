using Kingshot_Utils.Data;
using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.BearHunt;
using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Features.Notifications;
using Kingshot_Utils.Features.SitePages;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Notifications;

/// <summary>The handlers of the existing events, from the domain event to the delivery rows (test schema, fake clock and channels).</summary>
public sealed class HandlerPipelineTests
{
    private static readonly DateTime Now = NotifyKit.Start.UtcDateTime;

    private static Task LinkAsync(NotifyKit k, long userId, string governorId) =>
        k.Db.ExecuteAsync("INSERT INTO governor_links (user_id, governor_id, linked_utc) VALUES (@userId, @governorId, @now)", new { userId, governorId, now = Now });

    private static Task WiderScopeAsync(NotifyKit k, long userId) =>
        k.Db.ExecuteAsync(
            "INSERT INTO notification_user_settings (user_id, schedule_scope, updated_utc) VALUES (@userId, 'all', @now)",
            new { userId, now = Now }
        );

    private static async Task<EventInstance> EventAsync(NotifyKit k, DateTime startsUtc, bool fromRule = false)
    {
        var type = await k.Get<EventTypeStore>().FindBySlugAsync("swordland-showdown");
        return (await k.Get<EventStore>().CreateAsync(type!, startsUtc, null, fromRule))!;
    }

    private static Task SignUpAsync(NotifyKit k, long eventId, string governorId) =>
        k.Db.ExecuteAsync(
            "INSERT INTO event_signups (event_id, governor_id, nickname, source, created_utc, updated_utc) VALUES (@eventId, @governorId, 'N', 'self', @now, @now)",
            new { eventId, governorId, now = Now }
        );

    private sealed class Pair
    {
        public long UserId { get; set; }
        public string TypeKey { get; set; } = "";
        public string? Args { get; set; }
        public string Channel { get; set; } = "";
    }

    private static Task<IReadOnlyList<Pair>> RowsAsync(NotifyKit k, string typeKey) =>
        k.Db.QueryAsync<Pair>(
            "SELECT d.user_id AS UserId, m.type_key AS TypeKey, d.args AS Args, d.channel AS Channel FROM notification_delivery d JOIN notification_message m ON m.id = d.message_id WHERE m.type_key = @typeKey AND d.channel = 'inapp' ORDER BY d.user_id",
            new { typeKey }
        );

    private static async Task<List<long>> RecipientsAsync(NotifyKit k, string typeKey) => (await RowsAsync(k, typeKey)).Select(r => r.UserId).ToList();

    private static Task PublishAsync<T>(NotifyKit k, T e)
        where T : IDomainEvent => k.Get<IDomainEventPublisher>().PublishAsync(e);

    [Fact]
    public async Task A_starting_soon_event_reaches_the_signed_up_and_the_accounts_that_follow_the_whole_schedule_once_each()
    {
        using var k = new NotifyKit();
        var signed = await k.UserAsync("signed");
        var wide = await k.UserAsync("wide");
        var both = await k.UserAsync("both");
        var plain = await k.UserAsync("plain");
        await LinkAsync(k, signed, "910100001");
        await LinkAsync(k, both, "910100002");
        await WiderScopeAsync(k, wide);
        await WiderScopeAsync(k, both);
        var ev = await EventAsync(k, Now.AddHours(1));
        await SignUpAsync(k, ev.Id, "910100001");
        await SignUpAsync(k, ev.Id, "910100002");

        await PublishAsync(k, new EventStartingSoon(ev.Id, ev.Code, ev.TypeId, "swordland-showdown", Now.AddMinutes(30), Now));
        await k.Fanout.RunOnceAsync(CancellationToken.None);

        Assert.Equal(new[] { signed, wide, both }.Order().ToList(), await RecipientsAsync(k, NotifyTypes.ScheduleStarting));
        Assert.DoesNotContain(plain, await RecipientsAsync(k, NotifyTypes.ScheduleStarting));
        var message = (await k.Db.QueryAsync<MessageRow>("SELECT * FROM notification_message WHERE type_key = 'schedule.starting'")).Single();
        Assert.Equal("starting:" + ev.Id + ":30", message.DedupeKey);
        Assert.Equal(Now.AddMinutes(30), message.ExpiresUtc);
        Assert.Equal($"/sign-ups/{ev.Code}", message.Url);
    }

    [Fact]
    public async Task A_new_event_reaches_only_the_followers_of_the_schedule_and_one_a_repeat_rule_made_stays_quiet_until_asked()
    {
        using var k = new NotifyKit();
        var wide = await k.UserAsync("wide");
        var signed = await k.UserAsync("signed");
        await WiderScopeAsync(k, wide);
        await LinkAsync(k, signed, "910100003");

        await EventAsync(k, Now.AddHours(5));
        await EventAsync(k, Now.AddHours(6), fromRule: true);
        Assert.Equal(1, await k.Db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM notification_message WHERE type_key = 'event.new'"));
        await k.Fanout.RunOnceAsync(CancellationToken.None);
        Assert.Equal([wide], await RecipientsAsync(k, NotifyTypes.EventNew));

        await k.SetAsync("notify.event_new.include_rule_created", "true");
        await EventAsync(k, Now.AddHours(7), fromRule: true);
        Assert.Equal(2, await k.Db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM notification_message WHERE type_key = 'event.new'"));
    }

    [Fact]
    public async Task A_lineup_tells_each_signed_up_player_their_own_place_and_names_nobody_else()
    {
        using var k = new NotifyKit();
        var placed = await k.UserAsync("placed");
        var captain = await k.UserAsync("captain");
        var bench = await k.UserAsync("bench");
        var outsider = await k.UserAsync("outsider");
        await LinkAsync(k, placed, "910200001");
        await LinkAsync(k, captain, "910200002");
        await LinkAsync(k, bench, "910200003");
        await LinkAsync(k, outsider, "910200004");
        var ev = await EventAsync(k, Now.AddHours(8));
        foreach (var g in new[] { "910200001", "910200002", "910200003" })
            await SignUpAsync(k, ev.Id, g);
        await k.Db.ExecuteAsync(
            "INSERT INTO event_lineup_slots (event_id, governor_id, team, row_no, captain, reason) VALUES (@e, '910200001', 1, 2, FALSE, 'owner'), (@e, '910200002', 2, 0, TRUE, 'owner')",
            new { e = ev.Id }
        );

        await k.Get<LineupService>().SetPublishedAsync(ev, true);
        await k.Fanout.RunOnceAsync(CancellationToken.None);

        var rows = (await RowsAsync(k, NotifyTypes.LineupPublished)).ToDictionary(r => r.UserId);
        Assert.Equal(3, rows.Count);
        Assert.DoesNotContain(outsider, rows.Keys);
        var a = NotificationJson.Read(rows[placed].Args);
        Assert.Equal(("placed", "1", "2"), (a["variant"], a["team"], a["row"]));
        var c = NotificationJson.Read(rows[captain].Args);
        Assert.Equal(("captain", "2"), (c["variant"], c["team"]));
        Assert.Equal("bench", NotificationJson.Read(rows[bench].Args)["variant"]);

        // A second publish inside the repeat window is silent.
        await k.Get<LineupService>().SetPublishedAsync(ev, true);
        Assert.Equal(1, await k.Db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM notification_message WHERE type_key = 'lineup.published'"));
    }

    [Fact]
    public async Task A_feature_the_owner_limited_to_owners_also_limits_the_players_a_source_names()
    {
        using var k = new NotifyKit();
        var owner = await k.UserAsync("owner");
        var player = await k.UserAsync("player");
        await k.Db.ExecuteAsync("INSERT INTO user_roles (user_id, role_id) VALUES (@owner, 2)", new { owner });
        await LinkAsync(k, owner, "910600001");
        await LinkAsync(k, player, "910600002");
        var ev = await EventAsync(k, Now.AddHours(9));
        await SignUpAsync(k, ev.Id, "910600001");
        await SignUpAsync(k, ev.Id, "910600002");
        await k.Get<Kingshot_Utils.Features.Access.FeatureAccessStore>().SaveAsync(EventFeatures.Signups, "owner");

        await k.Get<LineupService>().SetPublishedAsync(ev, true);
        await k.Fanout.RunOnceAsync(CancellationToken.None);

        Assert.Equal([owner], await RecipientsAsync(k, NotifyTypes.LineupPublished));
    }

    [Fact]
    public async Task Bear_results_tell_the_expected_and_joined_their_rank_and_one_hunt_alerts_once_in_the_repeat_window()
    {
        using var k = new NotifyKit();
        var ranked = await k.UserAsync("ranked");
        var unranked = await k.UserAsync("unranked");
        var absent = await k.UserAsync("absent");
        await LinkAsync(k, ranked, "910300001");
        await LinkAsync(k, unranked, "910300002");
        await LinkAsync(k, absent, "910300003");
        var huntId = await k.Db.ExecuteScalarAsync<long>(
            "INSERT INTO bear_hunts (hunt_utc, created_utc, updated_utc) VALUES (@now, @now, @now); SELECT LAST_INSERT_ID();",
            new { now = Now }
        );
        await k.Db.ExecuteAsync(
            """
            INSERT INTO bear_hunt_entries (hunt_id, player_key, governor_id, expected, joined, rank_no, created_utc, updated_utc) VALUES
              (@huntId, '910300001', '910300001', TRUE, TRUE, 3, @now, @now),
              (@huntId, '910300002', '910300002', TRUE, NULL, NULL, @now, @now),
              (@huntId, '910300003', '910300003', FALSE, FALSE, NULL, @now, @now)
            """,
            new { huntId, now = Now }
        );

        await PublishAsync(k, new BearHuntResultsSaved(huntId, Now, 1000, 1, Now));
        await PublishAsync(k, new BearHuntResultsSaved(huntId, Now, 2000, 1, Now));
        await k.Fanout.RunOnceAsync(CancellationToken.None);

        var rows = (await RowsAsync(k, NotifyTypes.BearResults)).ToDictionary(r => r.UserId);
        Assert.Equal(new[] { ranked, unranked }.Order().ToList(), rows.Keys.Order().ToList());
        Assert.Equal(("rank", "3"), (NotificationJson.Read(rows[ranked].Args)["variant"], NotificationJson.Read(rows[ranked].Args)["rank"]));
        Assert.DoesNotContain("variant", NotificationJson.Read(rows[unranked].Args).Keys);
        Assert.Equal(1, await k.MessageCountAsync());

        // After the window, an edit alerts again.
        k.Clock.Advance(TimeSpan.FromMinutes(121));
        await PublishAsync(k, new BearHuntResultsSaved(huntId, Now, 3000, 1, Now));
        Assert.Equal(2, await k.MessageCountAsync());
    }

    [Fact]
    public async Task A_removal_request_alerts_the_owners_only_and_the_message_holds_no_governor_id()
    {
        using var k = new NotifyKit();
        var owner = await k.UserAsync("owner");
        var user = await k.UserAsync("user");
        await k.Db.ExecuteAsync("INSERT INTO user_roles (user_id, role_id) VALUES (@owner, 2)", new { owner });

        await PublishAsync(k, new RemovalRequested(5, "183828662", Now));
        await k.Fanout.RunOnceAsync(CancellationToken.None);

        Assert.Equal([owner], await RecipientsAsync(k, NotifyTypes.AdminRemoval));
        Assert.DoesNotContain(user, await RecipientsAsync(k, NotifyTypes.AdminRemoval));
        var m = (await k.Db.QueryAsync<MessageRow>("SELECT * FROM notification_message")).Single();
        Assert.Equal("owner", m.Scope);
        Assert.Equal("/admin/removals", m.Url);
        Assert.Null(m.SubjectGovernorId);
        Assert.DoesNotContain("183828662", m.Args + m.DedupeKey + m.ScopeRef);
    }

    [Fact]
    public async Task A_rejected_claim_shows_the_owners_note_in_the_inbox_and_push_only_says_there_is_an_answer()
    {
        using var k = new NotifyKit();
        await k.PushOnAsync();
        var claimant = await k.UserAsync("claimant");
        k.Push.Devices.Add(claimant);
        var claimId = await k.Db.ExecuteScalarAsync<long>(
            """
            INSERT INTO governor_claims (governor_id, claimant_user_id, code, screenshot_type, created_utc)
            VALUES ('910400001', @claimant, 'ABC234', 'image/png', @now); SELECT LAST_INSERT_ID();
            """,
            new { claimant, now = Now }
        );

        Assert.Equal(ClaimDecisionResult.Done, await k.Get<GovernorClaimStore>().RejectAsync(claimId, "The screenshot is blurry"));
        Assert.Equal(ClaimDecisionResult.NotOpen, await k.Get<GovernorClaimStore>().RejectAsync(claimId, "again"));
        await k.RunAllAsync();

        Assert.Single(await k.DeliveriesAsync(ChannelKeys.InApp, claimant));
        Assert.Contains("The screenshot is blurry", await k.Db.ExecuteScalarAsync<string>("SELECT args FROM notification_message"));
        Assert.Equal(1, await k.MessageCountAsync());
        var push = Assert.Single(k.Push.Sent);
        Assert.Equal("Your claim has an answer.", push.Message.Body);
        Assert.DoesNotContain("blurry", push.Message.Title + push.Message.Body);
    }

    [Fact]
    public async Task An_expiring_code_is_raised_once_per_lead_and_reaches_only_the_people_who_have_not_claimed_it()
    {
        using var k = new NotifyKit();
        var fresh = await k.UserAsync("fresh");
        var claimed = await k.UserAsync("claimed");
        await LinkAsync(k, claimed, "910500001");
        var near = await k.Db.ExecuteScalarAsync<long>(
            "INSERT INTO gift_codes (code, status, first_seen_utc, published_utc, expires_utc, origin) VALUES ('NEAR1', 'active', @now, @now, @ends, 'owner'); SELECT LAST_INSERT_ID();",
            new { now = Now, ends = Now.AddHours(5) }
        );
        await k.Db.ExecuteAsync(
            "INSERT INTO gift_codes (code, status, first_seen_utc, published_utc, expires_utc, origin) VALUES ('FAR1', 'active', @now, @now, @ends, 'owner'), ('GONE1', 'active', @now, @now, @past, 'owner')",
            new { now = Now, ends = Now.AddDays(3), past = Now.AddHours(-1) }
        );
        await k.Db.ExecuteAsync(
            "INSERT INTO gift_code_redemptions (code_id, governor_id, status, next_attempt_utc, updated_utc) VALUES (@near, '910500001', 'success', @now, @now)",
            new { near, now = Now }
        );

        var job = k.Job<GiftCodeExpiryReminderJob>();
        Assert.Equal(1, await job.RunOnceAsync(CancellationToken.None));
        Assert.Equal(0, await job.RunOnceAsync(CancellationToken.None));
        var m = (await k.Db.QueryAsync<MessageRow>("SELECT * FROM notification_message WHERE type_key = 'gift.code.expiring'")).Single();
        Assert.Equal($"code-exp:{near}:6", m.DedupeKey);
        Assert.Equal(Now.AddHours(5), m.ExpiresUtc);

        await k.Fanout.RunOnceAsync(CancellationToken.None);
        Assert.Equal([fresh], await RecipientsAsync(k, NotifyTypes.GiftCodeExpiring));
    }

    [Fact]
    public async Task With_two_leads_a_code_gets_the_reminder_of_the_smallest_lead_that_covers_it_and_the_next_when_the_time_comes()
    {
        using var k = new NotifyKit();
        await k.SetAsync("notify.code_expiring.lead_hours", "[24,6]");
        await k.Db.ExecuteAsync(
            "INSERT INTO gift_codes (code, status, first_seen_utc, published_utc, expires_utc, origin) VALUES ('TWO1', 'active', @now, @now, @ends, 'owner')",
            new { now = Now, ends = Now.AddHours(20) }
        );
        var job = k.Job<GiftCodeExpiryReminderJob>();
        Assert.Equal(1, await job.RunOnceAsync(CancellationToken.None));
        k.Clock.Advance(TimeSpan.FromHours(15));
        Assert.Equal(1, await job.RunOnceAsync(CancellationToken.None));
        var keys = await k.Db.QueryAsync<string>("SELECT dedupe_key FROM notification_message WHERE type_key = 'gift.code.expiring' ORDER BY id");
        Assert.Equal(2, keys.Count);
        Assert.EndsWith(":24", keys[0]);
        Assert.EndsWith(":6", keys[1]);
    }

    [Fact]
    public async Task The_code_expiring_job_raises_nothing_while_its_type_or_its_switch_is_off()
    {
        using var k = new NotifyKit();
        await k.Db.ExecuteAsync(
            "INSERT INTO gift_codes (code, status, first_seen_utc, published_utc, expires_utc, origin) VALUES ('OFF1', 'active', @now, @now, @ends, 'owner')",
            new { now = Now, ends = Now.AddHours(2) }
        );
        var job = k.Job<GiftCodeExpiryReminderJob>();
        await k.SetAsync("notify.type.gift.code.expiring.enabled", "false");
        Assert.Equal(0, await job.RunOnceAsync(CancellationToken.None));
        await k.SetAsync("notify.type.gift.code.expiring.enabled", "true");
        await k.SetAsync("notify.jobs.code_expiring.enabled", "false");
        Assert.Equal(0, await job.RunOnceAsync(CancellationToken.None));
        await k.SetAsync("notify.jobs.code_expiring.enabled", "true");
        Assert.Equal(1, await job.RunOnceAsync(CancellationToken.None));
    }
}

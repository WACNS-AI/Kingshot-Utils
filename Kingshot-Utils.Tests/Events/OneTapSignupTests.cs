using System.Net;
using System.Text.Json;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Features.Events.Controllers;
using Kingshot_Utils.Features.Me;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.Paging;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using static Kingshot_Utils.Tests.Accounts.SignInFlowTests;

namespace Kingshot_Utils.Tests.Events;

/// <summary>One-tap sign-up (S7-d) on the test database: quick join, prefill, account-bound entries, the entry cookie and <c>ISignupsQuery</c>.</summary>
public sealed class OneTapSignupTests
{
    private const string Gid = "930100001";
    private const string Other = "930100002";

    private static EventsEnv NewEnv() => new(testSignIn: true);

    private static async Task<EventType> AskingAsync(EventsEnv env, bool hours = true, string slug = "one-tap")
    {
        var id = await env.Types.AddAsync(
            new EventType(
                0,
                slug,
                new Dictionary<string, string> { ["en"] = "One tap" },
                new Dictionary<string, string>(),
                true,
                97,
                HasTeams: false,
                Teams: 0,
                RowsPerTeam: 0,
                RowSize: 0,
                MaxSignups: 0,
                DeadlineMinutes: 0,
                DurationMinutes: 60,
                AskAvailability: hours,
                AskTroopType: true,
                AskTroopTier: true,
                TroopTierMax: 10,
                AskTruegold: false,
                TruegoldMax: 0,
                AskNote: true,
                Recurrence: null
            )
        );
        return (await env.Types.GetAsync(id!.Value))!;
    }

    private static async Task<EventInstance> EventOfAsync(EventsEnv env, EventType type, double inHours = 48) =>
        (await env.Events.CreateAsync(type, env.Now.AddHours(inHours), null, false))!;

    private static string PlayerJson(string governorId) =>
        JsonSerializer.Serialize(
            new PlayerDto
            {
                Uid = 777,
                GovernorId = long.Parse(governorId),
                Player = new PlayerBaseDto
                {
                    Uid = 777,
                    NickName = "Aisha",
                    Kid = 1241,
                    Power = 9_000_000,
                    Alliance = new PlayerAllianceDto
                    {
                        Aid = 77,
                        Abbr = "NAM",
                        Name = "Nam",
                    },
                },
            },
            MightPulseJson.Options
        );

    /// <summary>A signed-in account whose linked player has a stored copy, so the page needs no lookup.</summary>
    private static async Task<UserSession> LinkedAsync(EventsEnv env, string governorId, string key = "ot1")
    {
        await env.Home();
        var s = await UserSession.SignedInAsync(env.Site, Id("Google", key, key + "@example.com", true, "Member " + key));
        await env.Db.ExecuteAsync(
            """
            INSERT INTO stored_resources (resource_key, kind, payload, status, fetched_utc, data_age_seconds)
            VALUES (@key, 'player', @json, 'Ok', @now, 0)
            ON DUPLICATE KEY UPDATE payload = VALUES(payload), status = 'Ok', fetched_utc = VALUES(fetched_utc)
            """,
            new
            {
                key = "player:governor:" + governorId,
                json = PlayerJson(governorId),
                now = DateTime.UtcNow,
            }
        );
        await env.Get<GovernorLinkStore>().LinkAsync(s.UserId!.Value, governorId);
        return s;
    }

    /// <summary>For other test classes: a signed-in account with a linked, stored player.</summary>
    internal static Task<UserSession> LinkedForTestsAsync(EventsEnv env, string governorId, string key) =>
        LinkedAsync(env, governorId, key);

    private static async Task<string> PageAsync(UserSession s, string path)
    {
        var res = await s.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return await res.Content.ReadAsStringAsync();
    }

    private static async Task<long> UserRowAsync(EventsEnv env, string name) =>
        await env.Db.ExecuteScalarAsync<long>(
            "INSERT INTO users (display_name, security_stamp, created_utc) VALUES (@name, REPEAT('a', 32), UTC_TIMESTAMP(6)); SELECT LAST_INSERT_ID();",
            new { name }
        );

    private static MeContext MeOf(long userId, string governorId, VerificationLevel level) =>
        MeContext.Anonymous with
        {
            Visitor = MeVisitor.User,
            UserId = userId,
            Level = level,
            Governor = new MeGovernor(governorId, 777, "Aisha", null, 1241, 9_000_000, 20, false, null),
            Kingdom = new MeKingdom(1241, 1241, false, false),
            Alliance = new MeAlliance(77, 1241, "NAM", "Nam"),
        };

    private static SignupInput Answers(params int[] hours) => new(null, hours, "cavalry", 9, null, "never copied");

    // ---- schema ----

    [Fact]
    public async Task The_migration_adds_a_nullable_user_column_with_an_index()
    {
        using var env = NewEnv();
        Assert.Equal(
            1,
            await env.Db.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM information_schema.columns WHERE table_schema = DATABASE() AND table_name = 'event_signups' AND column_name = 'user_id' AND is_nullable = 'YES'"
            )
        );
        Assert.Equal(
            1,
            await env.Db.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM information_schema.statistics WHERE table_schema = DATABASE() AND table_name = 'event_signups' AND index_name = 'ix_event_signups_user' AND seq_in_index = 1"
            )
        );
    }

    // ---- the service ----

    [Fact]
    public async Task Quick_join_stores_the_player_from_the_stored_copy_binds_the_account_and_asks_nobody()
    {
        using var env = NewEnv();
        await env.Home();
        var type = await AskingAsync(env);
        var ev = await EventOfAsync(env, type);
        var user = await UserRowAsync(env, "OT svc");
        var me = MeOf(user, Gid, VerificationLevel.Linked);

        var outcome = await env.Signups.SubmitAsync(ev, type, Answers(18, 19), null, me, SignupActor.From(me));

        Assert.Equal(SignupResult.Saved, outcome.Result);
        Assert.Equal(0, env.MightPulse.Player.Calls);
        var row = Assert.Single(await env.Signups.ListAsync(ev.Id));
        Assert.Equal(
            (Gid, "Aisha", 1241, "NAM", 9_000_000L, user),
            (row.GovernorId, row.Nickname, row.Kid, row.AllianceTag, row.Power, row.UserId)
        );
        Assert.Equal([18, 19], row.Hours);
        // The account now owns the entry: the same member changes it without any token.
        var again = await env.Signups.SubmitAsync(ev, type, Answers(20), null, me, SignupActor.From(me));
        Assert.Equal(SignupResult.Updated, again.Result);
        Assert.Equal([20], Assert.Single(await env.Signups.ListAsync(ev.Id)).Hours);
        Assert.Equal(SignupResult.Updated, await env.Signups.WithdrawAsync(ev, null, user));
        Assert.Empty(await env.Signups.ListAsync(ev.Id));
    }

    [Fact]
    public async Task A_typed_id_of_someone_else_stays_cookie_only_and_the_linked_id_binds()
    {
        using var env = NewEnv();
        await env.Home();
        env.KnowPlayer(Other, name: "Bilal");
        env.KnowPlayer(Gid, name: "Aisha");
        var type = await AskingAsync(env);
        var ev = await EventOfAsync(env, type);
        var user = await UserRowAsync(env, "OT typed");
        var me = MeOf(user, Gid, VerificationLevel.Linked);

        var someone = await env.Signups.SubmitAsync(ev, type, new SignupInput(Other, [1], null, null, null, null), null, me);
        Assert.Equal(SignupResult.Saved, someone.Result);
        Assert.NotNull(someone.Token);
        Assert.Null((await env.Signups.ListAsync(ev.Id)).Single().UserId);
        // FindMine through the account finds nothing: it is not this account's entry.
        Assert.Null(await env.Signups.FindMineAsync(ev.Id, null, user));
        Assert.NotNull(await env.Signups.FindMineAsync(ev.Id, someone.Token, user));
    }

    [Fact]
    public async Task Last_answers_keep_only_what_the_type_asks_skip_the_note_and_ignore_old_entries()
    {
        using var env = NewEnv();
        await env.Home();
        var asks = await AskingAsync(env);
        var first = await EventOfAsync(env, asks);
        var me = MeOf(await UserRowAsync(env, "OT last"), Gid, VerificationLevel.Linked);
        await env.Signups.SubmitAsync(first, asks, Answers(18, 19), null, me, SignupActor.From(me));

        var same = (await env.Signups.LastAnswersAsync(Gid, asks, TimeSpan.FromDays(180)))!;
        Assert.Equal([18, 19], same.Hours);
        Assert.Equal(("cavalry", 9, null), (same.TroopType, same.TroopTier, same.Note));

        // A type that asks for less gets less; one that asks for hours only gets none from an entry made without them.
        var noHours = await AskingAsync(env, hours: false, slug: "one-tap-b");
        Assert.Null((await env.Signups.LastAnswersAsync(Gid, noHours, TimeSpan.FromDays(180)))!.Hours);

        // Two days on, the entry is outside a one-day window but still inside a three-day one. A short window rather than
        // the 180 days above: advancing the site's fake clock by 181 days fires every periodic background timer for each
        // period in between, which took this one test 45-90 s in CI.
        env.Clock.Advance(TimeSpan.FromDays(2));
        Assert.Null(await env.Signups.LastAnswersAsync(Gid, asks, TimeSpan.FromDays(1)));
        Assert.Equal([18, 19], (await env.Signups.LastAnswersAsync(Gid, asks, TimeSpan.FromDays(3)))!.Hours);
        Assert.Null(await env.Signups.LastAnswersAsync(Other, asks, TimeSpan.FromDays(180)));
    }

    [Fact]
    public async Task Opting_out_clears_name_and_tag_on_every_entry_of_the_player()
    {
        using var env = NewEnv();
        await env.Home();
        var type = await AskingAsync(env);
        var a = await EventOfAsync(env, type, 48);
        var b = await EventOfAsync(env, type, 96);
        var me = MeOf(await UserRowAsync(env, "OT optout"), Gid, VerificationLevel.Linked);
        await env.Signups.SubmitAsync(a, type, Answers(1), null, me, SignupActor.From(me));
        await env.Signups.SubmitAsync(b, type, Answers(1), null, me, SignupActor.From(me));

        Assert.Equal(2, await env.Signups.ClearOptedOutAsync(Gid));
        Assert.All(await env.Signups.ListAsync(a.Id), s => Assert.Equal((null, null, 9_000_000L), (s.Nickname, s.AllianceTag, s.Power)));
        Assert.Equal(0, await env.Signups.ClearOptedOutAsync(Gid));
    }

    // ---- ISignupsQuery ----

    [Fact]
    public async Task Mine_is_the_bound_entry_or_the_verified_governors_never_a_linked_only_match()
    {
        using var env = NewEnv();
        await env.Home();
        env.KnowPlayer(Gid, name: "Aisha");
        var type = await AskingAsync(env);
        var bound = await EventOfAsync(env, type, 48);
        var legacy = await EventOfAsync(env, type, 96);
        var user = await UserRowAsync(env, "OT mine");
        var me = MeOf(user, Gid, VerificationLevel.Linked);
        await env.Signups.SubmitAsync(bound, type, Answers(1), null, me, SignupActor.From(me));
        // An old entry with the same governor ID and no account (typed while signed out).
        await env.Signups.SubmitAsync(legacy, type, new SignupInput(Gid, [2], null, null, null, null), null, null);
        var query = env.Get<ISignupsQuery>();

        var linkedOnly = await query.MineAsync(me, past: false, new PageRequest(1, 10));
        Assert.Equal([bound.Id], linkedOnly.Items.Select(i => i.Event.Id));
        Assert.Equal(1, linkedOnly.Total);

        var verified = await query.MineAsync(me with { Level = VerificationLevel.Verified }, past: false, new PageRequest(1, 10));
        Assert.Equal([bound.Id, legacy.Id], verified.Items.Select(i => i.Event.Id));

        var summaries = await query.SummariesAsync([bound.Id, legacy.Id], me);
        Assert.Equal((SignupState.In, 1, true), (summaries[bound.Id].Mine, summaries[bound.Id].InCount, summaries[bound.Id].Open));
        Assert.Null(summaries[legacy.Id].Mine);
        Assert.Equal([bound.Id], await query.MyEventIdsAsync(me, env.Now, env.Now.AddDays(30)));

        var stranger = await query.MineAsync(MeContext.Anonymous, past: false, new PageRequest(1, 10));
        Assert.Empty(stranger.Items);
    }

    [Fact]
    public async Task Mine_splits_upcoming_from_past_and_labels_the_lineup_place()
    {
        using var env = NewEnv();
        await env.Home();
        var sword = await env.TypeAsync("swordland-showdown");
        var ev = await EventOfAsync(env, sword, 48);
        var me = MeOf(await UserRowAsync(env, "OT slot"), Gid, VerificationLevel.Linked);
        env.KnowPlayer(Gid, name: "Aisha");
        await env.Signups.SubmitAsync(ev, sword, Answers(5), null, me, SignupActor.From(me));
        var query = env.Get<ISignupsQuery>();

        var before = Assert.Single((await query.MineAsync(me, false, new PageRequest(1, 10))).Items);
        Assert.Null(before.Slot);

        await env.Db.ExecuteAsync("UPDATE events SET lineup_published_utc = @now WHERE id = @id", new { now = env.Now, id = ev.Id });
        await env.Db.ExecuteAsync(
            "INSERT INTO event_lineup_slots (event_id, governor_id, team, row_no, captain, reason) VALUES (@e, @g, 2, 0, TRUE, 'captain')",
            new { e = ev.Id, g = Gid }
        );
        var captain = Assert.Single((await query.MineAsync(me, false, new PageRequest(1, 10))).Items).Slot!;
        Assert.Equal(
            (2, 0, true, false, "Team 2", "Captain"),
            (captain.Team, captain.Row, captain.Captain, captain.Bench, captain.TeamLabel, captain.RowLabel)
        );

        await env.Db.ExecuteAsync(
            "UPDATE event_lineup_slots SET team = 0, row_no = 0, captain = FALSE WHERE event_id = @e",
            new { e = ev.Id }
        );
        var bench = Assert.Single((await query.MineAsync(me, false, new PageRequest(1, 10))).Items).Slot!;
        Assert.Equal((0, true, "Bench", ""), (bench.Team, bench.Bench, bench.TeamLabel, bench.RowLabel));

        Assert.Empty((await query.MineAsync(me, true, new PageRequest(1, 10))).Items);
        env.Clock.Advance(TimeSpan.FromDays(10));
        var past = Assert.Single((await query.MineAsync(me, true, new PageRequest(1, 10))).Items);
        Assert.Equal(ev.Id, past.Event.Id);
        Assert.Empty((await query.MineAsync(me, false, new PageRequest(1, 10))).Items);
    }

    // ---- the page ----

    [Fact]
    public async Task A_linked_member_taps_once_with_last_times_answers_and_a_posted_id_is_ignored()
    {
        using var env = NewEnv();
        var s = await LinkedAsync(env, Gid);
        var type = await AskingAsync(env);
        var first = await EventOfAsync(env, type, 48);
        var second = await EventOfAsync(env, type, 96);

        // No history: the card says to pick hours first and has no tap button; the form posts no ID and signs up the linked player.
        var page = await PageAsync(s, "/sign-ups/" + first.Code);
        Assert.Contains("data-signup-quick", page);
        Assert.Contains("data-signup-pick-hours", page);
        Assert.DoesNotContain("data-signup-join ", page);
        Assert.DoesNotContain("name=\"governorId\"", page);
        var refused = await s.PostFormAsync("/sign-ups/" + first.Code, "/sign-ups/" + first.Code + "/join");
        Assert.Equal(HttpStatusCode.OK, refused.StatusCode);
        Assert.Empty(await env.Signups.ListAsync(first.Id));

        var saved = await s.PostFormPairsAsync(
            "/sign-ups/" + first.Code,
            "/sign-ups/" + first.Code,
            [new("hours", "18"), new("hours", "19"), new("troopType", "cavalry"), new("troopTier", "9"), new("note", "front")]
        );
        Assert.Equal("/sign-ups/" + first.Code + "?done=saved", saved.Headers.Location!.OriginalString);
        Assert.Equal(Gid, Assert.Single(await env.Signups.ListAsync(first.Id)).GovernorId);

        // Next event: one tap with the same hours and troop, the note left out, and a posted ID ignored.
        var again = await PageAsync(s, "/sign-ups/" + second.Code);
        Assert.Contains("data-signup-join", again);
        Assert.Contains("data-signup-quick-hours", again);
        var tap = await s.PostFormAsync("/sign-ups/" + second.Code, "/sign-ups/" + second.Code + "/join", new() { ["governorId"] = Other });
        Assert.Equal("/sign-ups/" + second.Code + "?done=saved", tap.Headers.Location!.OriginalString);
        var row = Assert.Single(await env.Signups.ListAsync(second.Id));
        Assert.Equal((Gid, "cavalry", 9, null), (row.GovernorId, row.TroopType, row.TroopTier, row.Note));
        Assert.Equal([18, 19], row.Hours);
        Assert.Equal(0, env.MightPulse.Player.Calls);

        // Tapping again is "already"; and a second device of the same account sees and withdraws the entry with no cookie.
        var dup = await s.PostFormAsync("/sign-ups/" + second.Code, "/sign-ups/" + second.Code + "/join");
        Assert.Equal("/sign-ups/" + second.Code + "?done=already", dup.Headers.Location!.OriginalString);
        var phone = await UserSession.SignedInAsync(env.Site, Id("Google", "ot1", "ot1@example.com", true, "Member ot1"));
        Assert.Contains($"data-signup-mine=\"{Gid}\"", await PageAsync(phone, "/sign-ups/" + second.Code));
        var gone = await phone.PostFormAsync("/sign-ups/" + second.Code, "/sign-ups/" + second.Code + "/withdraw");
        Assert.Equal("/sign-ups/" + second.Code + "?done=withdrawn", gone.Headers.Location!.OriginalString);
        Assert.Empty(await env.Signups.ListAsync(second.Id));
    }

    [Fact]
    public async Task A_member_the_rule_refuses_sees_a_switched_off_button_with_the_first_reason_and_cannot_join()
    {
        using var env = NewEnv();
        var s = await LinkedAsync(env, Gid, "ot2");
        var type = await AskingAsync(env, hours: false);
        var ev = await EventOfAsync(env, type);
        // The home kingdom is another one: the rule signups.join (home alliances by default) refuses a kingdom 1241 player.
        await env.Configure(x => x with { HomeKingdomId = 2000, HomeAllianceTag = "ZZZ" });

        var page = await PageAsync(s, "/sign-ups/" + ev.Code);
        Assert.Contains("aria-disabled=\"true\"", page);
        Assert.Contains("data-signup-reason=\"OutOfScopeKingdom\"", page);
        Assert.Contains("aria-describedby=\"su-reason\"", page);

        var post = await s.PostFormAsync("/sign-ups/" + ev.Code, "/sign-ups/" + ev.Code + "/join");
        Assert.Equal(HttpStatusCode.OK, post.StatusCode);
        Assert.Empty(await env.Signups.ListAsync(ev.Id));
    }

    [Fact]
    public async Task Quick_join_is_off_for_the_signed_out_and_the_unlinked_and_when_the_owner_turns_it_off()
    {
        using var env = NewEnv();
        await env.Home();
        var type = await AskingAsync(env, hours: false);
        var ev = await EventOfAsync(env, type);
        var url = "/sign-ups/" + ev.Code;

        var anon = await PageAsync(new UserSession(env.Site), url);
        Assert.DoesNotContain("data-signup-quick", anon);
        Assert.Contains("data-signup-link-nudge", anon);
        Assert.Contains("name=\"governorId\"", anon);

        var unlinked = await UserSession.SignedInAsync(env.Site, Id("Google", "ot3", "ot3@example.com", true, "Unlinked"));
        var page = await PageAsync(unlinked, url);
        Assert.DoesNotContain("data-signup-quick", page);
        Assert.Contains("/account#acct-player", page);
        var join = await unlinked.PostFormAsync(url, url + "/join");
        Assert.Equal(url + "?done=link-needed", join.Headers.Location!.OriginalString);

        var signedOut = await new UserSession(env.Site).GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, signedOut.StatusCode);

        var member = await LinkedAsync(env, Gid, "ot4");
        Assert.Contains("data-signup-quick", await PageAsync(member, url));
        await env.Get<ISettings>().SetAsync(EventSettings.QuickJoinEnabled.Key, "false", "test");
        var off = await PageAsync(member, url);
        Assert.DoesNotContain("data-signup-quick", off);
        Assert.DoesNotContain("name=\"governorId\"", off);
    }

    // ---- the entry cookie ----

    [Fact]
    public async Task The_entry_cookie_is_ks_sv_on_sign_ups_and_an_old_one_is_reissued_once()
    {
        using var env = NewEnv();
        await env.Home();
        env.KnowPlayer(Gid, name: "Aisha");
        var type = await AskingAsync(env, hours: false);
        var ev = await EventOfAsync(env, type);
        var url = "/sign-ups/" + ev.Code;

        var phone = new UserSession(env.Site);
        var post = await phone.PostFormAsync(url, url, new() { ["governorId"] = Gid });
        var setCookie = string.Join(";", post.Headers.GetValues("Set-Cookie"));
        Assert.Contains("ks_sv_" + ev.Code + "=", setCookie);
        Assert.Contains("path=/sign-ups;", setCookie.ToLowerInvariant() + ";");
        var token = phone.CookieValue(SignupsController.CookieName(ev))!;

        // A browser that still holds the old cookie: the event page keeps the entry, sets the new cookie and deletes the old one.
        var old = new UserSession(env.Site);
        old.SetCookie(SignupsController.LegacyCookieName(ev), token);
        var res = await old.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains($"data-signup-mine=\"{Gid}\"", await res.Content.ReadAsStringAsync());
        Assert.True(old.HasCookie(SignupsController.CookieName(ev)));
        Assert.False(old.HasCookie(SignupsController.LegacyCookieName(ev)));
        Assert.Equal(token, old.CookieValue(SignupsController.CookieName(ev)));
    }

    [Fact]
    public async Task The_sign_up_list_horizon_and_cookie_life_follow_their_settings()
    {
        using var env = NewEnv();
        await env.Home();
        var type = await AskingAsync(env, hours: false);
        var near = await EventOfAsync(env, type, 24 * 10);
        var far = await EventOfAsync(env, type, 24 * 20);
        var s = new UserSession(env.Site);

        var all = await PageAsync(s, "/sign-ups");
        Assert.Contains(near.Code, all);
        Assert.Contains(far.Code, all);
        await env.Get<ISettings>().SetAsync(EventSettings.SignupHorizonDays.Key, "14", "test");
        var narrow = await PageAsync(s, "/sign-ups");
        Assert.Contains(near.Code, narrow);
        Assert.DoesNotContain(far.Code, narrow);
    }

    [Fact]
    public async Task The_availability_grid_posts_utc_hours_in_blocks_in_the_members_zone()
    {
        using var env = NewEnv();
        var s = await LinkedAsync(env, Gid, "ot5");
        await s.PostFormAsync("/account", "/me/locale", new() { ["timeZone"] = "Europe/Istanbul" });
        var type = await AskingAsync(env);
        var ev = await EventOfAsync(env, type, 48);

        var page = await PageAsync(s, "/sign-ups/" + ev.Code);
        Assert.Contains("data-zone=\"Europe/Istanbul\"", page);
        Assert.Contains("data-group=\"4\"", page);
        Assert.Equal(6, System.Text.RegularExpressions.Regex.Matches(page, "class=\"k-hours__block\"").Count);
        Assert.Equal(5, System.Text.RegularExpressions.Regex.Matches(page, "data-preset=\"").Count);
        // The local evening chip's cells post UTC hours 15 to 19 for a UTC+3 member.
        var local = AvailabilityGrid.Cells(ev.StartsUtc, TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul"));
        var evening = EventSettings.PresetsOf(EventSettings.DefaultPresets()).Single(p => p.Id == "evening");
        Assert.Equal([15, 16, 17, 18, 19], AvailabilityGrid.UtcHoursOf(evening, local).OrderBy(h => h));
    }
}

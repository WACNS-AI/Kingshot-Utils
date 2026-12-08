using System.Net;
using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Features.Events.Controllers;
using Kingshot_Utils.Features.Me;
using Kingshot_Utils.Paging;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Events;

/// <summary>The cookie reader behind My sign-ups (S7-f). No database.</summary>
public sealed class SignupCookiesTests
{
    [Fact]
    public void Only_ks_sv_cookies_with_a_code_and_a_token_are_read_in_order_up_to_the_cap()
    {
        var cookies = new Dictionary<string, string>
        {
            ["ks_sv_AAA"] = "t1",
            ["ks_su_OLD"] = "t2",
            ["other"] = "x",
            ["ks_sv_"] = "t3",
            ["ks_sv_BLANK"] = " ",
            ["ks_sv_BBB"] = "t4",
            ["ks_sv_CCC"] = "t5",
        };

        Assert.Equal([("AAA", "t1"), ("BBB", "t4"), ("CCC", "t5")], SignupCookies.Entries(cookies, 10));
        Assert.Equal([("AAA", "t1"), ("BBB", "t4")], SignupCookies.Entries(cookies, 2));
        Assert.Empty(SignupCookies.Entries(cookies, 0));
    }
}

/// <summary>My sign-ups on the test database: the account list, adopting cookie entries, and what stays cookie-only.</summary>
public sealed class MySignupsTests
{
    private const string Gid = "930200001";
    private const string Other = "930200002";

    private static EventsEnv NewEnv() => new(testSignIn: true);

    private static async Task<EventType> TypeAsync(EventsEnv env, string slug)
    {
        var id = await env.Types.AddAsync(
            new EventType(0, slug, new Dictionary<string, string> { ["en"] = "Mine type" }, new Dictionary<string, string>(), true, 96,
                HasTeams: false, Teams: 0, RowsPerTeam: 0, RowSize: 0, MaxSignups: 0, DeadlineMinutes: 0, DurationMinutes: 60,
                AskAvailability: false, AskTroopType: false, AskTroopTier: false, TroopTierMax: 10, AskTruegold: false, TruegoldMax: 0, AskNote: false, Recurrence: null)
        );
        return (await env.Types.GetAsync(id!.Value))!;
    }

    private static async Task<long> UserRowAsync(EventsEnv env, string name) =>
        await env.Db.ExecuteScalarAsync<long>(
            "INSERT INTO users (display_name, security_stamp, created_utc) VALUES (@name, REPEAT('a', 32), UTC_TIMESTAMP(6)); SELECT LAST_INSERT_ID();",
            new { name }
        );

    [Fact]
    public async Task Adopt_binds_only_an_unbound_entry_of_the_given_governor_and_only_once_per_event()
    {
        using var env = NewEnv();
        await env.Home();
        env.KnowPlayer(Gid, name: "Aisha");
        env.KnowPlayer(Other, name: "Bilal");
        var type = await TypeAsync(env, "mine-a");
        var ev = (await env.Events.CreateAsync(type, env.Now.AddHours(48), null, false))!;
        var user = await UserRowAsync(env, "mine adopt");
        var mine = await env.Signups.SubmitAsync(ev, type, new SignupInput(Gid, null, null, null, null, null), null, MeContext.Anonymous);
        var theirs = await env.Signups.SubmitAsync(ev, type, new SignupInput(Other, null, null, null, null, null), null, MeContext.Anonymous);

        // Another person's entry on the same phone is not taken over.
        Assert.False(await env.Signups.AdoptAsync(ev.Id, theirs.Token, user, Gid));
        Assert.False(await env.Signups.AdoptAsync(ev.Id, "wrong-token", user, Gid));
        Assert.True(await env.Signups.AdoptAsync(ev.Id, mine.Token, user, Gid));
        Assert.Equal(user, (await env.Signups.FindMineAsync(ev.Id, null, user))!.UserId);
        // Already bound: a second adoption changes nothing.
        Assert.False(await env.Signups.AdoptAsync(ev.Id, mine.Token, user, Gid));
    }

    [Fact]
    public async Task The_page_adopts_the_cookie_of_the_linked_player_lists_the_rest_and_a_cleared_cookie_keeps_the_entry()
    {
        using var env = NewEnv();
        await env.Home();
        env.KnowPlayer(Gid, name: "Aisha");
        env.KnowPlayer(Other, name: "Bilal");
        var type = await TypeAsync(env, "mine-b");
        var evMine = (await env.Events.CreateAsync(type, env.Now.AddHours(48), null, false))!;
        var evOther = (await env.Events.CreateAsync(type, env.Now.AddHours(72), null, false))!;
        var a = await env.Signups.SubmitAsync(evMine, type, new SignupInput(Gid, null, null, null, null, null), null, MeContext.Anonymous);
        var b = await env.Signups.SubmitAsync(evOther, type, new SignupInput(Other, null, null, null, null, null), null, MeContext.Anonymous);

        var member = await OneTapSignupTests.LinkedForTestsAsync(env, Gid, "mine1");
        member.SetCookie(SignupsController.CookieName(evMine), a.Token!);
        member.SetCookie(SignupsController.CookieName(evOther), b.Token!);

        var res = await member.GetAsync("/sign-ups/mine");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var html = await res.Content.ReadAsStringAsync();
        Assert.Contains($"data-mine-row=\"{evMine.Code}\"", html);
        Assert.DoesNotContain($"data-mine-row=\"{evOther.Code}\"", html);
        Assert.Contains($"data-mine-device-row=\"{evOther.Code}\"", html);
        Assert.False(member.HasCookie(SignupsController.CookieName(evMine)));
        Assert.True(member.HasCookie(SignupsController.CookieName(evOther)));

        // With the cookie gone the account still lists and edits the entry.
        var again = await member.GetAsync("/sign-ups/mine");
        Assert.Contains($"data-mine-row=\"{evMine.Code}\"", await again.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Signed_out_sees_the_notice_and_the_device_entries_and_the_setting_can_turn_adoption_off()
    {
        using var env = NewEnv();
        await env.Home();
        env.KnowPlayer(Gid, name: "Aisha");
        var type = await TypeAsync(env, "mine-c");
        var ev = (await env.Events.CreateAsync(type, env.Now.AddHours(48), null, false))!;
        var entry = await env.Signups.SubmitAsync(ev, type, new SignupInput(Gid, null, null, null, null, null), null, MeContext.Anonymous);

        var phone = new UserSession(env.Site);
        phone.SetCookie(SignupsController.CookieName(ev), entry.Token!);
        var html = await (await phone.GetAsync("/sign-ups/mine")).Content.ReadAsStringAsync();
        Assert.Contains("data-mine-signin", html);
        Assert.Contains($"data-mine-device-row=\"{ev.Code}\"", html);

        await env.Get<ISettings>().SetAsync(EventSettings.MySignupsAdoptCookies.Key, "false", "test");
        var member = await OneTapSignupTests.LinkedForTestsAsync(env, Gid, "mine2");
        member.SetCookie(SignupsController.CookieName(ev), entry.Token!);
        var off = await (await member.GetAsync("/sign-ups/mine")).Content.ReadAsStringAsync();
        Assert.Contains($"data-mine-device-row=\"{ev.Code}\"", off);
        Assert.True(member.HasCookie(SignupsController.CookieName(ev)));
    }

    [Fact]
    public async Task Withdraw_from_the_list_removes_the_account_entry_not_a_remembered_cookie_entry_and_unbound_rows_have_no_buttons()
    {
        using var env = NewEnv();
        await env.Home();
        env.KnowPlayer(Gid, name: "Aisha");
        env.KnowPlayer(Other, name: "Bilal");
        var type = await TypeAsync(env, "mine-d");
        var ev = (await env.Events.CreateAsync(type, env.Now.AddHours(48), null, false))!;
        var legacy = (await env.Events.CreateAsync(type, env.Now.AddHours(72), null, false))!;
        var member = await OneTapSignupTests.LinkedForTestsAsync(env, Gid, "mine3");
        var uid = await env.Db.ExecuteScalarAsync<long>("SELECT user_id FROM governor_links WHERE governor_id = @Gid", new { Gid });
        var own = await env.Signups.SubmitAsync(ev, type, new SignupInput(Gid, null, null, null, null, null), null, MeContext.Anonymous);
        await env.Signups.AdoptAsync(ev.Id, own.Token, uid, Gid);
        var theirs = await env.Signups.SubmitAsync(legacy, type, new SignupInput(Other, null, null, null, null, null), null, MeContext.Anonymous);
        var otherSameEvent = await env.Signups.SubmitAsync(ev, type, new SignupInput(Other, null, null, null, null, null), null, MeContext.Anonymous);
        member.SetCookie(SignupsController.CookieName(ev), otherSameEvent.Token!);

        var html = await (await member.GetAsync("/sign-ups/mine")).Content.ReadAsStringAsync();
        Assert.Contains("data-mine-withdraw", html);
        await member.PostFormAsync("/sign-ups/mine", "/sign-ups/" + ev.Code + "/withdraw", new() { ["account"] = "true" });

        var left = await env.Signups.ListAsync(ev.Id);
        Assert.Equal([Other], left.Select(r => r.GovernorId).ToArray());
        Assert.NotNull(theirs.Token);
    }
}

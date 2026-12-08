using System.Globalization;
using System.Net;
using Kingshot_Utils.Features.GiftCodes.Redeem;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.Secrets;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Kingshot_Utils.Tests.GiftCodes;

public class RedeemPagesTests
{
    private const string Gid = "123456789";

    [Fact]
    public async Task Owner_can_open_successful_and_already_claimed_players_for_each_code()
    {
        using var env = new RedeemEnv();
        var code = await env.PublishAsync("VIP777");
        var other = await env.PublishAsync("OTHER7");
        await env.Db.ExecuteAsync(
            """
            INSERT INTO gift_code_players (governor_id, nickname, alliance_tag, source, created_utc, updated_utc) VALUES
            ('123456789', 'Alice', 'NAM', 'owner', UTC_TIMESTAMP(6), UTC_TIMESTAMP(6)),
            ('234567890', 'Bob', 'NAM', 'owner', UTC_TIMESTAMP(6), UTC_TIMESTAMP(6)),
            ('345678901', 'Carol', 'KOR', 'owner', UTC_TIMESTAMP(6), UTC_TIMESTAMP(6))
            """
        );
        await env.Db.ExecuteAsync(
            """
            INSERT INTO gift_code_redemptions (code_id, governor_id, status, next_attempt_utc, updated_utc) VALUES
            (@code, '123456789', 'success', UTC_TIMESTAMP(6), UTC_TIMESTAMP(6)),
            (@code, '234567890', 'already', UTC_TIMESTAMP(6), UTC_TIMESTAMP(6)),
            (@other, '345678901', 'success', UTC_TIMESTAMP(6), UTC_TIMESTAMP(6))
            """,
            new { code, other }
        );
        var admin = await AdminSession.SignedInAsync(env.Site);

        var progress = await (await admin.GetAsync("/admin/gift-redeem")).Content.ReadAsStringAsync();
        Assert.Contains($"/admin/gift-redeem/code/{code}/claims?status=success", progress);
        Assert.Contains($"/admin/gift-redeem/code/{code}/claims?status=already", progress);

        var success = await (await admin.GetAsync($"/admin/gift-redeem/code/{code}/claims?status=success")).Content.ReadAsStringAsync();
        Assert.Contains("data-claim-player=\"123456789\" data-claim-status=\"success\"", success);
        Assert.Contains("Alice", success);
        Assert.DoesNotContain("Bob", success);
        Assert.DoesNotContain("Carol", success);

        var already = await (await admin.GetAsync($"/admin/gift-redeem/code/{code}/claims?status=already")).Content.ReadAsStringAsync();
        Assert.Contains("data-claim-player=\"234567890\" data-claim-status=\"already\"", already);
        Assert.Contains("Bob", already);
        Assert.DoesNotContain("Alice", already);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync($"/admin/gift-redeem/code/{code}/claims?status=queued")).StatusCode);
        Assert.NotEqual(
            HttpStatusCode.OK,
            (await new AdminSession(env.Site).GetAsync($"/admin/gift-redeem/code/{code}/claims?status=success")).StatusCode
        );
    }

    [Fact]
    public async Task Player_registers_their_linked_id_and_sees_claimed_codes()
    {
        using var env = new RedeemEnv();
        var code = await env.PublishAsync("VIP777");
        await env.PublishAsync("KS1025");
        env.KnowPlayer(Gid);
        var s = await env.PlayerAsync(Gid);

        var list = await (await s.GetAsync("/gift-codes")).Content.ReadAsStringAsync();
        Assert.Contains("data-me-register-card", list); // My panel is on the list page itself

        // The form shows the linked ID; there is no box to type another one.
        var form = await (await s.GetAsync("/gift-codes")).Content.ReadAsStringAsync();
        Assert.Contains($"data-me-own-id>{Gid}<", form);
        Assert.DoesNotContain("name=\"governorId\"", form);

        var reg = await s.PostFormAsync("/gift-codes", "/gift-codes/me/register", new());
        Assert.Equal(HttpStatusCode.Redirect, reg.StatusCode);
        Assert.Equal("/gift-codes?done=registered", reg.Headers.Location!.OriginalString);

        env.Game.Script.Enqueue(new RedeemAnswer(RedeemOutcome.Success, "SUCCESS"));
        env.Game.Script.Enqueue(new RedeemAnswer(RedeemOutcome.Failed, "Timed out"));
        await env.NewJob().RunBatchAsync(CancellationToken.None);

        var page = await (await s.GetAsync("/gift-codes")).Content.ReadAsStringAsync();
        Assert.Contains($"data-me-player=\"{Gid}\"", page);
        Assert.Contains("data-me-code=\"KS1025\" data-me-status=\"queued\"", page);
        Assert.Contains("k-giftcode--claimed\" data-giftcode=\"VIP777\" data-me-code=\"VIP777\" data-me-status=\"success\"", page);
        Assert.Equal(1, page.Split("data-me-redeem").Length - 1); // only the unclaimed code offers "redeem now"
        Assert.Equal("success", await env.StatusAsync(code, Gid));
    }

    [Fact]
    public async Task Redeem_now_and_remove_from_the_status_page()
    {
        using var env = new RedeemEnv();
        var code = await env.PublishAsync("VIP777");
        env.KnowPlayer(Gid);
        await env.Players.RegisterSelfAsync(Gid);
        var s = await env.PlayerAsync(Gid);

        var now = await s.PostFormAsync("/gift-codes", "/gift-codes/me/redeem", new() { ["codeId"] = code.ToString() });
        Assert.StartsWith("/gift-codes?run=", now.Headers.Location!.OriginalString);
        Assert.True(await Eventually.UntilAsync(async () => await env.StatusAsync(code, Gid) == "success"));
        Assert.True(
            await Eventually.UntilAsync(async () =>
                (await (await s.GetAsync(now.Headers.Location.OriginalString)).Content.ReadAsStringAsync()).Contains(
                    "data-me-notice=\"result-success\""
                )
            )
        );

        var remove = await s.PostFormAsync("/gift-codes", "/gift-codes/me/remove", new());
        Assert.Equal("/gift-codes?done=removed", remove.Headers.Location!.OriginalString);
        Assert.Null(await env.Players.GetAsync(Gid));
        Assert.Null(await env.StatusAsync(code, Gid));
    }

    [Fact]
    public async Task Signed_out_visitors_are_sent_to_sign_in_and_change_nothing()
    {
        using var env = new RedeemEnv();
        var code = await env.PublishAsync("VIP777");
        env.KnowPlayer(Gid);
        await env.Players.RegisterSelfAsync(Gid);
        var anonymous = new UserSession(env.Site);

        // The list is public; an ID in the address shows nothing of anyone, and the old per-player address forwards without the ID.
        var page = await anonymous.GetAsync($"/gift-codes?id={Gid}");
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.DoesNotContain(Gid, await page.Content.ReadAsStringAsync());
        var old = await anonymous.GetAsync($"/gift-codes/me?id={Gid}");
        Assert.Equal(HttpStatusCode.Redirect, old.StatusCode);
        Assert.Equal("/gift-codes", old.Headers.Location!.OriginalString);

        // A token from a public page still cannot remove or redeem someone's ID.
        var remove = await anonymous.PostFormAsync("/privacy/remove-player", "/gift-codes/me/remove", new() { ["governorId"] = Gid });
        Assert.StartsWith("/signin?returnUrl=", remove.Headers.Location!.OriginalString);
        var redeem = await anonymous.PostFormAsync(
            "/privacy/remove-player",
            "/gift-codes/me/redeem",
            new() { ["governorId"] = Gid, ["codeId"] = code.ToString() }
        );
        Assert.StartsWith("/signin?returnUrl=", redeem.Headers.Location!.OriginalString);
        Assert.NotNull(await env.Players.GetAsync(Gid));
    }

    [Fact]
    public async Task A_player_sees_and_acts_on_their_own_id_only()
    {
        const string Other = "987654321";
        using var env = new RedeemEnv();
        var code = await env.PublishAsync("VIP777");
        env.KnowPlayer(Gid);
        await env.Players.RegisterSelfAsync(Gid);
        await env.Players.RegisterSelfAsync(Other);
        var s = await env.PlayerAsync(Gid);

        var page = await (await s.GetAsync($"/gift-codes?id={Other}")).Content.ReadAsStringAsync();
        Assert.Contains("data-me-notice=\"not-yours\"", page);
        Assert.Contains($"data-me-player=\"{Gid}\"", page);
        Assert.DoesNotContain($"data-me-player=\"{Other}\"", page);

        // Posting someone else's ID acts on the player's own.
        await s.PostFormAsync("/gift-codes", "/gift-codes/me/redeem", new() { ["governorId"] = Other, ["codeId"] = code.ToString() });
        Assert.True(await Eventually.UntilAsync(async () => await env.StatusAsync(code, Gid) == "success"));
        Assert.NotEqual("success", await env.StatusAsync(code, Other));
        await s.PostFormAsync("/gift-codes", "/gift-codes/me/remove", new() { ["governorId"] = Other });
        Assert.NotNull(await env.Players.GetAsync(Other));
        Assert.Null(await env.Players.GetAsync(Gid));
    }

    [Fact]
    public async Task Me_page_codes_are_paged_and_results_cover_only_the_page()
    {
        using var env = new RedeemEnv();
        Assert.True((await env.Get<ISettings>().SetAsync("giftcodes.page.active_page_size", "5", "test")).Ok);
        long first = 0;
        for (var i = 1; i <= 12; i++)
        {
            var id = await env.PublishAsync($"CODE{i:000}");
            first = first == 0 ? id : first;
        }
        env.KnowPlayer(Gid);
        await env.Players.RegisterSelfAsync(Gid);
        await env.Db.ExecuteAsync(
            "INSERT INTO gift_code_redemptions (code_id, governor_id, status, next_attempt_utc, updated_utc) VALUES (@first, @gid, 'success', UTC_TIMESTAMP(6), UTC_TIMESTAMP(6)) ON DUPLICATE KEY UPDATE status = VALUES(status)",
            new { first, gid = Gid }
        );
        var s = await env.PlayerAsync(Gid);

        var p1 = await (await s.GetAsync("/gift-codes")).Content.ReadAsStringAsync();
        Assert.Equal(5, p1.Split("data-me-code=").Length - 1);
        Assert.Contains("1 of 12 active codes claimed", p1);

        var p3 = await (await s.GetAsync("/gift-codes?page=3")).Content.ReadAsStringAsync();
        Assert.Equal(2, p3.Split("data-me-code=").Length - 1);
        Assert.Contains("1 of 12 active codes claimed", p3);
        Assert.Contains("data-pager=\"page\"", p3);
    }

    [Fact]
    public async Task Me_page_progress_counts_claimed_active_codes()
    {
        using var env = new RedeemEnv();
        var a = await env.PublishAsync("ACT001");
        var b = await env.PublishAsync("ACT002");
        var c = await env.PublishAsync("ACT003");
        await env.PublishAsync("ACT004");
        var ended = await env.PublishAsync("OLD001");
        await env.Codes.EndAsync(ended);
        env.KnowPlayer(Gid);
        await env.Players.RegisterSelfAsync(Gid);
        await env.Db.ExecuteAsync(
            """
            INSERT INTO gift_code_redemptions (code_id, governor_id, status, next_attempt_utc, updated_utc) VALUES
            (@a, @gid, 'success', UTC_TIMESTAMP(6), UTC_TIMESTAMP(6)),
            (@b, @gid, 'success', UTC_TIMESTAMP(6), UTC_TIMESTAMP(6)),
            (@c, @gid, 'already', UTC_TIMESTAMP(6), UTC_TIMESTAMP(6)),
            (@ended, @gid, 'success', UTC_TIMESTAMP(6), UTC_TIMESTAMP(6))
            ON DUPLICATE KEY UPDATE status = VALUES(status)
            """,
            new
            {
                a,
                b,
                c,
                ended,
                gid = Gid,
            }
        );
        var s = await env.PlayerAsync(Gid);

        var page = await (await s.GetAsync("/gift-codes")).Content.ReadAsStringAsync();
        Assert.Contains("3 of 4 active codes claimed", page);
    }

    [Fact]
    public async Task Anonymous_visitor_sees_the_list_without_ids_and_the_old_page_forwards()
    {
        using var env = new RedeemEnv();
        await env.PublishAsync("VIP777");
        env.KnowPlayer(Gid);
        await env.Players.RegisterSelfAsync(Gid);
        var anonymous = new UserSession(env.Site);

        var me = await anonymous.GetAsync("/gift-codes/me");
        Assert.Equal(HttpStatusCode.Redirect, me.StatusCode);
        Assert.Equal("/gift-codes", me.Headers.Location!.OriginalString);

        var list = await (await anonymous.GetAsync("/gift-codes")).Content.ReadAsStringAsync();
        Assert.DoesNotContain(Gid, list);
    }

    [Fact]
    public async Task Remove_form_lives_in_a_closed_confirm()
    {
        using var env = new RedeemEnv();
        await env.PublishAsync("VIP777");
        env.KnowPlayer(Gid);
        await env.Players.RegisterSelfAsync(Gid);
        var s = await env.PlayerAsync(Gid);

        var page = await (await s.GetAsync("/gift-codes")).Content.ReadAsStringAsync();
        Assert.Contains("action=\"/gift-codes/me/remove\"", page);
        // The v2 confirm (k-confirm): the form sits inside a closed danger confirm, so the first press only asks.
        var removeAt = page.IndexOf("action=\"/gift-codes/me/remove\"", StringComparison.Ordinal);
        var start = page.LastIndexOf("<details", removeAt, StringComparison.Ordinal);
        Assert.DoesNotContain("</details>", page[start..removeAt]);
        var tag = page[start..page.IndexOf('>', start)];
        Assert.StartsWith("<details class=\"k-confirm k-confirm--danger\"", tag);
        Assert.DoesNotContain(" open", tag);
        Assert.DoesNotContain("k-fold", page[start..removeAt]);
        Assert.Contains("k-confirm-question", page[start..removeAt]);
    }

    [Fact]
    public async Task Signed_in_without_a_linked_id_is_asked_to_link_one()
    {
        using var env = new RedeemEnv();
        var s = await UserSession.SignedInAsync(env.Site, Kingshot_Utils.Tests.Accounts.SignInFlowTests.Id("Google", "nolink"));

        var page = await (await s.GetAsync("/gift-codes")).Content.ReadAsStringAsync();
        Assert.Contains("data-me-needs-link", page);
        Assert.Contains("href=\"/account#acct-player\"", page);
        Assert.Equal(
            "/gift-codes",
            (await s.PostFormAsync("/gift-codes", "/gift-codes/me/register", new())).Headers.Location!.OriginalString
        );
    }

    [Fact]
    public async Task An_unknown_linked_id_is_explained()
    {
        using var env = new RedeemEnv();
        env.MightPulse.Player.Returns(Kingshot_Utils.MightPulse.MightPulseStatus.NotFound);
        var s = await env.PlayerAsync(Gid);

        var unknown = await s.PostFormAsync("/gift-codes", "/gift-codes/me/register", new());
        Assert.Contains("data-me-notice=\"not-found\"", await unknown.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Ids_registered_before_sign_in_wait_for_their_holder_and_owner_ids_keep_running()
    {
        using var env = new RedeemEnv();
        env.KnowPlayer(Gid);
        await env.Players.RegisterSelfAsync(Gid);
        await env.Db.ExecuteAsync(
            "INSERT INTO gift_code_players (governor_id, source, created_utc, updated_utc) VALUES ('555666777', 'owner', UTC_TIMESTAMP(6), UTC_TIMESTAMP(6))"
        );

        // The migration that moved registering behind sign-in.
        await env.Db.ExecuteAsync(
            File.ReadAllText(Path.Combine(RepoPaths.AppRoot(), "Data", "Migrations", "0032_gift_redeem_reregister.sql"))
        );
        var self = (await env.Players.GetAsync(Gid))!;
        Assert.True(self.Paused);
        Assert.Equal(GiftRedeemService.PlayerPausedReregister, self.PausedReason);
        Assert.False((await env.Players.GetAsync("555666777"))!.Paused);

        // The account holding the ID turns it back on.
        var s = await env.PlayerAsync(Gid);
        var page = await (await s.GetAsync("/gift-codes")).Content.ReadAsStringAsync();
        Assert.Contains("data-me-reregister", page);
        Assert.Equal(
            "/gift-codes?done=already",
            (await s.PostFormAsync("/gift-codes", "/gift-codes/me/register", new())).Headers.Location!.OriginalString
        );
        Assert.False((await env.Players.GetAsync(Gid))!.Paused);
    }

    [Fact]
    public async Task The_owner_opens_any_ids_page_from_admin()
    {
        using var env = new RedeemEnv();
        env.KnowPlayer(Gid);
        await env.Players.RegisterSelfAsync(Gid);
        var owner = await AdminSession.SignedInAsync(env.Site);

        var page = await (await owner.GetAsync($"/gift-codes?id={Gid}")).Content.ReadAsStringAsync();
        Assert.Contains($"data-me-player=\"{Gid}\"", page);
    }

    [Fact]
    public async Task Recaptcha_off_shows_no_widget_and_keeps_strict_csp()
    {
        using var env = new RedeemEnv();
        var s = await env.PlayerAsync(Gid);

        var res = await s.GetAsync("/gift-codes");
        var html = await res.Content.ReadAsStringAsync();

        Assert.Contains("data-me-register", html);
        Assert.DoesNotContain("g-recaptcha", html);
        Assert.DoesNotContain("google.com", res.Headers.GetValues("Content-Security-Policy").Single());
    }

    [Fact]
    public async Task Recaptcha_on_needs_a_passing_token()
    {
        using var env = new RedeemEnv();
        var protector = env.Get<ISecretProtector>();
        await env.Configure(s =>
            s with
            {
                RecaptchaEnabled = true,
                RecaptchaSiteKey = "site-key-1",
                RecaptchaSecretProtected = protector.Protect(SecretPurposes.RecaptchaSecret, "secret-1"),
            }
        );
        env.KnowPlayer(Gid);
        var s = await env.PlayerAsync(Gid);

        var form = await s.GetAsync("/gift-codes");
        var html = await form.Content.ReadAsStringAsync();
        Assert.Contains("data-sitekey=\"site-key-1\"", html);
        Assert.Contains("<script src=\"https://www.google.com/recaptcha/api.js\" async defer></script>", html);
        Assert.DoesNotContain("/js/features/recaptcha.js", html); // the v2 checkbox needs nothing of ours
        Assert.Contains("https://www.google.com/recaptcha/", form.Headers.GetValues("Content-Security-Policy").Single());

        // No token: refused without calling Google.
        var none = await s.PostFormAsync("/gift-codes", "/gift-codes/me/register", new());
        Assert.Contains("data-me-notice=\"captcha\"", await none.Content.ReadAsStringAsync());
        Assert.Null(await env.Players.GetAsync(Gid));

        // Google says no.
        env.Web.On(Kingshot_Utils.Security.RecaptchaValidator.VerifyUrl, HttpStatusCode.OK, """{"success":false}""", "application/json");
        var rejected = await s.PostFormAsync("/gift-codes", "/gift-codes/me/register", new() { ["g-recaptcha-response"] = "tok" });
        Assert.Contains("data-me-notice=\"captcha\"", await rejected.Content.ReadAsStringAsync());

        // Google says yes; the secret travels in the POST body.
        env.Web.On(Kingshot_Utils.Security.RecaptchaValidator.VerifyUrl, HttpStatusCode.OK, """{"success":true}""", "application/json");
        var ok = await s.PostFormAsync("/gift-codes", "/gift-codes/me/register", new() { ["g-recaptcha-response"] = "tok" });
        Assert.Equal(HttpStatusCode.Redirect, ok.StatusCode);
        var verify = env.Web.Requests.Last();
        Assert.DoesNotContain("secret", verify.RequestUri!.Query);
        Assert.Contains("secret=secret-1", env.Web.Bodies.Last());
    }

    [Fact]
    public async Task Recaptcha_v3_key_gets_a_hidden_token_field_and_needs_a_good_score_for_this_form()
    {
        using var env = new RedeemEnv();
        var protector = env.Get<ISecretProtector>();
        await env.Configure(s =>
            s with
            {
                RecaptchaEnabled = true,
                RecaptchaKind = RecaptchaKind.Score,
                RecaptchaSiteKey = "site-key-3",
                RecaptchaSecretProtected = protector.Protect(SecretPurposes.RecaptchaSecret, "secret-3"),
                RecaptchaMinScore = 0.5,
            }
        );
        env.KnowPlayer(Gid);
        var s = await env.PlayerAsync(Gid);

        var form = await s.GetAsync("/gift-codes");
        var html = await form.Content.ReadAsStringAsync();
        Assert.Contains("<script src=\"https://www.google.com/recaptcha/api.js?render=site-key-3\" async defer></script>", html);
        Assert.Contains("<script type=\"module\" src=\"/js/features/recaptcha.js?v=", html); // the token is fetched by our own script
        Assert.Contains("data-recaptcha-v3=\"site-key-3\"", html);
        Assert.Contains("data-recaptcha-action=\"register\"", html);
        Assert.DoesNotContain("class=\"g-recaptcha\"", html); // no checkbox: it would show "Invalid key type"
        Assert.Contains("https://www.google.com/recaptcha/", form.Headers.GetValues("Content-Security-Policy").Single());

        async Task<string> Post()
        {
            var r = await s.PostFormAsync("/gift-codes", "/gift-codes/me/register", new() { ["g-recaptcha-response"] = "tok" });
            return r.StatusCode == HttpStatusCode.Redirect ? "ok" : await r.Content.ReadAsStringAsync();
        }

        var verify = Kingshot_Utils.Security.RecaptchaValidator.VerifyUrl;
        env.Web.On(verify, HttpStatusCode.OK, """{"success":true}""", "application/json"); // a checkbox token: no score
        Assert.Contains("data-me-notice=\"captcha\"", await Post());
        env.Web.On(verify, HttpStatusCode.OK, """{"success":true,"score":0.9}""", "application/json");
        Assert.Contains("data-me-notice=\"captcha\"", await Post());
        env.Web.On(verify, HttpStatusCode.OK, """{"success":true,"score":0.2,"action":"register"}""", "application/json");
        Assert.Contains("data-me-notice=\"captcha\"", await Post());
        env.Web.On(verify, HttpStatusCode.OK, """{"success":true,"score":0.9,"action":"signup"}""", "application/json"); // another form's token
        Assert.Contains("data-me-notice=\"captcha\"", await Post());
        env.Web.On(verify, HttpStatusCode.OK, """{"success":true,"score":0.9,"action":"register"}""", "application/json");
        Assert.Equal("ok", await Post());
    }

    // ------------------------------------------------------------------ admin --

    [Fact]
    public async Task Admin_requires_owner()
    {
        using var env = new RedeemEnv();
        var res = await env
            .Site.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false })
            .GetAsync("/admin/gift-redeem");
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
    }

    [Fact]
    public async Task Owner_sees_progress_and_manages_ids()
    {
        using var env = new RedeemEnv();
        await env.PublishAsync("VIP777");
        env.KnowPlayer(Gid);
        await env.Players.RegisterSelfAsync(Gid);
        var owner = await AdminSession.SignedInAsync(env.Site);

        var page = await (await owner.GetAsync("/admin/gift-redeem")).Content.ReadAsStringAsync();
        Assert.Contains("data-progress=\"VIP777\"", page);
        Assert.Contains($"data-player=\"{Gid}\"", page);
        Assert.Contains("href=\"/admin/gift-redeem\"", page);

        var pause = await owner.PostFormAsync("/admin/gift-redeem", $"/admin/gift-redeem/players/{Gid}/pause", new());
        Assert.Equal("/admin/gift-redeem?done=player-paused", pause.Headers.Location!.OriginalString);
        Assert.True((await env.Players.GetAsync(Gid))!.Paused);

        await owner.PostFormAsync("/admin/gift-redeem", "/admin/gift-redeem/pause", new());
        Assert.Equal(GiftRedeemService.PauseOwner, (await env.Queue.StateAsync()).PauseReason);
        await owner.PostFormAsync("/admin/gift-redeem", "/admin/gift-redeem/resume", new());
        Assert.Null((await env.Queue.StateAsync()).PauseReason);
    }

    [Fact]
    public async Task Owner_adds_any_player_by_id_even_outside_the_home_kingdom_and_with_no_alliance()
    {
        using var env = new RedeemEnv();
        // Registration is limited to the home alliance, and this player is in another kingdom with no alliance.
        await env.Configure(s =>
            s with
            {
                HomeKingdomId = 1241,
                HomeAllianceTag = "NAM",
                GiftRedeemWhoMayRegister = GiftRedeemAudience.HomeAlliance,
            }
        );
        env.KnowPlayer("123456789", kid: 999, tag: null, name: "Loner");
        Assert.Equal(RegisterResult.NotAllowed, (await env.Players.RegisterSelfAsync("123456789")).Result);
        var owner = await AdminSession.SignedInAsync(env.Site);

        var page = await (await owner.GetAsync("/admin/gift-redeem")).Content.ReadAsStringAsync();
        Assert.Contains("data-redeem-add-players", page);

        var add = await owner.PostFormAsync(
            "/admin/gift-redeem",
            "/admin/gift-redeem/players/add",
            new() { ["ids"] = "123456789\n123456789, not-an-id" }
        );
        Assert.Equal("/admin/gift-redeem?done=players-added&n=1&k=0&x=1", add.Headers.Location!.OriginalString);
        var added = await env.Players.GetAsync("123456789");
        Assert.NotNull(added);
        Assert.Equal(GiftCodePlayers.SourceOwner, added.Source);
        Assert.Equal(999, added.Kid);
        Assert.Equal("Loner", added.Nickname);
        Assert.Null(added.AllianceTag);

        var done = await (await owner.GetAsync(add.Headers.Location!.OriginalString)).Content.ReadAsStringAsync();
        Assert.Contains("1 new, 0 already registered, 1 skipped", done);

        var again = await owner.PostFormAsync("/admin/gift-redeem", "/admin/gift-redeem/players/add", new() { ["ids"] = "123456789" });
        Assert.Equal("/admin/gift-redeem?done=players-added&n=0&k=1&x=0", again.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task Owner_adding_players_skips_ids_the_game_does_not_know_and_rejects_empty_or_too_many()
    {
        using var env = new RedeemEnv();
        env.MightPulse.Player.Result = new MightPulseResult<PlayerDto>(MightPulseStatus.NotFound);
        var owner = await AdminSession.SignedInAsync(env.Site);

        var unknown = await owner.PostFormAsync("/admin/gift-redeem", "/admin/gift-redeem/players/add", new() { ["ids"] = "123456789" });
        Assert.Equal("/admin/gift-redeem?done=players-added&n=0&k=0&x=1", unknown.Headers.Location!.OriginalString);
        Assert.Null(await env.Players.GetAsync("123456789"));

        var empty = await owner.PostFormAsync("/admin/gift-redeem", "/admin/gift-redeem/players/add", new() { ["ids"] = " , " });
        Assert.Equal("/admin/gift-redeem?error=players-missing", empty.Headers.Location!.OriginalString);

        var many = string.Join(
            ',',
            Enumerable.Range(0, GiftCodePlayers.MaxOwnerIds + 1).Select(i => (100000000 + i).ToString(CultureInfo.InvariantCulture))
        );
        var tooMany = await owner.PostFormAsync("/admin/gift-redeem", "/admin/gift-redeem/players/add", new() { ["ids"] = many });
        Assert.Equal("/admin/gift-redeem?error=players-too-many", tooMany.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task Owner_registers_a_roster_and_adds_a_sync()
    {
        using var env = new RedeemEnv();
        env.MightPulse.Alliance.Returns(TestFixtures.Load<Kingshot_Utils.MightPulse.Dtos.AllianceDto>("alliance_full.json"));
        var owner = await AdminSession.SignedInAsync(env.Site);

        var roster = await owner.PostFormAsync(
            "/admin/gift-redeem",
            "/admin/gift-redeem/roster",
            new() { ["kid"] = "1241", ["tag"] = "NAM" }
        );
        Assert.StartsWith("/admin/gift-redeem?done=roster&n=", roster.Headers.Location!.OriginalString);
        Assert.NotNull(await env.Players.GetAsync("182042648"));

        var sync = await owner.PostFormAsync("/admin/gift-redeem", "/admin/gift-redeem/sync", new() { ["kid"] = "1241", ["tag"] = "NAM" });
        Assert.Equal("/admin/gift-redeem?done=sync-added", sync.Headers.Location!.OriginalString);
        Assert.Equal(["1241/NAM"], (await env.Get<ISiteSettingsService>().GetAsync()).GiftRedeemSyncAlliances);

        var bad = await owner.PostFormAsync("/admin/gift-redeem", "/admin/gift-redeem/roster", new() { ["kid"] = "x", ["tag"] = "NAM" });
        Assert.Equal("/admin/gift-redeem?error=alliance-invalid", bad.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task Settings_save_with_defaults_and_store_the_secret_encrypted()
    {
        using var env = new RedeemEnv();
        var owner = await AdminSession.SignedInAsync(env.Site);
        var defaults = new SiteSettings();
        Assert.Equal(
            (30, 3, 10, 3),
            (
                defaults.GiftRedeemPerMinute,
                defaults.GiftRedeemMaxRetries,
                defaults.GiftRedeemRetryDelayMinutes,
                defaults.GiftRedeemPauseAfterInvalid
            )
        );
        Assert.Equal(GiftRedeemAudience.Anyone, defaults.GiftRedeemWhoMayRegister);
        Assert.Equal(GiftRedeemLeaverAction.Pause, defaults.GiftRedeemSyncLeavers);
        Assert.Equal((16, 60), (defaults.GiftRedeemParallelCalls, defaults.GiftRedeemProxyMaxRestMinutes));
        Assert.False(defaults.RecaptchaEnabled);

        Dictionary<string, string> Form(bool recaptcha, string secret) =>
            new()
            {
                ["enabled"] = "true",
                ["perMinute"] = "20",
                ["maxRetries"] = "2",
                ["retryDelayMinutes"] = "5",
                ["pauseAfterInvalid"] = "4",
                ["whoMayRegister"] = "HomeKingdom",
                ["allianceTags"] = "AC2, nam",
                ["syncHours"] = "12",
                ["syncLeavers"] = "Remove",
                ["endpoint"] = defaults.GiftRedeemEndpoint,
                ["signingKey"] = defaults.GiftRedeemSigningKey,
                ["recaptchaEnabled"] = recaptcha ? "true" : "false",
                ["recaptchaSiteKey"] = recaptcha ? "site-key" : "",
                ["recaptchaSecret"] = secret,
                ["recaptchaMinScore"] = "0.5",
                ["recaptchaKind"] = "Score",
                ["parallelCalls"] = "8",
                ["proxyMaxRestMinutes"] = "30",
            };

        var noKeys = await owner.PostFormAsync("/admin/gift-redeem/limits", "/admin/gift-redeem/limits", Form(true, ""));
        Assert.Equal(HttpStatusCode.BadRequest, noKeys.StatusCode);
        Assert.Contains("RecaptchaKeys", await noKeys.Content.ReadAsStringAsync());

        var ok = await owner.PostFormAsync("/admin/gift-redeem/limits", "/admin/gift-redeem/limits", Form(true, "top-secret"));
        Assert.Equal("/admin/gift-redeem/limits?done=saved", ok.Headers.Location!.OriginalString);
        var s = await env.Get<ISiteSettingsService>().GetAsync();
        Assert.Equal(
            (20, 2, 5, 4, GiftRedeemAudience.HomeKingdom, 12),
            (
                s.GiftRedeemPerMinute,
                s.GiftRedeemMaxRetries,
                s.GiftRedeemRetryDelayMinutes,
                s.GiftRedeemPauseAfterInvalid,
                s.GiftRedeemWhoMayRegister,
                s.GiftRedeemSyncHours
            )
        );
        Assert.Equal(["AC2", "nam"], s.GiftRedeemAllianceTags);
        Assert.Equal((8, 30), (s.GiftRedeemParallelCalls, s.GiftRedeemProxyMaxRestMinutes));
        Assert.Equal(GiftRedeemLeaverAction.Remove, s.GiftRedeemSyncLeavers);
        Assert.Equal(RecaptchaKind.Score, s.RecaptchaKind);
        Assert.NotEqual("top-secret", s.RecaptchaSecretProtected);
        Assert.Equal("top-secret", env.Get<ISecretProtector>().Unprotect(SecretPurposes.RecaptchaSecret, s.RecaptchaSecretProtected!));

        // A blank secret keeps the stored one, and the page never shows it.
        await owner.PostFormAsync("/admin/gift-redeem/limits", "/admin/gift-redeem/limits", Form(true, ""));
        Assert.Equal(
            "top-secret",
            env.Get<ISecretProtector>()
                .Unprotect(SecretPurposes.RecaptchaSecret, (await env.Get<ISiteSettingsService>().GetAsync()).RecaptchaSecretProtected!)
        );
        Assert.DoesNotContain("top-secret", await (await owner.GetAsync("/admin/gift-redeem")).Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Imported_proxies_are_checked_first_and_only_working_ones_are_added()
    {
        using var env = new RedeemEnv();
        var owner = await AdminSession.SignedInAsync(env.Site);
        env.ProxyCheck.Dead.Add("socks5://203.0.113.66:3128");

        var started = await owner.PostFormAsync(
            "/admin/gift-redeem",
            "/admin/gift-redeem/proxies/import",
            new()
            {
                ["proxies"] =
                    "95.164.150.182:50101:alice:Hunter22\n203.0.113.66:3128\nnot-a-proxy\n# comment\nhttp://bob:Tr0ub4dor@203.0.113.8:8080",
                ["type"] = "socks5",
            }
        );
        Assert.Equal("/admin/gift-redeem/proxies?done=proxies-started#proxies", started.Headers.Location!.OriginalString);
        await env.Get<RedeemProxyTasks>().Completion;
        var html = await (await owner.GetAsync("/admin/gift-redeem/proxies")).Content.ReadAsStringAsync();
        Assert.Contains("data-proxy-task=\"done\"", html);
        Assert.Contains("data-proxy-import=\"2\"", html);
        Assert.Contains("data-import-line=\"failed\"", html);
        Assert.Contains("data-import-line=\"unreadable\"", html);

        var s = await env.Get<ISiteSettingsService>().GetAsync();
        Assert.Equal(
            ["direct", "socks5://95.164.150.182:50101", "http://203.0.113.8:8080"],
            env.Get<IRedeemExits>().All(s).Select(e => e.Label)
        );
        Assert.DoesNotContain("Hunter22", s.GiftRedeemProxiesProtected!);
        Assert.All(s.GiftRedeemProxyChecks, c => Assert.True(c.Ok));

        // The same proxy in another form is already in the list, and is not checked again.
        env.ProxyCheck.Checked.Clear();
        await owner.PostFormAsync(
            "/admin/gift-redeem",
            "/admin/gift-redeem/proxies/import",
            new() { ["proxies"] = "socks5://alice:Hunter22@95.164.150.182:50101", ["type"] = "http" }
        );
        await env.Get<RedeemProxyTasks>().Completion;
        Assert.Empty(env.ProxyCheck.Checked);
        Assert.Equal(2, env.Get<RedeemProxyList>().Entries(await env.Get<ISiteSettingsService>().GetAsync()).Count);

        var listing = await (await owner.GetAsync("/admin/gift-redeem/proxies")).Content.ReadAsStringAsync();
        Assert.Contains("data-proxies-stored=\"2\"", listing);
        Assert.Contains("data-proxy=\"socks5://95.164.150.182:50101\" data-proxy-ok=\"yes\"", listing);
        Assert.DoesNotContain("Hunter22", listing);
        Assert.DoesNotContain("Tr0ub4dor", listing);
        Assert.DoesNotContain("alice", listing);
    }

    [Fact]
    public async Task The_estimate_tile_shows_minutes_from_what_the_connections_can_do()
    {
        using var env = new RedeemEnv();
        var protector = env.Get<ISecretProtector>();
        await env.Configure(s =>
            s with
            {
                GiftRedeemProxiesProtected = protector.Protect(
                    SecretPurposes.GiftRedeemProxies,
                    "socks5://203.0.113.7:1080\nsocks5://203.0.113.8:1080\nsocks5://203.0.113.9:1080"
                ),
            }
        );
        var s = await env.Get<ISiteSettingsService>().GetAsync();
        var exits = env.Get<IRedeemExits>();
        var calls = RedeemEstimate.CallsPerMinute(
            exits.ReadyCount(s),
            s.GiftRedeemPerMinute,
            RedeemLimits.Parallel(s),
            exits.AverageCallSeconds()
        );
        var minutes = RedeemEstimate.Minutes(await env.Queue.PendingWorkAsync(), calls);
        var owner = await AdminSession.SignedInAsync(env.Site);

        var html = await (await owner.GetAsync("/admin/gift-redeem")).Content.ReadAsStringAsync();

        var tile = html[html.IndexOf("data-stat=\"estimate\"", StringComparison.Ordinal)..];
        tile = tile[..tile.IndexOf("</li>", StringComparison.Ordinal)];
        Assert.Contains($"{minutes} min", tile);
        Assert.Contains($"at about {calls} calls a minute", tile);
    }

    [Fact]
    public async Task The_connections_page_lists_every_connection_and_shows_a_resting_one()
    {
        using var env = new RedeemEnv();
        var protector = env.Get<ISecretProtector>();
        await env.Configure(s =>
            s with
            {
                GiftRedeemProxiesProtected = protector.Protect(
                    SecretPurposes.GiftRedeemProxies,
                    "socks5://203.0.113.7:1080\nsocks5://203.0.113.8:1080"
                ),
            }
        );
        var owner = await AdminSession.SignedInAsync(env.Site);

        var calm = await (await owner.GetAsync("/admin/gift-redeem/exits")).Content.ReadAsStringAsync();
        Assert.Contains("id=\"redeem-exits\"", calm);
        Assert.Contains("data-exit=\"socks5://203.0.113.7:1080\"", calm);
        Assert.DoesNotContain("data-exit-resting", calm);
        Assert.DoesNotContain("data-exits-empty", calm);

        var s = await env.Get<ISiteSettingsService>().GetAsync();
        var exits = env.Get<IRedeemExits>();
        exits.CoolDown(exits.All(s)[0], s);
        var html = await (await owner.GetAsync("/admin/gift-redeem/exits")).Content.ReadAsStringAsync();
        Assert.Contains("data-exit-resting", html);
        Assert.Contains("1 resting", html);
    }

    [Fact]
    public async Task The_four_redeem_pages_share_a_tab_row_with_the_open_page_marked()
    {
        using var env = new RedeemEnv();
        var owner = await AdminSession.SignedInAsync(env.Site);
        foreach (var (path, label) in new[] { ("/admin/gift-redeem", "Queue"), ("/admin/gift-redeem/proxies", "Proxies"), ("/admin/gift-redeem/exits", "Connections"), ("/admin/gift-redeem/limits", "Limits") })
        {
            var html = await (await owner.GetAsync(path)).Content.ReadAsStringAsync();
            foreach (var other in new[] { "/admin/gift-redeem", "/admin/gift-redeem/proxies", "/admin/gift-redeem/exits", "/admin/gift-redeem/limits" })
                Assert.Contains($"href=\"{other}\"", html);
            Assert.Matches($"<a class=\"k-tab is-active\" href=\"{path}\" aria-current=\"page\"", html);
            Assert.Equal(1, System.Text.RegularExpressions.Regex.Matches(html, "aria-current=\"page\"[^>]*>\\s*<span class=\"k-tab-label\"").Count);
            Assert.Contains(label, html);
        }
    }

    [Fact]
    public async Task Each_import_source_is_read_on_its_own_so_each_csv_header_counts()
    {
        using var env = new RedeemEnv();
        var owner = await AdminSession.SignedInAsync(env.Site);
        const string plain = "https://lists.example.com/plain.txt";
        const string table = "https://lists.example.com/table.csv";
        env.Web.On(plain, HttpStatusCode.OK, "socks5://203.0.113.30:1080\n", "text/plain");
        // A second download with its own column order.
        env.Web.On(table, HttpStatusCode.OK, "ip,port\n203.0.113.31,3128\n", "text/csv");
        var csv = System.Text.Encoding.UTF8.GetBytes("port,ip\r\n8080,203.0.113.7\r\n");

        var started = await owner.PostFileAsync(
            "/admin/gift-redeem",
            "/admin/gift-redeem/proxies/import",
            new()
            {
                ["urls"] = plain + "\n" + table,
                ["proxies"] = "host,port\n203.0.113.32,8000",
                ["type"] = "http",
            },
            "file",
            csv,
            "proxies.csv"
        );
        Assert.Equal("/admin/gift-redeem/proxies?done=proxies-started#proxies", started.Headers.Location!.OriginalString);
        var tasks = env.Get<RedeemProxyTasks>();
        await tasks.Completion;

        Assert.Equal(0, tasks.Status!.Import!.Unreadable);
        Assert.Equal(
            ["direct", "socks5://203.0.113.30:1080", "http://203.0.113.31:3128", "http://203.0.113.7:8080", "http://203.0.113.32:8000"],
            env.Get<IRedeemExits>().All(await env.Get<ISiteSettingsService>().GetAsync()).Select(e => e.Label)
        );
    }

    [Fact]
    public async Task Proxies_import_from_list_addresses_and_the_addresses_are_kept()
    {
        using var env = new RedeemEnv();
        var owner = await AdminSession.SignedInAsync(env.Site);
        const string scrape =
            "https://api.proxyscrape.com/v4/free-proxy-list/get?request=display_proxies&proxy_format=protocolipport&format=text&protocol=http%2Csocks5";
        const string broken = "https://lists.example.com/proxies.txt";
        env.Web.On(
            scrape,
            HttpStatusCode.OK,
            "http://203.0.113.20:8080\r\nsocks5://203.0.113.21:1080\r\nsocks5://203.0.113.22:1080\r\n",
            "text/plain"
        );
        env.Web.On(broken, HttpStatusCode.InternalServerError);
        env.ProxyCheck.Dead.Add("socks5://203.0.113.22:1080");

        var started = await owner.PostFormAsync(
            "/admin/gift-redeem",
            "/admin/gift-redeem/proxies/import",
            new() { ["urls"] = scrape + "\n" + broken + "\n" + scrape, ["proxies"] = "203.0.113.23:3128" }
        );
        Assert.Equal("/admin/gift-redeem/proxies?done=proxies-started#proxies", started.Headers.Location!.OriginalString);
        var tasks = env.Get<RedeemProxyTasks>();
        await tasks.Completion;

        Assert.Equal(1, env.Web.CountFor(scrape));
        var status = tasks.Status!;
        Assert.Equal(3, status.Import!.Added);
        Assert.Equal(1, status.Import.NotWorking);
        Assert.Equal([(scrape, 3, (string?)null), (broken, 0, "HTTP 500")], status.Sources!.Select(r => (r.Url, r.Lines, r.Error)));

        var s = await env.Get<ISiteSettingsService>().GetAsync();
        Assert.Equal([scrape, broken], s.GiftRedeemProxySources);
        Assert.Equal(
            ["direct", "http://203.0.113.20:8080", "socks5://203.0.113.21:1080", "http://203.0.113.23:3128"],
            env.Get<IRedeemExits>().All(s).Select(e => e.Label)
        );

        var html = await (await owner.GetAsync("/admin/gift-redeem/proxies")).Content.ReadAsStringAsync();
        Assert.Contains("data-proxy-source=\"ok\"", html);
        Assert.Contains("data-proxy-source=\"failed\"", html);
        // The addresses fill the box for the next import.
        Assert.Contains("lists.example.com/proxies.txt</textarea>", html);

        // Addresses alone are enough; a bad one is refused before anything runs.
        var bad = await owner.PostFormAsync(
            "/admin/gift-redeem",
            "/admin/gift-redeem/proxies/import",
            new() { ["urls"] = "ftp://example.com/list" }
        );
        Assert.Equal("/admin/gift-redeem/proxies?error=proxies-url#proxies", bad.Headers.Location!.OriginalString);
        Assert.Equal([scrape, broken], (await env.Get<ISiteSettingsService>().GetAsync()).GiftRedeemProxySources);
    }

    [Fact]
    public async Task Check_all_marks_dead_proxies_and_remove_not_working_drops_them()
    {
        using var env = new RedeemEnv();
        var owner = await AdminSession.SignedInAsync(env.Site);
        await owner.PostFormAsync(
            "/admin/gift-redeem",
            "/admin/gift-redeem/proxies/import",
            new() { ["proxies"] = "socks5://203.0.113.7:1080\nsocks5://203.0.113.8:1080", ["type"] = "http" }
        );
        var tasks = env.Get<RedeemProxyTasks>();
        await tasks.Completion;
        env.ProxyCheck.Dead.Add("socks5://203.0.113.8:1080");

        var check = await owner.PostFormAsync("/admin/gift-redeem", "/admin/gift-redeem/proxies/check", new());
        Assert.Equal("/admin/gift-redeem/proxies?done=proxies-started#proxies", check.Headers.Location!.OriginalString);
        await tasks.Completion;
        Assert.Equal((1, 1), (tasks.Status!.Working, tasks.Status.NotWorking));
        var listing = await (await owner.GetAsync("/admin/gift-redeem/proxies")).Content.ReadAsStringAsync();
        Assert.Contains("data-proxy=\"socks5://203.0.113.8:1080\" data-proxy-ok=\"no\"", listing);

        var prune = await owner.PostFormAsync("/admin/gift-redeem", "/admin/gift-redeem/proxies/prune", new());
        Assert.Equal("/admin/gift-redeem/proxies?done=proxies-started#proxies", prune.Headers.Location!.OriginalString);
        await tasks.Completion;
        Assert.Equal((1, 1), (tasks.Status!.Removed, tasks.Status.Kept));
        var list = env.Get<RedeemProxyList>();
        var entry = Assert.Single(list.Entries(await env.Get<ISiteSettingsService>().GetAsync()));
        Assert.Equal("socks5://203.0.113.7:1080", entry.Proxy.Label);

        var remove = await owner.PostFormAsync("/admin/gift-redeem", $"/admin/gift-redeem/proxies/{entry.Proxy.Id}/remove", new());
        Assert.Equal("/admin/gift-redeem/proxies?done=proxy-removed#proxies", remove.Headers.Location!.OriginalString);
        var s = await env.Get<ISiteSettingsService>().GetAsync();
        Assert.Null(s.GiftRedeemProxiesProtected);
        Assert.Empty(s.GiftRedeemProxyChecks);

        await owner.PostFormAsync(
            "/admin/gift-redeem",
            "/admin/gift-redeem/proxies/import",
            new() { ["proxies"] = "socks5://203.0.113.7:1080", ["type"] = "http" }
        );
        await tasks.Completion;
        var clear = await owner.PostFormAsync("/admin/gift-redeem", "/admin/gift-redeem/proxies/clear", new());
        Assert.Equal("/admin/gift-redeem/proxies?done=proxies-cleared&n=1#proxies", clear.Headers.Location!.OriginalString);
        Assert.Equal(["direct"], env.Get<IRedeemExits>().All(await env.Get<ISiteSettingsService>().GetAsync()).Select(e => e.Label));
    }

    [Fact]
    public async Task Parallel_calls_and_max_rest_are_validated_and_forms_without_them_keep_stored_values()
    {
        using var env = new RedeemEnv();
        var owner = await AdminSession.SignedInAsync(env.Site);
        var d = new SiteSettings();
        Dictionary<string, string> Base() =>
            new()
            {
                ["enabled"] = "true",
                ["perMinute"] = "30",
                ["maxRetries"] = "3",
                ["retryDelayMinutes"] = "10",
                ["pauseAfterInvalid"] = "3",
                ["whoMayRegister"] = "Anyone",
                ["syncHours"] = "24",
                ["endpoint"] = d.GiftRedeemEndpoint,
                ["signingKey"] = d.GiftRedeemSigningKey,
                ["recaptchaMinScore"] = "0.5",
            };

        foreach (
            var (key, value, code) in new[]
            {
                ("parallelCalls", "0", "ParallelCalls"),
                ("parallelCalls", "65", "ParallelCalls"),
                ("proxyMaxRestMinutes", "0", "MaxRest"),
                ("proxyMaxRestMinutes", "1441", "MaxRest"),
            }
        )
        {
            var form = Base();
            form[key] = value;
            var bad = await owner.PostFormAsync("/admin/gift-redeem/limits", "/admin/gift-redeem/limits", form);
            Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
            Assert.Contains(code, await bad.Content.ReadAsStringAsync());
        }

        await env.Configure(s => s with { GiftRedeemParallelCalls = 20, GiftRedeemProxyMaxRestMinutes = 90 });
        var kept = await owner.PostFormAsync("/admin/gift-redeem/limits", "/admin/gift-redeem/limits", Base());
        Assert.Equal("/admin/gift-redeem/limits?done=saved", kept.Headers.Location!.OriginalString);
        var s = await env.Get<ISiteSettingsService>().GetAsync();
        Assert.Equal((20, 90), (s.GiftRedeemParallelCalls, s.GiftRedeemProxyMaxRestMinutes));

        Assert.Equal(1, RedeemLimits.Parallel(new SiteSettings { GiftRedeemParallelCalls = 0 }));
        Assert.Equal(64, RedeemLimits.Parallel(new SiteSettings { GiftRedeemParallelCalls = 1000 }));
        Assert.Equal(TimeSpan.FromMinutes(1), RedeemLimits.MaxRest(new SiteSettings { GiftRedeemProxyMaxRestMinutes = 0 }));
        Assert.Equal(TimeSpan.FromMinutes(1440), RedeemLimits.MaxRest(new SiteSettings { GiftRedeemProxyMaxRestMinutes = 99999 }));
    }

    [Fact]
    public async Task Proxy_settings_save_and_an_empty_import_is_refused()
    {
        using var env = new RedeemEnv();
        var owner = await AdminSession.SignedInAsync(env.Site);
        const string page = "/admin/gift-redeem/proxies";
        const string save = "/admin/gift-redeem/proxies/settings";
        var form = new Dictionary<string, string> { ["proxyCheckUrl"] = "https://example.com/ping", ["proxyCheckSeconds"] = "9" };

        var ok = await owner.PostFormAsync(page, save, form);
        Assert.Equal("/admin/gift-redeem/proxies?done=saved#proxy-settings", ok.Headers.Location!.OriginalString);
        var s = await env.Get<ISiteSettingsService>().GetAsync();
        Assert.Equal(("https://example.com/ping", 9, true), (s.GiftRedeemProxyCheckUrl, s.GiftRedeemProxyCheckSeconds, s.GiftRedeemUseDirect));

        form["proxyCheckSeconds"] = "99";
        var bad = await owner.PostFormAsync(page, save, form);
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Contains("CheckSeconds", await bad.Content.ReadAsStringAsync());

        var empty = await owner.PostFormAsync(page, "/admin/gift-redeem/proxies/import", new() { ["proxies"] = " " });
        Assert.Equal("/admin/gift-redeem/proxies?error=proxies-missing#proxies", empty.Headers.Location!.OriginalString);

        form["proxyCheckSeconds"] = "9";
        form["proxyCheckParallel"] = "40";
        form["proxyMax"] = "200";
        await owner.PostFormAsync(page, save, form);
        s = await env.Get<ISiteSettingsService>().GetAsync();
        Assert.Equal((40, 200), (s.GiftRedeemProxyCheckParallel, s.GiftRedeemProxyMax));
        form["proxyMax"] = "5000";
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PostFormAsync(page, save, form)).StatusCode);
    }

    [Fact]
    public async Task A_big_list_imports_in_the_background_and_stops_checking_once_the_list_is_full()
    {
        using var env = new RedeemEnv();
        await env.Configure(s => s with { GiftRedeemProxyMax = 30, GiftRedeemProxyCheckParallel = 5 });
        var owner = await AdminSession.SignedInAsync(env.Site);
        // Far more than the old 30,000-character limit.
        var text = string.Join("\n", Enumerable.Range(0, 5000).Select(i => $"10.0.{i / 256}.{i % 256}:8080:user{i}:password{i}"));
        Assert.True(text.Length > 100_000);
        for (var i = 0; i < 10; i++)
            env.ProxyCheck.Dead.Add($"http://10.0.0.{i}:8080");
        // The ten dead proxies come first. Checks run several at a time and the import stops checking once the list is full,
        // so a working proxy waits until the ten dead ones have answered; otherwise a dead check a worker had already taken
        // could be cancelled by the stop and counted as skipped instead of not working.
        env.ProxyCheck.BeforeAnswer = async (label, ct) =>
        {
            if (env.ProxyCheck.Dead.Contains(label))
                return;
            while (env.ProxyCheck.Answered < 10)
                await Task.Delay(5, ct);
        };

        var started = await owner.PostFormAsync("/admin/gift-redeem", "/admin/gift-redeem/proxies/import", new() { ["proxies"] = text });
        Assert.Equal("/admin/gift-redeem/proxies?done=proxies-started#proxies", started.Headers.Location!.OriginalString);
        var tasks = env.Get<RedeemProxyTasks>();
        await tasks.Completion;

        var import = tasks.Status!.Import!;
        Assert.Equal((30, 10), (import.Added, import.NotWorking));
        Assert.True(import.Skipped > 4900, $"skipped {import.Skipped}");
        Assert.True(env.ProxyCheck.Checked.Count < 100, $"checked {env.ProxyCheck.Checked.Count}");
        Assert.True(import.Lines.Count <= RedeemProxyList.ReportLines);
        Assert.Equal(30, env.Get<RedeemProxyList>().Entries(await env.Get<ISiteSettingsService>().GetAsync()).Count);

        var status = await (await owner.GetAsync("/admin/gift-redeem/proxies/status")).Content.ReadAsStringAsync();
        Assert.Contains("\"state\":\"done\"", status);
        var page = await (await owner.GetAsync("/admin/gift-redeem/proxies")).Content.ReadAsStringAsync();
        Assert.Contains("data-proxy-import=\"30\"", page);
        Assert.DoesNotContain("password1", page);

        var dismiss = await owner.PostFormAsync("/admin/gift-redeem", "/admin/gift-redeem/proxies/dismiss", new());
        Assert.Equal("/admin/gift-redeem/proxies#proxies", dismiss.Headers.Location!.OriginalString);
        Assert.DoesNotContain("data-proxy-task", await (await owner.GetAsync("/admin/gift-redeem/proxies")).Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task A_csv_file_upload_is_imported()
    {
        using var env = new RedeemEnv();
        var owner = await AdminSession.SignedInAsync(env.Site);
        var csv = System.Text.Encoding.UTF8.GetBytes(
            "ip,port,username,password,protocol\r\n203.0.113.7,1080,alice,Hunter22,socks5\r\n203.0.113.8,8080,,,http\r\n"
        );

        var started = await owner.PostFileAsync(
            "/admin/gift-redeem",
            "/admin/gift-redeem/proxies/import",
            new() { ["proxies"] = "socks4://203.0.113.9:1080", ["type"] = "http" },
            "file",
            csv,
            "proxies.csv"
        );
        Assert.Equal("/admin/gift-redeem/proxies?done=proxies-started#proxies", started.Headers.Location!.OriginalString);
        await env.Get<RedeemProxyTasks>().Completion;

        var s = await env.Get<ISiteSettingsService>().GetAsync();
        Assert.Equal(
            ["socks5://203.0.113.7:1080", "http://203.0.113.8:8080", "socks4://203.0.113.9:1080"],
            env.Get<RedeemProxyList>().Entries(s).Select(e => e.Proxy.Label)
        );
        Assert.Equal("alice", env.Get<RedeemProxyList>().Entries(s)[0].Proxy.User);
    }

    [Fact]
    public async Task A_second_run_is_refused_while_one_is_going_and_stop_keeps_what_was_found()
    {
        using var env = new RedeemEnv();
        var owner = await AdminSession.SignedInAsync(env.Site);
        var gate = new TaskCompletionSource();
        env.ProxyCheck.Hold = gate.Task;

        await owner.PostFormAsync(
            "/admin/gift-redeem",
            "/admin/gift-redeem/proxies/import",
            new() { ["proxies"] = "203.0.113.7:8080\n203.0.113.8:8080" }
        );
        var tasks = env.Get<RedeemProxyTasks>();
        Assert.True(tasks.Running);
        var page = await (await owner.GetAsync("/admin/gift-redeem/proxies")).Content.ReadAsStringAsync();
        Assert.Contains("data-proxy-task=\"running\"", page);
        Assert.Contains(
            "\"state\":\"running\"",
            await (await owner.GetAsync("/admin/gift-redeem/proxies/status")).Content.ReadAsStringAsync()
        );

        var second = await owner.PostFormAsync("/admin/gift-redeem", "/admin/gift-redeem/proxies/check", new());
        Assert.Equal("/admin/gift-redeem/proxies?error=proxies-busy#proxies", second.Headers.Location!.OriginalString);
        var clear = await owner.PostFormAsync("/admin/gift-redeem", "/admin/gift-redeem/proxies/clear", new());
        Assert.Equal("/admin/gift-redeem/proxies?error=proxies-busy#proxies", clear.Headers.Location!.OriginalString);

        await owner.PostFormAsync("/admin/gift-redeem", "/admin/gift-redeem/proxies/stop", new());
        await tasks.Completion;
        Assert.True(tasks.Status!.Stopped);
        Assert.Equal(2, tasks.Status.Import!.Skipped);
        Assert.False(tasks.Running);
    }

    [Fact]
    public async Task Progress_counts_queued_rows_of_paused_ids_in_their_own_column()
    {
        using var env = new RedeemEnv();
        var code = await env.PublishAsync("VIP777");
        await env.Db.ExecuteAsync(
            """
            INSERT INTO gift_code_players (governor_id, nickname, alliance_tag, source, paused, paused_reason, created_utc, updated_utc) VALUES
            ('123456789', 'Alice', 'NAM', 'owner', TRUE, 'owner', UTC_TIMESTAMP(6), UTC_TIMESTAMP(6)),
            ('345678901', 'Cara', 'NAM', 'owner', TRUE, 'owner', UTC_TIMESTAMP(6), UTC_TIMESTAMP(6)),
            ('234567890', 'Bob', 'NAM', 'owner', FALSE, NULL, UTC_TIMESTAMP(6), UTC_TIMESTAMP(6))
            """
        );
        await env.Db.ExecuteAsync(
            """
            INSERT INTO gift_code_redemptions (code_id, governor_id, status, next_attempt_utc, updated_utc) VALUES
            (@code, '123456789', 'queued', UTC_TIMESTAMP(6), UTC_TIMESTAMP(6)),
            (@code, '345678901', 'queued', UTC_TIMESTAMP(6), UTC_TIMESTAMP(6)),
            (@code, '234567890', 'queued', UTC_TIMESTAMP(6), UTC_TIMESTAMP(6))
            """,
            new { code }
        );
        var admin = await AdminSession.SignedInAsync(env.Site);

        var html = await (await admin.GetAsync("/admin/gift-redeem")).Content.ReadAsStringAsync();

        Assert.Contains("title=\"Waiting for IDs you paused; they run again when you resume the ID.\"", html);
        Assert.Matches("data-progress-queued[^>]*>1</td>", html);
        Assert.Matches("data-progress-paused[^>]*>2</td>", html);
    }
}

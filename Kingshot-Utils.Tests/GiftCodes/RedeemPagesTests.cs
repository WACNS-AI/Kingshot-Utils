using System.Net;
using Kingshot_Utils.GiftCodes.Redeem;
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
    public async Task Player_registers_their_linked_id_and_sees_claimed_codes()
    {
        using var env = new RedeemEnv();
        var code = await env.PublishAsync("VIP777");
        await env.PublishAsync("KS1025");
        env.KnowPlayer(Gid);
        var s = await env.PlayerAsync(Gid);

        var list = await (await s.GetAsync("/gift-codes")).Content.ReadAsStringAsync();
        Assert.Contains("href=\"/gift-codes/me\"", list);

        // The form shows the linked ID; there is no box to type another one.
        var form = await (await s.GetAsync("/gift-codes/me")).Content.ReadAsStringAsync();
        Assert.Contains($"data-me-own-id>{Gid}<", form);
        Assert.DoesNotContain("name=\"governorId\"", form);

        var reg = await s.PostFormAsync("/gift-codes/me", "/gift-codes/me/register", new());
        Assert.Equal(HttpStatusCode.Redirect, reg.StatusCode);
        Assert.Equal("/gift-codes/me?done=registered", reg.Headers.Location!.OriginalString);

        env.Game.Script.Enqueue(new RedeemAnswer(RedeemOutcome.Success, "SUCCESS"));
        env.Game.Script.Enqueue(new RedeemAnswer(RedeemOutcome.Failed, "Timed out"));
        await env.NewJob().RunBatchAsync(CancellationToken.None);

        var page = await (await s.GetAsync("/gift-codes/me")).Content.ReadAsStringAsync();
        Assert.Contains($"data-me-player=\"{Gid}\"", page);
        Assert.Contains("data-me-code=\"KS1025\" data-me-status=\"queued\"", page);
        Assert.Contains("giftcode giftcode--claimed\" data-me-code=\"VIP777\" data-me-status=\"success\"", page);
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

        var now = await s.PostFormAsync("/gift-codes/me", "/gift-codes/me/redeem", new() { ["codeId"] = code.ToString() });
        Assert.Equal("/gift-codes/me?done=result-success", now.Headers.Location!.OriginalString);
        Assert.Contains(
            "data-me-notice=\"result-success\"",
            await (await s.GetAsync(now.Headers.Location.OriginalString)).Content.ReadAsStringAsync()
        );

        var remove = await s.PostFormAsync("/gift-codes/me", "/gift-codes/me/remove", new());
        Assert.Equal("/gift-codes/me?done=removed", remove.Headers.Location!.OriginalString);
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

        var page = await anonymous.GetAsync($"/gift-codes/me?id={Gid}");
        Assert.Equal(HttpStatusCode.Redirect, page.StatusCode);
        Assert.StartsWith("/signin?returnUrl=", page.Headers.Location!.OriginalString);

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

        var page = await (await s.GetAsync($"/gift-codes/me?id={Other}")).Content.ReadAsStringAsync();
        Assert.Contains("data-me-notice=\"not-yours\"", page);
        Assert.Contains($"data-me-player=\"{Gid}\"", page);
        Assert.DoesNotContain($"data-me-player=\"{Other}\"", page);

        // Posting someone else's ID acts on the player's own.
        await s.PostFormAsync("/gift-codes/me", "/gift-codes/me/redeem", new() { ["governorId"] = Other, ["codeId"] = code.ToString() });
        Assert.Equal("success", await env.StatusAsync(code, Gid));
        Assert.NotEqual("success", await env.StatusAsync(code, Other));
        await s.PostFormAsync("/gift-codes/me", "/gift-codes/me/remove", new() { ["governorId"] = Other });
        Assert.NotNull(await env.Players.GetAsync(Other));
        Assert.Null(await env.Players.GetAsync(Gid));
    }

    [Fact]
    public async Task Signed_in_without_a_linked_id_is_asked_to_link_one()
    {
        using var env = new RedeemEnv();
        var s = await UserSession.SignedInAsync(env.Site, Kingshot_Utils.Tests.Accounts.SignInFlowTests.Id("Google", "nolink"));

        var page = await (await s.GetAsync("/gift-codes/me")).Content.ReadAsStringAsync();
        Assert.Contains("data-me-needs-link", page);
        Assert.Contains("href=\"/account#acct-player\"", page);
        Assert.Equal("/gift-codes/me", (await s.PostFormAsync("/gift-codes/me", "/gift-codes/me/register", new())).Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task An_unknown_linked_id_is_explained()
    {
        using var env = new RedeemEnv();
        env.MightPulse.Player.Returns(Kingshot_Utils.MightPulse.MightPulseStatus.NotFound);
        var s = await env.PlayerAsync(Gid);

        var unknown = await s.PostFormAsync("/gift-codes/me", "/gift-codes/me/register", new());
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
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(dir!.FullName, "Kingshot-Utils.slnx")))
            dir = dir.Parent;
        await env.Db.ExecuteAsync(
            File.ReadAllText(Path.Combine(dir.FullName, "Kingshot-Utils", "Data", "Migrations", "0032_gift_redeem_reregister.sql"))
        );
        var self = (await env.Players.GetAsync(Gid))!;
        Assert.True(self.Paused);
        Assert.Equal(GiftRedeemService.PlayerPausedReregister, self.PausedReason);
        Assert.False((await env.Players.GetAsync("555666777"))!.Paused);

        // The account holding the ID turns it back on.
        var s = await env.PlayerAsync(Gid);
        var page = await (await s.GetAsync("/gift-codes/me")).Content.ReadAsStringAsync();
        Assert.Contains("data-me-reregister", page);
        Assert.Equal("/gift-codes/me?done=already", (await s.PostFormAsync("/gift-codes/me", "/gift-codes/me/register", new())).Headers.Location!.OriginalString);
        Assert.False((await env.Players.GetAsync(Gid))!.Paused);
    }

    [Fact]
    public async Task The_owner_opens_any_ids_page_from_admin()
    {
        using var env = new RedeemEnv();
        env.KnowPlayer(Gid);
        await env.Players.RegisterSelfAsync(Gid);
        var owner = await AdminSession.SignedInAsync(env.Site);

        var page = await (await owner.GetAsync($"/gift-codes/me?id={Gid}")).Content.ReadAsStringAsync();
        Assert.Contains($"data-me-player=\"{Gid}\"", page);
    }

    [Fact]
    public async Task Recaptcha_off_shows_no_widget_and_keeps_strict_csp()
    {
        using var env = new RedeemEnv();
        var s = await env.PlayerAsync(Gid);

        var res = await s.GetAsync("/gift-codes/me");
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

        var form = await s.GetAsync("/gift-codes/me");
        var html = await form.Content.ReadAsStringAsync();
        Assert.Contains("data-sitekey=\"site-key-1\"", html);
        Assert.Contains("<script src=\"https://www.google.com/recaptcha/api.js\" async defer></script>", html);
        Assert.Contains("https://www.google.com/recaptcha/", form.Headers.GetValues("Content-Security-Policy").Single());

        // No token: refused without calling Google.
        var none = await s.PostFormAsync("/gift-codes/me", "/gift-codes/me/register", new());
        Assert.Contains("data-me-notice=\"captcha\"", await none.Content.ReadAsStringAsync());
        Assert.Null(await env.Players.GetAsync(Gid));

        // Google says no.
        env.Web.On(Kingshot_Utils.Security.RecaptchaValidator.VerifyUrl, HttpStatusCode.OK, """{"success":false}""", "application/json");
        var rejected = await s.PostFormAsync("/gift-codes/me", "/gift-codes/me/register", new() { ["g-recaptcha-response"] = "tok" });
        Assert.Contains("data-me-notice=\"captcha\"", await rejected.Content.ReadAsStringAsync());

        // Google says yes; the secret travels in the POST body.
        env.Web.On(Kingshot_Utils.Security.RecaptchaValidator.VerifyUrl, HttpStatusCode.OK, """{"success":true}""", "application/json");
        var ok = await s.PostFormAsync("/gift-codes/me", "/gift-codes/me/register", new() { ["g-recaptcha-response"] = "tok" });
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

        var form = await s.GetAsync("/gift-codes/me");
        var html = await form.Content.ReadAsStringAsync();
        Assert.Contains("<script src=\"https://www.google.com/recaptcha/api.js?render=site-key-3\" async defer></script>", html);
        Assert.Contains("data-recaptcha-v3=\"site-key-3\"", html);
        Assert.Contains("data-recaptcha-action=\"register\"", html);
        Assert.DoesNotContain("class=\"g-recaptcha\"", html); // no checkbox: it would show "Invalid key type"
        Assert.Contains("https://www.google.com/recaptcha/", form.Headers.GetValues("Content-Security-Policy").Single());

        async Task<string> Post()
        {
            var r = await s.PostFormAsync("/gift-codes/me", "/gift-codes/me/register", new() { ["g-recaptcha-response"] = "tok" });
            return r.StatusCode == HttpStatusCode.Redirect ? "ok" : await r.Content.ReadAsStringAsync();
        }

        var verify = Kingshot_Utils.Security.RecaptchaValidator.VerifyUrl;
        env.Web.On(verify, HttpStatusCode.OK, """{"success":true}""", "application/json"); // a checkbox token: no score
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
                ["endpoint"] = defaults.GiftRedeemEndpoint,
                ["signingKey"] = defaults.GiftRedeemSigningKey,
                ["recaptchaEnabled"] = recaptcha ? "true" : "false",
                ["recaptchaSiteKey"] = recaptcha ? "site-key" : "",
                ["recaptchaSecret"] = secret,
                ["recaptchaMinScore"] = "0.5",
                ["recaptchaKind"] = "Score",
            };

        var noKeys = await owner.PostFormAsync("/admin/gift-redeem", "/admin/gift-redeem/settings", Form(true, ""));
        Assert.Equal(HttpStatusCode.BadRequest, noKeys.StatusCode);
        Assert.Contains("RecaptchaKeys", await noKeys.Content.ReadAsStringAsync());

        var ok = await owner.PostFormAsync("/admin/gift-redeem", "/admin/gift-redeem/settings", Form(true, "top-secret"));
        Assert.Equal("/admin/gift-redeem?done=saved", ok.Headers.Location!.OriginalString);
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
        Assert.Equal(RecaptchaKind.Score, s.RecaptchaKind);
        Assert.NotEqual("top-secret", s.RecaptchaSecretProtected);
        Assert.Equal("top-secret", env.Get<ISecretProtector>().Unprotect(SecretPurposes.RecaptchaSecret, s.RecaptchaSecretProtected!));

        // A blank secret keeps the stored one, and the page never shows it.
        await owner.PostFormAsync("/admin/gift-redeem", "/admin/gift-redeem/settings", Form(true, ""));
        Assert.Equal(
            "top-secret",
            env.Get<ISecretProtector>()
                .Unprotect(SecretPurposes.RecaptchaSecret, (await env.Get<ISiteSettingsService>().GetAsync()).RecaptchaSecretProtected!)
        );
        Assert.DoesNotContain("top-secret", await (await owner.GetAsync("/admin/gift-redeem")).Content.ReadAsStringAsync());
    }
}

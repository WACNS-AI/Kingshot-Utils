using System.Net;
using Kingshot_Utils.Features.GiftCodes;
using Kingshot_Utils.Features.GiftCodes.Redeem;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Admin;

namespace Kingshot_Utils.Tests.GiftCodes;

public class GiftCodeExpiryTests
{
    private const string Gid = "123456789";
    private const string Gid2 = "223456789";

    private static async Task<RedeemEnv> WithPlayersAsync(params string[] gids)
    {
        var env = new RedeemEnv();
        foreach (var gid in gids)
        {
            env.KnowPlayer(gid, kid: gid == Gid ? 1241 : 77);
            Assert.Equal(RegisterResult.Registered, (await env.Players.RegisterSelfAsync(gid)).Result);
        }

        return env;
    }

    private static GiftCodeExpiryCheck Check(RedeemEnv env) => env.Get<GiftCodeExpiryCheck>();

    private static GiftCodeExpiryJob Job(RedeemEnv env) => new(Check(env), env.Queue, env.Get<ISiteSettingsService>(), env.Clock);

    [Fact]
    public async Task A_dead_code_is_marked_expired_and_a_live_one_stays_listed_as_the_players_claim()
    {
        using var env = await WithPlayersAsync(Gid);
        var dead = await env.PublishAsync("KS1104");
        var live = await env.PublishAsync("VIP777");
        env.Game.Script.Enqueue(new RedeemAnswer(RedeemOutcome.CodeDead, "TIME ERROR."));
        env.Game.Script.Enqueue(new RedeemAnswer(RedeemOutcome.AlreadyRedeemed, "RECEIVED."));

        var run = await Check(env).RunAsync();

        Assert.Equal(new ExpiryCheckRun(2, 1, null), run);
        Assert.Equal([(Gid, 1241, "KS1104"), (Gid, 1241, "VIP777")], env.Game.Calls);
        var gone = (await env.Codes.GetAsync(dead))!;
        Assert.Equal(GiftCodeStatus.Expired, gone.Status);
        Assert.Equal(RedeemEnv.T0.UtcDateTime, gone.EndedUtc);
        Assert.Equal("CodeDead: TIME ERROR.", gone.ExpiryCheckNote);
        Assert.DoesNotContain(await env.Codes.ActiveAsync(), c => c.Id == dead);

        var kept = (await env.Codes.GetAsync(live))!;
        Assert.Equal(GiftCodeStatus.Active, kept.Status);
        Assert.Equal(RedeemEnv.T0.UtcDateTime, kept.ExpiryCheckedUtc);
        // The check player now has it: auto-redeem does not send it again.
        Assert.Equal("already", await env.StatusAsync(live, Gid));
    }

    [Fact]
    public async Task A_code_is_asked_again_only_after_the_interval_or_when_the_owner_asks()
    {
        using var env = await WithPlayersAsync(Gid);
        await env.Configure(s => s with { GiftCodeExpiryCheckHours = 6 });
        var code = await env.PublishAsync("VIP777");

        Assert.Equal(1, (await Check(env).RunAsync()).Checked);
        Assert.Equal("success", await env.StatusAsync(code, Gid));
        Assert.Equal(0, (await Check(env).RunAsync()).Checked);

        env.Clock.Advance(TimeSpan.FromHours(5));
        Assert.Equal(0, (await Check(env).RunAsync()).Checked);
        env.Clock.Advance(TimeSpan.FromHours(1));
        Assert.Equal(1, (await Check(env).RunAsync()).Checked);
        // A success stays a success when the next check hears "already claimed".
        Assert.Equal("success", await env.StatusAsync(code, Gid));

        Assert.Equal(1, await Check(env).RecheckAllAsync());
        Assert.Equal(1, (await Check(env).RunAsync()).Checked);
        Assert.Equal(3, env.Game.Calls.Count);
    }

    [Fact]
    public async Task One_run_asks_about_a_few_codes_never_asked_first()
    {
        using var env = await WithPlayersAsync(Gid);
        for (var i = 0; i < GiftCodeExpiryCheck.MaxPerRun + 2; i++)
            await env.PublishAsync($"CODE{i:00}");

        Assert.Equal(GiftCodeExpiryCheck.MaxPerRun, (await Check(env).RunAsync()).Checked);
        Assert.Equal(2, (await Check(env).RunAsync()).Checked);
        Assert.Equal(["CODE10", "CODE11"], env.Game.Calls.Skip(GiftCodeExpiryCheck.MaxPerRun).Select(c => c.Code));
    }

    [Fact]
    public async Task The_owner_chooses_the_check_player_and_blank_means_the_earliest_registered()
    {
        using var env = await WithPlayersAsync(Gid, Gid2);
        await env.PublishAsync("VIP777");
        var check = Check(env);

        Assert.Equal(new ExpiryCheckPlayer(Gid, 1241), await check.PlayerAsync(await env.Get<ISiteSettingsService>().GetAsync()));
        await env.Configure(s => s with { GiftCodeExpiryCheckPlayer = Gid2 });
        await check.RunAsync();
        Assert.Equal((Gid2, 77), (env.Game.Calls[0].Fid, env.Game.Calls[0].Kid));

        // An ID that is not registered is never used; the check waits.
        await env.Configure(s => s with { GiftCodeExpiryCheckPlayer = "999999999" });
        await check.RecheckAllAsync();
        Assert.Equal(GiftCodeExpiryCheck.StoppedNoPlayer, (await check.RunAsync()).StoppedBy);
        Assert.Single(env.Game.Calls);
    }

    [Fact]
    public async Task Without_a_registered_player_nothing_is_sent()
    {
        using var env = new RedeemEnv();
        await env.PublishAsync("VIP777");

        Assert.Equal(new ExpiryCheckRun(0, 0, GiftCodeExpiryCheck.StoppedNoPlayer), await Check(env).RunAsync());
        Assert.Empty(env.Game.Calls);
    }

    [Fact]
    public async Task A_rate_limit_is_not_an_answer_the_code_stays_due()
    {
        using var env = await WithPlayersAsync(Gid);
        var code = await env.PublishAsync("VIP777");
        env.Game.Script.Enqueue(new RedeemAnswer(RedeemOutcome.RateLimited, "TOO FREQUENT."));

        Assert.Equal(GiftCodeExpiryCheck.StoppedRateLimited, (await Check(env).RunAsync()).StoppedBy);
        var c = (await env.Codes.GetAsync(code))!;
        Assert.Equal((GiftCodeStatus.Active, (DateTime?)null), (c.Status, c.ExpiryCheckedUtc));
    }

    [Fact]
    public async Task A_refused_check_player_stops_the_run_without_ending_codes()
    {
        using var env = await WithPlayersAsync(Gid);
        await env.PublishAsync("VIP777");
        await env.PublishAsync("KS1104");
        env.Game.Default = new RedeemAnswer(RedeemOutcome.InvalidId, "ROLE NOT EXIST.");

        Assert.Equal(new ExpiryCheckRun(1, 0, GiftCodeExpiryCheck.StoppedPlayerRefused), await Check(env).RunAsync());
        Assert.Equal(2, (await env.Codes.ActiveAsync()).Count);
    }

    [Fact]
    public async Task The_job_runs_only_while_on_and_a_captcha_pauses_auto_redeem()
    {
        using var env = await WithPlayersAsync(Gid);
        await env.PublishAsync("VIP777");
        await env.PublishAsync("KS1104");

        await env.Configure(s => s with { GiftCodeExpiryCheckEnabled = false });
        Assert.Null(await Job(env).TickAsync(CancellationToken.None));
        Assert.Empty(env.Game.Calls);

        await env.Configure(s => s with { GiftCodeExpiryCheckEnabled = true });
        env.Game.Script.Enqueue(new RedeemAnswer(RedeemOutcome.NeedsManual, "CAPTCHA CHECK REQUIRED."));
        Assert.Equal(GiftCodeExpiryCheck.StoppedCaptcha, (await Job(env).TickAsync(CancellationToken.None))!.StoppedBy);
        Assert.True((await env.Queue.StateAsync()).IsPaused(env.Clock.GetUtcNow().UtcDateTime));

        // Paused: nothing more is sent until the owner resumes.
        Assert.Null(await Job(env).TickAsync(CancellationToken.None));
        Assert.Single(env.Game.Calls);
    }

    [Fact]
    public async Task A_pause_during_a_run_stops_the_next_request()
    {
        using var env = await WithPlayersAsync(Gid);
        for (var i = 0; i < 4; i++)
            await env.PublishAsync($"CODE{i:00}");
        // Auto-redeem meets a captcha (or the owner pauses) while the expiry run is on its first code.
        env.Game.OnCall = async () =>
        {
            env.Game.OnCall = null;
            await env.Queue.PauseAsync(GiftRedeemService.PauseCaptcha, null);
        };

        Assert.Equal(new ExpiryCheckRun(1, 0, GiftCodeExpiryCheck.StoppedPaused), await Check(env).RunAsync());
        Assert.Single(env.Game.Calls);

        // Still paused: a new run sends nothing.
        Assert.Equal(new ExpiryCheckRun(0, 0, GiftCodeExpiryCheck.StoppedPaused), await Check(env).RunAsync());
        Assert.Single(env.Game.Calls);
    }

    [Fact]
    public async Task Auto_redeem_skips_a_row_the_expiry_check_settled_after_its_batch_was_read()
    {
        using var env = await WithPlayersAsync(Gid);
        var code = await env.PublishAsync("VIP777");
        var stale = Assert.Single(await env.Queue.DueAsync(10)); // the worker's batch, read before the check ran

        await Check(env).RunAsync();
        Assert.Equal("success", await env.StatusAsync(code, Gid));

        env.Game.Default = new RedeemAnswer(RedeemOutcome.AlreadyRedeemed, "RECEIVED.");
        Assert.Null(await env.Queue.ProcessAsync(stale));
        Assert.Single(env.Game.Calls); // no duplicate request
        Assert.Equal("success", await env.StatusAsync(code, Gid)); // and the claim is not overwritten
    }

    [Fact]
    public async Task A_pause_during_an_auto_redeem_batch_stops_its_next_request()
    {
        using var env = await WithPlayersAsync(Gid);
        await env.PublishAsync("VIP777");
        var second = await env.PublishAsync("KS1104");
        // The expiry check meets a captcha while the auto-redeem batch is on its first row.
        env.Game.OnCall = async () =>
        {
            env.Game.OnCall = null;
            await env.Queue.PauseAsync(GiftRedeemService.PauseCaptcha, null);
        };

        await env.NewJob().RunBatchAsync(CancellationToken.None);

        Assert.Single(env.Game.Calls);
        Assert.Equal("queued", await env.StatusAsync(second, Gid));
    }

    [Fact]
    public async Task Owner_sets_the_expiry_check_and_asks_for_a_recheck()
    {
        using var env = await WithPlayersAsync(Gid);
        await env.PublishAsync("VIP777");
        var owner = await AdminSession.SignedInAsync(env.Site);

        var page = await (await owner.GetAsync("/admin/gift-codes")).Content.ReadAsStringAsync();
        Assert.Contains($"data-expiry-player=\"{Gid}\"", page);
        Assert.Contains("data-expiry-checked=\"no\"", page);

        var form = new Dictionary<string, string>
        {
            ["checkEnabled"] = "true",
            ["intervalMinutes"] = "60",
            ["newBadgeHours"] = "48",
            ["unavailableRetryHours"] = "24",
            ["fetchTimeoutSeconds"] = "20",
            ["redeemPageUrl"] = "https://ks-giftcode.centurygame.com/",
            ["expiryCheckEnabled"] = "true",
            ["expiryCheckHours"] = "12",
            ["expiryCheckPlayer"] = " 223 456 789 ",
        };
        Assert.Equal(
            "/admin/gift-codes?done=saved",
            (await owner.PostFormAsync("/admin/gift-codes", "/admin/gift-codes/settings", form)).Headers.Location!.OriginalString
        );
        var s = await env.Get<ISiteSettingsService>().GetAsync();
        Assert.Equal((true, 12, Gid2), (s.GiftCodeExpiryCheckEnabled, s.GiftCodeExpiryCheckHours, s.GiftCodeExpiryCheckPlayer));

        form["expiryCheckHours"] = "0";
        form["expiryCheckPlayer"] = "abc";
        var bad = await owner.PostFormAsync("/admin/gift-codes", "/admin/gift-codes/settings", form);
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Contains("data-admin-errors=\"ExpiryHours ExpiryPlayer\"", await bad.Content.ReadAsStringAsync());

        // Not registered as the chosen ID: the page says the check waits.
        page = await (await owner.GetAsync("/admin/gift-codes")).Content.ReadAsStringAsync();
        Assert.Contains("data-expiry-player=\"none\"", page);

        await Check(env).RunAsync();
        await env.Configure(x => x with { GiftCodeExpiryCheckPlayer = null });
        await Check(env).RunAsync();
        page = await (await owner.GetAsync("/admin/gift-codes")).Content.ReadAsStringAsync();
        Assert.Contains("data-expiry-checked=\"yes\"", page);

        var recheck = await owner.PostFormAsync("/admin/gift-codes", "/admin/gift-codes/codes/recheck-expiry", new());
        Assert.Equal("/admin/gift-codes?done=expiry-recheck#codes", recheck.Headers.Location!.OriginalString);
        Assert.Contains("data-expiry-checked=\"no\"", await (await owner.GetAsync("/admin/gift-codes")).Content.ReadAsStringAsync());
    }
}

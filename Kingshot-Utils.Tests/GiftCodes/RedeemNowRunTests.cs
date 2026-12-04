using System.Net;
using Kingshot_Utils.Features.GiftCodes.Redeem;
using Kingshot_Utils.Features.GiftCodes.Runs;
using Kingshot_Utils.Tests.Accounts;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;

namespace Kingshot_Utils.Tests.GiftCodes;

/// <summary>"Redeem now" on the gift page: it answers at once, a one-code run does the work, and the page ends on the same notices as before.</summary>
public class RedeemNowRunTests
{
    private const string Gid = "123456789";
    private const string Other = "987654321";

    private static async Task<RedeemEnv> RegisteredAsync(params string[] ids)
    {
        var env = new RedeemEnv();
        env.KnowPlayer(Gid);
        foreach (var id in ids.Length == 0 ? [Gid] : ids)
            await env.Players.RegisterSelfAsync(id);
        return env;
    }

    /// <summary>A site account holding the owner role (the role is read when signing in, so it signs in again after getting it).</summary>
    private static async Task<UserSession> OwnerAsync(RedeemEnv env)
    {
        var id = SignInFlowTests.Id("Google", "owner-acct", name: "Owner");
        var first = await UserSession.SignedInAsync(env.Site, id);
        await env.Db.ExecuteAsync(
            "INSERT IGNORE INTO user_roles (user_id, role_id) SELECT @userId, id FROM roles WHERE role_key = 'owner'",
            new { userId = first.UserId }
        );
        return await UserSession.SignedInAsync(env.Site, id);
    }

    private static Task<ClaimRun?> LatestAsync(RedeemEnv env, UserSession user) =>
        env.Get<ClaimRunStore>().LatestAsync(user.UserId!.Value, CancellationToken.None);

    private static async Task<ClaimRun> DoneAsync(RedeemEnv env, UserSession user)
    {
        Assert.True(await Eventually.UntilAsync(async () => (await LatestAsync(env, user)) is { Active: false }));
        return (await LatestAsync(env, user))!;
    }

    private static Task<HttpResponseMessage> RedeemAsync(UserSession user, long codeId, string? governorId = null) =>
        user.PostFormAsync(
            "/gift-codes/me",
            "/gift-codes/me/redeem",
            governorId is null
                ? new() { ["codeId"] = codeId.ToString() }
                : new() { ["codeId"] = codeId.ToString(), ["governorId"] = governorId }
        );

    private static async Task<string> BodyAsync(UserSession user, string url) =>
        WebUtility.HtmlDecode(await (await user.GetAsync(url)).Content.ReadAsStringAsync());

    private static (Task Entered, TaskCompletionSource Release) HoldFirstCall(RedeemEnv env)
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        env.Game.Hold = _ =>
        {
            entered.TrySetResult();
            return release.Task;
        };
        return (entered.Task, release);
    }

    [Fact]
    public async Task Redeem_now_answers_at_once_and_starts_a_one_code_run()
    {
        using var env = await RegisteredAsync();
        var code = await env.PublishAsync("VIP777");
        var s = await env.PlayerAsync(Gid);
        var (entered, release) = HoldFirstCall(env);

        try
        {
            var res = await RedeemAsync(s, code);

            // It answered while the redeemer is still held: the work is not on the request.
            Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
            var run = (await LatestAsync(env, s))!;
            Assert.True(run.Active);
            Assert.Equal($"/gift-codes/me?run={run.Id}", res.Headers.Location!.OriginalString);
            Assert.Equal((s.UserId, Gid), (run.UserId, run.GovernorId));
            Assert.Equal([("VIP777", (string?)null)], run.Codes.Select(c => (c.Code, c.Result)));
            await entered.WaitAsync(Eventually.Cap);

            var html = await BodyAsync(s, res.Headers.Location.OriginalString);
            Assert.Contains($"data-claim-run=\"{run.Id}\"", html);
            Assert.Contains("data-poll-seconds=\"2\"", html);
            Assert.Contains("<meta name=\"retry-after\" content=\"2\"", html);
            Assert.Contains("Claiming… 0 of 1", html);
            Assert.DoesNotContain("data-me-notice", html);
        }
        finally
        {
            release.TrySetResult();
        }

        Assert.Equal("done", (await DoneAsync(env, s)).Status);
        Assert.Equal("success", await env.StatusAsync(code, Gid));
    }

    [Fact]
    public async Task Without_scripts_the_page_refreshes_itself_only_while_a_run_is_active_and_is_never_cached()
    {
        using var env = await RegisteredAsync();
        var code = await env.PublishAsync("VIP777");
        var s = await env.PlayerAsync(Gid);
        await env.Configure(x => x with { ClaimPollSeconds = 1 }); // below the floor of 2 for a page refresh
        Assert.DoesNotContain("http-equiv=\"refresh\"", await BodyAsync(s, "/gift-codes/me"));
        var (entered, release) = HoldFirstCall(env);

        try
        {
            var res = await RedeemAsync(s, code);
            await entered.WaitAsync(Eventually.Cap);
            var active = await s.GetAsync(res.Headers.Location!.OriginalString);

            Assert.Contains("<noscript><meta http-equiv=\"refresh\" content=\"2\" /></noscript>", await active.Content.ReadAsStringAsync());
            Assert.Contains("no-store", active.Headers.CacheControl!.ToString());
        }
        finally
        {
            release.TrySetResult();
        }

        await DoneAsync(env, s);
        var finished = await s.GetAsync($"/gift-codes/me?run={(await LatestAsync(env, s))!.Id}");
        Assert.DoesNotContain("http-equiv=\"refresh\"", await finished.Content.ReadAsStringAsync());
        Assert.Contains("no-store", finished.Headers.CacheControl!.ToString());
    }

    [Theory]
    [InlineData(RedeemOutcome.Success, "result-success")]
    [InlineData(RedeemOutcome.AlreadyRedeemed, "result-already")]
    [InlineData(RedeemOutcome.InvalidId, "result-invalid")]
    [InlineData(RedeemOutcome.CodeDead, "result-dead")]
    [InlineData(RedeemOutcome.Rejected, "result-rejected")]
    [InlineData(RedeemOutcome.NeedsManual, "result-manual")]
    [InlineData(RedeemOutcome.RateLimited, "result-retry")]
    [InlineData(RedeemOutcome.Failed, "result-retry")]
    public async Task The_page_shows_the_outcome_when_the_run_is_done(RedeemOutcome outcome, string notice)
    {
        using var env = await RegisteredAsync();
        var code = await env.PublishAsync("VIP777");
        var s = await env.PlayerAsync(Gid);
        env.Game.Default = new RedeemAnswer(outcome, "x");

        var res = await RedeemAsync(s, code);
        await DoneAsync(env, s);

        var html = await BodyAsync(s, res.Headers.Location!.OriginalString);
        Assert.Contains($"data-me-notice=\"{notice}\"", html);
        Assert.DoesNotContain("data-claim-run", html);
        Assert.DoesNotContain("http-equiv=\"refresh\"", html);
    }

    [Fact]
    public async Task An_unregistered_id_ends_on_the_register_first_notice()
    {
        using var env = await RegisteredAsync(Other);
        var code = await env.PublishAsync("VIP777");
        var s = await env.PlayerAsync(Gid); // linked but never registered

        var res = await RedeemAsync(s, code);
        await DoneAsync(env, s);

        Assert.Contains("data-me-notice=\"not-registered\"", await BodyAsync(s, res.Headers.Location!.OriginalString));
        Assert.Empty(env.Game.Calls);
    }

    [Fact]
    public async Task A_paused_queue_ends_on_the_paused_notice()
    {
        using var env = await RegisteredAsync();
        var code = await env.PublishAsync("VIP777");
        var s = await env.PlayerAsync(Gid);
        await env.Queue.PauseAsync(GiftRedeemService.PauseOwner, null);

        var res = await RedeemAsync(s, code);
        await DoneAsync(env, s);

        Assert.Contains("data-me-notice=\"paused\"", await BodyAsync(s, res.Headers.Location!.OriginalString));
        Assert.Empty(env.Game.Calls);
    }

    [Fact]
    public async Task A_busy_queue_ends_on_the_postponed_notice()
    {
        using var env = await RegisteredAsync();
        var code = await env.PublishAsync("VIP777");
        var s = await env.PlayerAsync(Gid);
        var (entered, release) = HoldFirstCall(env);

        var background = env.NewJob().RunBatchAsync(CancellationToken.None); // the queue is busy with this player
        try
        {
            await entered.WaitAsync(Eventually.Cap);
            var res = await RedeemAsync(s, code);
            await DoneAsync(env, s);

            Assert.Contains("data-me-notice=\"postponed\"", await BodyAsync(s, res.Headers.Location!.OriginalString));
        }
        finally
        {
            release.TrySetResult();
            await background.WaitAsync(Eventually.Cap);
        }
    }

    [Fact]
    public async Task A_code_that_is_no_longer_active_starts_no_run()
    {
        using var env = await RegisteredAsync();
        var code = await env.PublishAsync("VIP777");
        await env.Codes.EndAsync(code);
        var s = await env.PlayerAsync(Gid);

        var res = await RedeemAsync(s, code);

        Assert.Equal("/gift-codes/me?done=code-not-active", res.Headers.Location!.OriginalString);
        Assert.Null(await LatestAsync(env, s));
        Assert.Contains("data-me-notice=\"code-not-active\"", await BodyAsync(s, res.Headers.Location.OriginalString));
    }

    [Fact]
    public async Task A_code_that_ends_while_the_run_waits_is_skipped_into_the_same_notice()
    {
        using var env = await RegisteredAsync();
        var code = await env.PublishAsync("VIP777");
        var s = await env.PlayerAsync(Gid);
        var run = await env.Get<ClaimRunStore>().TryStartAsync(s.UserId!.Value, Gid, [(code, "VIP777")], false, CancellationToken.None);
        await env.Codes.EndAsync(code);
        env.Get<ClaimRunWorker>().Enqueue(run!.Value);
        await DoneAsync(env, s);

        Assert.Contains("data-me-notice=\"code-not-active\"", await BodyAsync(s, $"/gift-codes/me?run={run}"));
    }

    [Fact]
    public async Task The_owner_acting_for_another_governor_gets_a_run_for_that_governor()
    {
        using var env = await RegisteredAsync(Gid, Other);
        var code = await env.PublishAsync("VIP777");
        var owner = await OwnerAsync(env);
        var (entered, release) = HoldFirstCall(env);

        try
        {
            var res = await RedeemAsync(owner, code, Other);

            var run = (await LatestAsync(env, owner))!;
            Assert.Equal((owner.UserId, Other), (run.UserId, run.GovernorId));
            Assert.Equal($"/gift-codes/me?id={Other}&run={run.Id}", res.Headers.Location!.OriginalString);
            await entered.WaitAsync(Eventually.Cap);
            Assert.Contains($"data-claim-run=\"{run.Id}\"", await BodyAsync(owner, res.Headers.Location.OriginalString));
        }
        finally
        {
            release.TrySetResult();
        }

        var done = await DoneAsync(env, owner);
        Assert.Equal("success", await env.StatusAsync(code, Other));
        Assert.Contains($"data-me-notice=\"result-success\"", await BodyAsync(owner, $"/gift-codes/me?id={Other}&run={done.Id}"));
        Assert.NotEqual("success", await env.StatusAsync(code, Gid));
    }

    [Fact]
    public async Task Pressing_while_a_run_is_active_starts_nothing_and_says_busy()
    {
        using var env = await RegisteredAsync();
        var code = await env.PublishAsync("VIP777");
        var s = await env.PlayerAsync(Gid);
        var (entered, release) = HoldFirstCall(env);

        try
        {
            await RedeemAsync(s, code);
            await entered.WaitAsync(Eventually.Cap);
            var first = (await LatestAsync(env, s))!;

            var second = await RedeemAsync(s, code);

            Assert.Equal("/gift-codes/me?done=busy", second.Headers.Location!.OriginalString);
            Assert.Equal(first.Id, (await LatestAsync(env, s))!.Id);
            Assert.Single(env.Game.Calls);
            Assert.Contains("data-me-notice=\"busy\"", await BodyAsync(s, second.Headers.Location.OriginalString));
        }
        finally
        {
            release.TrySetResult();
        }

        await DoneAsync(env, s);
    }

    [Fact]
    public async Task Someone_elses_run_and_unknown_runs_show_nothing()
    {
        using var env = await RegisteredAsync(Gid, Other);
        var code = await env.PublishAsync("VIP777");
        var mine = await env.PlayerAsync(Gid);
        var theirs = await env.PlayerAsync(Other, "other-player");
        await RedeemAsync(theirs, code);
        var run = await DoneAsync(env, theirs);

        foreach (var url in new[] { $"/gift-codes/me?run={run.Id}", "/gift-codes/me?run=999999999", "/gift-codes/me?run=abc", "/gift-codes/me?run=-1" })
        {
            var html = await BodyAsync(mine, url);
            Assert.DoesNotContain("data-me-notice=\"result-", html);
            Assert.DoesNotContain("data-claim-run", html);
            Assert.Contains($"data-me-player=\"{Gid}\"", html);
        }
    }

    [Fact]
    public async Task A_run_for_another_governor_is_not_shown_on_this_ones_page()
    {
        using var env = await RegisteredAsync(Gid, Other);
        var code = await env.PublishAsync("VIP777");
        var owner = await OwnerAsync(env);
        await RedeemAsync(owner, code, Other);
        var run = await DoneAsync(env, owner);

        var html = await BodyAsync(owner, $"/gift-codes/me?id={Gid}&run={run.Id}");

        Assert.DoesNotContain("data-me-notice=\"result-", html);
    }

    [Fact]
    public async Task Checks_before_the_run_are_unchanged()
    {
        using var env = await RegisteredAsync();
        var code = await env.PublishAsync("VIP777");
        var anonymous = new UserSession(env.Site);

        var signedOut = await anonymous.PostFormAsync("/privacy/remove-player", "/gift-codes/me/redeem", new() { ["codeId"] = code.ToString() });
        Assert.StartsWith("/signin?returnUrl=", signedOut.Headers.Location!.OriginalString);

        var noLink = await UserSession.SignedInAsync(env.Site, SignInFlowTests.Id("Google", "nolink"));
        var res = await RedeemAsync(noLink, code);
        Assert.Equal("/gift-codes/me", res.Headers.Location!.OriginalString);

        Assert.Equal(0, await env.Db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM claim_runs"));
        Assert.Empty(env.Game.Calls);
    }

    [Fact]
    public async Task The_owner_with_only_the_admin_cookie_still_redeems_inline()
    {
        using var env = await RegisteredAsync();
        var code = await env.PublishAsync("VIP777");
        var admin = await AdminSession.SignedInAsync(env.Site);

        var res = await admin.PostFormAsync("/gift-codes/me", "/gift-codes/me/redeem", new() { ["governorId"] = Gid, ["codeId"] = code.ToString() });

        // Done on the request, with the notice of old; no run is written.
        Assert.Equal($"/gift-codes/me?id={Gid}&done=result-success", res.Headers.Location!.OriginalString);
        Assert.Equal("success", await env.StatusAsync(code, Gid));
        Assert.Equal(0, await env.Db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM claim_runs"));
    }

    [Fact]
    public async Task The_owner_with_only_the_admin_cookie_gets_the_early_stop_notices_inline()
    {
        using var env = await RegisteredAsync();
        var code = await env.PublishAsync("VIP777");
        var admin = await AdminSession.SignedInAsync(env.Site);
        await env.Queue.PauseAsync(GiftRedeemService.PauseOwner, null);

        var res = await admin.PostFormAsync("/gift-codes/me", "/gift-codes/me/redeem", new() { ["governorId"] = Gid, ["codeId"] = code.ToString() });

        Assert.Equal($"/gift-codes/me?id={Gid}&done=paused", res.Headers.Location!.OriginalString);
        Assert.Empty(env.Game.Calls);
        Assert.Equal(0, await env.Db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM claim_runs"));
    }
}

using System.Net;
using System.Text.Json;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.Home;
using Kingshot_Utils.Features.GiftCodes;
using Kingshot_Utils.Features.GiftCodes.Redeem;
using Kingshot_Utils.Features.GiftCodes.Runs;
using Kingshot_Utils.Tests.Accounts;
using Kingshot_Utils.Tests.Features;
using Kingshot_Utils.Tests.GiftCodes;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Home;

/// <summary>"Claim all" on Home: it answers at once, a stored run does the work, and the card and status endpoint follow it.</summary>
public class HomeClaimRunTests
{
    private const string Gid = "123456789";

    private static async Task<RedeemEnv> ReadyAsync()
    {
        var env = await HomeClaimTests.RegisteredAsync();
        await env.Configure(s => s with { HomeKingdomId = 1241 });
        return env;
    }

    private static HomeClaimService Service(RedeemEnv env) =>
        env.Site.Services.CreateScope().ServiceProvider.GetRequiredService<HomeClaimService>();

    private static Task<ClaimRun?> LatestAsync(RedeemEnv env, UserSession user) =>
        env.Get<ClaimRunStore>().LatestAsync(user.UserId!.Value, CancellationToken.None);

    private static async Task<string> PageAsync(UserSession user, string url = "/") =>
        WebUtility.HtmlDecode(await (await user.GetAsync(url)).Content.ReadAsStringAsync());

    /// <summary>The node that held the stored runs is gone: their lease passes and recovery marks them interrupted.</summary>
    private static async Task ExpireAsync(RedeemEnv env, ClaimRunStore store)
    {
        env.Clock.Advance(ClaimRunStore.LeaseFor + TimeSpan.FromSeconds(1));
        await store.InterruptExpiredAsync(CancellationToken.None);
    }

    private static async Task<ClaimRun> DoneAsync(RedeemEnv env, UserSession user)
    {
        Assert.True(await Eventually.UntilAsync(async () => (await LatestAsync(env, user)) is { Active: false }));
        return (await LatestAsync(env, user))!;
    }

    /// <summary>Holds the call number <paramref name="nth"/> (and every one after it) until released; the first task says it arrived.</summary>
    private static (Task Entered, TaskCompletionSource Release) HoldFrom(RedeemEnv env, int nth)
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        env.Game.Hold = _ =>
        {
            if (env.Game.Calls.Count < nth)
                return Task.CompletedTask;
            entered.TrySetResult();
            return release.Task;
        };
        return (entered.Task, release);
    }

    [Fact]
    public async Task Claim_all_answers_at_once_and_starts_a_run()
    {
        using var env = await ReadyAsync();
        await env.PublishAsync("AAA111");
        var claimant = await HomeClaimTests.ApprovedClaimantAsync(env);
        var (entered, release) = HoldFrom(env, 1);

        try
        {
            var res = await claimant.PostFormAsync("/", "/home/claim");

            // It answered while the redeemer is still held: the work is not on the request.
            Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
            Assert.Equal("/#gift-card", res.Headers.Location!.OriginalString);
            Assert.Contains((await LatestAsync(env, claimant))!.Status, new[] { "queued", "running" });
            await entered.WaitAsync(Eventually.Cap);
            Assert.False(env.Game.Calls.Count == 0);
        }
        finally
        {
            release.TrySetResult();
        }

        Assert.Equal("done", (await DoneAsync(env, claimant)).Status);
    }

    [Fact]
    public async Task The_card_shows_progress_while_the_run_is_active()
    {
        using var env = await ReadyAsync();
        await env.PublishAsync("AAA111");
        await env.PublishAsync("BBB222");
        var claimant = await HomeClaimTests.ApprovedClaimantAsync(env);
        var (entered, release) = HoldFrom(env, 2); // the first code is done, the second is in flight

        try
        {
            await claimant.PostFormAsync("/", "/home/claim");
            await entered.WaitAsync(Eventually.Cap);
            var run = (await LatestAsync(env, claimant))!;
            var html = await PageAsync(claimant);

            Assert.Contains("Claiming… 1 of 2", html);
            Assert.Matches("role=\"status\"[^>]*data-claim-progress", html);
            Assert.Contains($"data-claim-run=\"{run.Id}\"", html);
            Assert.Contains("data-claim-status=\"running\"", html);
            Assert.Contains("data-poll-seconds=\"2\"", html);
            Assert.Contains("<meta name=\"retry-after\" content=\"2\"", html);
            Assert.DoesNotContain("action=\"/home/claim\"", html); // no second button while it runs
        }
        finally
        {
            release.TrySetResult();
        }
    }

    [Fact]
    public async Task Without_scripts_the_page_refreshes_itself_only_while_a_run_is_active_and_is_never_cached()
    {
        using var env = await ReadyAsync();
        await env.PublishAsync("AAA111");
        var claimant = await HomeClaimTests.ApprovedClaimantAsync(env);
        await env.Configure(s => s with { ClaimPollSeconds = 1 }); // below the floor of 2 for a page refresh
        var before = await claimant.GetAsync("/");
        Assert.DoesNotContain("http-equiv=\"refresh\"", await before.Content.ReadAsStringAsync());
        var (entered, release) = HoldFrom(env, 1);

        try
        {
            await claimant.PostFormAsync("/", "/home/claim");
            await entered.WaitAsync(Eventually.Cap);
            var active = await claimant.GetAsync("/");
            var html = await active.Content.ReadAsStringAsync();

            Assert.Contains("<noscript><meta http-equiv=\"refresh\" content=\"2\" /></noscript>", html);
            Assert.Contains("no-store", active.Headers.CacheControl!.ToString());
        }
        finally
        {
            release.TrySetResult();
        }

        await DoneAsync(env, claimant);
        var finished = await claimant.GetAsync("/");
        Assert.DoesNotContain("http-equiv=\"refresh\"", await finished.Content.ReadAsStringAsync());
        Assert.Contains("no-store", finished.Headers.CacheControl!.ToString()); // the result shown for a while is not cached either
    }

    [Fact]
    public async Task The_poll_interval_comes_from_the_setting()
    {
        using var env = await ReadyAsync();
        await env.PublishAsync("AAA111");
        var claimant = await HomeClaimTests.ApprovedClaimantAsync(env);
        await env.Configure(s => s with { ClaimPollSeconds = 7 });
        var (entered, release) = HoldFrom(env, 1);

        try
        {
            await claimant.PostFormAsync("/", "/home/claim");
            await entered.WaitAsync(Eventually.Cap);
            var html = await PageAsync(claimant);

            Assert.Contains("data-poll-seconds=\"7\"", html);
            Assert.Contains("<meta name=\"retry-after\" content=\"7\"", html);
        }
        finally
        {
            release.TrySetResult();
        }
    }

    [Fact]
    public async Task The_card_shows_todays_result_when_the_run_is_done()
    {
        using var env = await ReadyAsync();
        await env.PublishAsync("AAA111");
        await env.PublishAsync("BBB222");
        await env.PublishAsync("CCC333");
        var claimant = await HomeClaimTests.ApprovedClaimantAsync(env);
        env.Game.Script.Enqueue(new RedeemAnswer(RedeemOutcome.Success, "SUCCESS"));
        env.Game.Script.Enqueue(new RedeemAnswer(RedeemOutcome.AlreadyRedeemed, "ALREADY"));
        env.Game.Script.Enqueue(new RedeemAnswer(RedeemOutcome.CodeDead, "EXPIRED"));

        await claimant.PostFormAsync("/", "/home/claim");
        var run = await DoneAsync(env, claimant);
        var html = await PageAsync(claimant);

        Assert.Equal(new ClaimAllResult(1, 1, 1, ClaimStop.None), run.Totals);
        Assert.Contains("Redeemed 1, already had 1.", html);
        Assert.Contains("1 need attention.", html);
        Assert.Contains("data-claim-status=\"done\"", html);
        Assert.DoesNotContain("data-claim-progress", html);
        Assert.DoesNotContain("name=\"retry-after\" content=\"2\"", html);
    }

    [Fact]
    public async Task A_paused_run_shows_its_stop_reason()
    {
        using var env = await ReadyAsync();
        await env.PublishAsync("AAA111");
        await env.PublishAsync("BBB222");
        var claimant = await HomeClaimTests.ApprovedClaimantAsync(env);
        env.Game.OnCall = () => env.Queue.PauseAsync(GiftRedeemService.PauseOwner, null);

        await claimant.PostFormAsync("/", "/home/claim");
        var run = await DoneAsync(env, claimant);
        var html = await PageAsync(claimant);

        Assert.Equal(ClaimStop.Paused, run.Stop);
        Assert.Contains("Redeeming is paused right now. Try again later.", html);
    }

    [Fact]
    public async Task A_postponed_run_shows_its_stop_reason()
    {
        using var env = await ReadyAsync();
        await env.PublishAsync("AAA111");
        await env.PublishAsync("BBB222");
        var claimant = await HomeClaimTests.ApprovedClaimantAsync(env);
        env.Game.OnCall = async () =>
        {
            if (env.Game.Calls.Count == 1)
                await env.Players.SetPausedAsync(Gid, true);
        };

        await claimant.PostFormAsync("/", "/home/claim");
        await DoneAsync(env, claimant);

        Assert.Contains("The game asked us to slow down.", await PageAsync(claimant));
    }

    [Fact]
    public async Task The_finished_result_is_shown_for_ten_minutes_only()
    {
        using var env = await ReadyAsync();
        await env.PublishAsync("AAA111");
        var claimant = await HomeClaimTests.ApprovedClaimantAsync(env);
        await claimant.PostFormAsync("/", "/home/claim");
        await DoneAsync(env, claimant);
        Assert.Contains("Redeemed 1, already had 0.", await PageAsync(claimant));

        env.Clock.Advance(TimeSpan.FromMinutes(10) + TimeSpan.FromSeconds(1)); // the default window

        Assert.DoesNotContain("Redeemed 1, already had 0.", await PageAsync(claimant));
    }

    [Fact]
    public async Task The_result_window_comes_from_the_setting()
    {
        using var env = await ReadyAsync();
        await env.PublishAsync("AAA111");
        var claimant = await HomeClaimTests.ApprovedClaimantAsync(env);
        await env.Configure(s => s with { ClaimResultShownMinutes = 30 });
        await claimant.PostFormAsync("/", "/home/claim");
        await DoneAsync(env, claimant);

        env.Clock.Advance(TimeSpan.FromMinutes(25));
        Assert.Contains("Redeemed 1, already had 0.", await PageAsync(claimant));

        env.Clock.Advance(TimeSpan.FromMinutes(6));
        Assert.DoesNotContain("Redeemed 1, already had 0.", await PageAsync(claimant));
    }

    [Fact]
    public async Task Nothing_to_claim_comes_back_with_its_message()
    {
        using var env = await ReadyAsync();
        var claimant = await HomeClaimTests.ApprovedClaimantAsync(env);

        var res = await claimant.PostFormAsync("/", "/home/claim");
        var html = await PageAsync(claimant, res.Headers.Location!.OriginalString);

        Assert.Equal("/?claim=none#gift-card", res.Headers.Location!.OriginalString);
        Assert.Matches("role=\"status\"[^>]*>[\\s\\S]*?Redeemed 0, already had 0\\.", html);
        Assert.Contains("Nothing to claim right now.", html);
        Assert.DoesNotContain("Nothing to claim right now.", await PageAsync(claimant)); // the plain card has no message
    }

    [Fact]
    public async Task Not_eligible_comes_back_with_its_message()
    {
        using var env = await ReadyAsync();
        await env.PublishAsync("AAA111");
        var linked = await env.PlayerAsync(Gid, "linked");

        var res = await linked.PostFormAsync("/", "/home/claim");
        var html = await PageAsync(linked, res.Headers.Location!.OriginalString);

        Assert.Equal("/?claim=not-eligible#gift-card", res.Headers.Location!.OriginalString);
        Assert.Contains("Claiming from Home is not available for your account.", html);
        Assert.Empty(env.Game.Calls);
    }

    [Theory]
    [InlineData("bogus")]
    [InlineData("NONE")]
    [InlineData("<b>x</b>")]
    [InlineData("")]
    public async Task An_unknown_flag_renders_nothing_extra(string flag)
    {
        using var env = await ReadyAsync();
        var claimant = await HomeClaimTests.ApprovedClaimantAsync(env);

        var html = await PageAsync(claimant, "/?claim=" + Uri.EscapeDataString(flag));

        Assert.DoesNotContain("Nothing to claim right now.", html);
        Assert.DoesNotContain("not available for your account", html);
        Assert.DoesNotContain("kc-claim-result", html);
    }

    [Fact]
    public async Task The_flag_is_ignored_while_a_run_is_active_or_its_result_is_shown()
    {
        using var env = await ReadyAsync();
        await env.PublishAsync("AAA111");
        var claimant = await HomeClaimTests.ApprovedClaimantAsync(env);
        var (entered, release) = HoldFrom(env, 1);

        try
        {
            await claimant.PostFormAsync("/", "/home/claim");
            await entered.WaitAsync(Eventually.Cap);
            var active = await PageAsync(claimant, "/?claim=not-eligible");

            Assert.Contains("Claiming…", active);
            Assert.DoesNotContain("not available for your account", active);
        }
        finally
        {
            release.TrySetResult();
        }

        await DoneAsync(env, claimant);
        var finished = await PageAsync(claimant, "/?claim=none");
        Assert.Contains("Redeemed 1, already had 0.", finished);
        Assert.DoesNotContain("Nothing to claim right now.", finished);
    }

    [Fact]
    public async Task A_second_press_while_running_starts_nothing()
    {
        using var env = await ReadyAsync();
        await env.PublishAsync("AAA111");
        await env.PublishAsync("BBB222");
        var claimant = await HomeClaimTests.ApprovedClaimantAsync(env);
        var (entered, release) = HoldFrom(env, 1);

        try
        {
            await claimant.PostFormAsync("/", "/home/claim");
            await entered.WaitAsync(Eventually.Cap);
            var first = (await LatestAsync(env, claimant))!;

            var second = await claimant.PostFormAsync("/", "/home/claim");
            var service = await Service(env).StartAsync(claimant.UserId, default);

            Assert.Equal(HttpStatusCode.Redirect, second.StatusCode);
            Assert.Equal(new ClaimStart(first.Id, ClaimStop.Busy), service);
            Assert.Equal(first.Id, (await LatestAsync(env, claimant))!.Id); // still the one run
            Assert.Contains("Claiming…", await PageAsync(claimant));
        }
        finally
        {
            release.TrySetResult();
        }

        await DoneAsync(env, claimant);
        Assert.Equal(2, env.Game.Calls.Count); // each code once
    }

    [Fact]
    public async Task Cap_reached_is_reported()
    {
        using var env = await ReadyAsync();
        for (var i = 1; i <= 5; i++)
            await env.PublishAsync($"CODE{i:D2}");
        var claimant = await HomeClaimTests.ApprovedClaimantAsync(env);
        await env.Configure(s => s with { HomeClaimMaxCodes = 2 });

        await claimant.PostFormAsync("/", "/home/claim");
        var run = await DoneAsync(env, claimant);
        var html = await PageAsync(claimant);

        Assert.Equal(new ClaimAllResult(2, 0, 0, ClaimStop.CapReached), run.Totals);
        Assert.Equal(2, env.Game.Calls.Count);
        Assert.Contains("Stopped after 2 codes. Claim again for the rest.", html);
    }

    [Fact]
    public async Task An_interrupted_run_says_so_and_can_be_started_again()
    {
        using var env = await ReadyAsync();
        await env.PublishAsync("AAA111");
        var claimant = await HomeClaimTests.ApprovedClaimantAsync(env);
        var store = env.Get<ClaimRunStore>();
        var code = (await env.Get<GiftCodeStore>().ActiveUnredeemedAsync(Gid, 5)).Single();
        var left = (await store.TryStartAsync(claimant.UserId!.Value, Gid, [(code.Id, code.Code)], false, CancellationToken.None))!.Value;
        await ExpireAsync(env, store);

        var html = await PageAsync(claimant);
        Assert.Contains("The claim was interrupted. Start it again to finish.", html);
        Assert.Contains("action=\"/home/claim\"", html);

        await claimant.PostFormAsync("/", "/home/claim");
        Assert.True(await Eventually.UntilAsync(async () => (await LatestAsync(env, claimant))!.Id != left));
        var again = await DoneAsync(env, claimant);

        Assert.Equal("done", again.Status);
        Assert.Single(env.Game.Calls);
    }

    [Fact]
    public async Task A_capped_run_that_is_interrupted_says_interrupted_and_not_the_cap()
    {
        using var env = await ReadyAsync();
        await env.PublishAsync("AAA111");
        var claimant = await HomeClaimTests.ApprovedClaimantAsync(env);
        var store = env.Get<ClaimRunStore>();
        var code = (await env.Get<GiftCodeStore>().ActiveUnredeemedAsync(Gid, 5)).Single();
        await store.TryStartAsync(claimant.UserId!.Value, Gid, [(code.Id, code.Code)], capped: true, CancellationToken.None);
        await ExpireAsync(env, store);

        var html = await PageAsync(claimant);

        Assert.Contains("The claim was interrupted. Start it again to finish.", html);
        Assert.DoesNotContain("Stopped after", html);
        Assert.Equal(ClaimStop.None, (await LatestAsync(env, claimant))!.Totals.Stop);
    }

    [Fact]
    public async Task Status_is_only_for_the_runs_owner()
    {
        using var env = await ReadyAsync();
        await env.PublishAsync("AAA111");
        var claimant = await HomeClaimTests.ApprovedClaimantAsync(env);
        await claimant.PostFormAsync("/", "/home/claim");
        var run = await DoneAsync(env, claimant);
        var other = await UserSession.SignedInAsync(env.Site, SignInFlowTests.Id("Google", "other", name: "Other"));
        var anonymous = new UserSession(env.Site);

        var mine = await claimant.GetAsync($"/claims/run/{run.Id}");
        var theirs = await other.GetAsync($"/claims/run/{run.Id}");
        var unknown = await other.GetAsync($"/claims/run/{run.Id + 1000}");
        var signedOut = await anonymous.GetAsync($"/claims/run/{run.Id}");

        Assert.Equal(HttpStatusCode.OK, mine.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, theirs.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode); // no different from someone else's
        Assert.Equal(HttpStatusCode.Unauthorized, signedOut.StatusCode);
        Assert.Contains("no-store", mine.Headers.CacheControl!.ToString());
    }

    [Fact]
    public async Task Status_reports_per_code_results()
    {
        using var env = await ReadyAsync();
        await env.PublishAsync("AAA111");
        await env.PublishAsync("BBB222");
        var claimant = await HomeClaimTests.ApprovedClaimantAsync(env);
        env.Game.Script.Enqueue(new RedeemAnswer(RedeemOutcome.Success, "SUCCESS"));
        env.Game.Script.Enqueue(new RedeemAnswer(RedeemOutcome.AlreadyRedeemed, "ALREADY"));
        await claimant.PostFormAsync("/", "/home/claim");
        var run = await DoneAsync(env, claimant);

        var res = await claimant.GetAsync($"/claims/run/{run.Id}");
        using var json = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        var root = json.RootElement;

        Assert.Equal("done", root.GetProperty("status").GetString());
        Assert.Equal("None", root.GetProperty("stop").GetString());
        Assert.Equal(1, root.GetProperty("redeemed").GetInt32());
        Assert.Equal(1, root.GetProperty("already").GetInt32());
        Assert.Equal(0, root.GetProperty("attention").GetInt32());
        var codes = root.GetProperty("codes").EnumerateArray().ToList();
        Assert.Equal(["Success", "AlreadyRedeemed"], codes.Select(c => c.GetProperty("result").GetString()));
        Assert.Equal(run.Codes.Select(c => c.Code), codes.Select(c => c.GetProperty("code").GetString()));
    }

    [Fact]
    public async Task Status_shows_a_waiting_code_as_null()
    {
        using var env = await ReadyAsync();
        await env.PublishAsync("AAA111");
        await env.PublishAsync("BBB222");
        var claimant = await HomeClaimTests.ApprovedClaimantAsync(env);
        var (entered, release) = HoldFrom(env, 2);

        try
        {
            await claimant.PostFormAsync("/", "/home/claim");
            await entered.WaitAsync(Eventually.Cap);
            var run = (await LatestAsync(env, claimant))!;

            using var json = JsonDocument.Parse(await (await claimant.GetAsync($"/claims/run/{run.Id}")).Content.ReadAsStringAsync());

            Assert.Equal("running", json.RootElement.GetProperty("status").GetString());
            var results = json.RootElement.GetProperty("codes").EnumerateArray().Select(c => c.GetProperty("result").GetString()).ToList();
            Assert.Equal(["Success", null], results);
        }
        finally
        {
            release.TrySetResult();
        }
    }

    [Theory]
    [InlineData(ClaimCase.SignedOut)]
    [InlineData(ClaimCase.NoGovernor)]
    [InlineData(ClaimCase.NotApproved)]
    [InlineData(ClaimCase.NotRegistered)]
    [InlineData(ClaimCase.PlayerPaused)]
    public async Task Not_eligible_cases_start_no_run(ClaimCase which)
    {
        using var env = new RedeemEnv();
        env.KnowPlayer(Gid);
        await env.PublishAsync("AAA111");
        long? userId = null;
        switch (which)
        {
            case ClaimCase.NoGovernor:
                userId = (await UserSession.SignedInAsync(env.Site, SignInFlowTests.Id("Google", "bare", name: "Bare"))).UserId;
                break;
            case ClaimCase.NotApproved:
                userId = (await env.PlayerAsync(Gid, "linked")).UserId; // linked by their own sign-in, no approved claim
                break;
            case ClaimCase.NotRegistered:
                userId = (await HomeClaimTests.ApprovedClaimantAsync(env)).UserId;
                break;
            case ClaimCase.PlayerPaused:
                userId = (await HomeClaimTests.ApprovedClaimantAsync(env)).UserId;
                Assert.Equal(RegisterResult.Registered, (await env.Players.RegisterSelfAsync(Gid)).Result);
                await env.Players.SetPausedAsync(Gid, true);
                break;
        }

        var start = await Service(env).StartAsync(userId, default);

        Assert.Equal(new ClaimStart(null, ClaimStop.NotEligible), start);
        Assert.Empty(env.Game.Calls);
        if (userId is { } id)
            Assert.Null(await env.Get<ClaimRunStore>().LatestAsync(id, CancellationToken.None));
    }

    [Fact]
    public async Task Nothing_due_starts_no_run()
    {
        using var env = await ReadyAsync();
        var claimant = await HomeClaimTests.ApprovedClaimantAsync(env);

        var start = await Service(env).StartAsync(claimant.UserId, default);

        Assert.Equal(new ClaimStart(null, ClaimStop.None), start);
        Assert.Null(await LatestAsync(env, claimant));
    }
}

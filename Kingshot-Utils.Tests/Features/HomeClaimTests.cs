using System.Net;
using Kingshot_Utils.Access;
using Kingshot_Utils.Accounts;
using Kingshot_Utils.Features.Home;
using Kingshot_Utils.GiftCodes;
using Kingshot_Utils.GiftCodes.Redeem;
using Kingshot_Utils.Tests.Accounts;
using Kingshot_Utils.Tests.GiftCodes;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Features;

public class HomeClaimTests
{
    private const string Gid = "123456789";
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, .. new byte[64]];
    private static readonly string[] InOrder = ["AAA111", "BBB222", "CCC333"];

    /// <summary>A site where <see cref="Gid"/> is registered for auto-redeem (no one is linked yet).</summary>
    private static async Task<RedeemEnv> RegisteredAsync()
    {
        var env = new RedeemEnv();
        env.KnowPlayer(Gid);
        Assert.Equal(RegisterResult.Registered, (await env.Players.RegisterSelfAsync(Gid)).Result);
        return env;
    }

    /// <summary>
    /// A signed-in claimant who got <see cref="Gid"/> through an approved claim: the holder gives it up, so the
    /// claimant's account is linked to it.
    /// </summary>
    private static async Task<UserSession> ApprovedClaimantAsync(RedeemEnv env, UserSession? holder = null)
    {
        holder ??= await env.PlayerAsync(Gid, "holder");
        var claimant = await UserSession.SignedInAsync(env.Site, SignInFlowTests.Id("Google", "claimant", name: "Claimant"));
        var claims = env.Get<GovernorClaimStore>();
        var claim = await claims.CreateAsync(Gid, claimant.UserId!.Value, holder.UserId!.Value, null, Png, "image/png");
        Assert.Equal(ClaimDecisionResult.Done, await claims.ApproveAsync(claim.Id, null));
        return claimant;
    }

    /// <summary>The service as a request sees it (it is scoped, so it needs a scope of its own).</summary>
    private static HomeClaimService Claim(RedeemEnv env) =>
        env.Site.Services.CreateScope().ServiceProvider.GetRequiredService<HomeClaimService>();

    [Fact]
    public async Task Eligibility_by_case()
    {
        using var env = new RedeemEnv();
        env.KnowPlayer(Gid);
        var service = Claim(env);

        Assert.Equal(new ClaimEligibility(ClaimCase.SignedOut, null), await service.EligibilityAsync(null, default));

        var bare = await UserSession.SignedInAsync(env.Site, SignInFlowTests.Id("Google", "bare", name: "Bare"));
        Assert.Equal(new ClaimEligibility(ClaimCase.NoGovernor, null), await service.EligibilityAsync(bare.UserId, default));

        // Linked by the owner's own sign-in, but no approved claim: the ID is not theirs to claim with.
        var holder = await env.PlayerAsync(Gid, "holder");
        Assert.Equal(new ClaimEligibility(ClaimCase.NotApproved, Gid), await service.EligibilityAsync(holder.UserId, default));

        // Approved through a claim (the holder gives it up), but not registered for auto-redeem yet.
        var claimant = await ApprovedClaimantAsync(env, holder);
        Assert.Equal(new ClaimEligibility(ClaimCase.NotRegistered, Gid), await service.EligibilityAsync(claimant.UserId, default));

        // Approved and registered: ready.
        Assert.Equal(RegisterResult.Registered, (await env.Players.RegisterSelfAsync(Gid)).Result);
        Assert.Equal(new ClaimEligibility(ClaimCase.Ready, Gid), await service.EligibilityAsync(claimant.UserId, default));

        // Registered and approved, but paused by the owner.
        await env.Players.SetPausedAsync(Gid, true);
        Assert.Equal(new ClaimEligibility(ClaimCase.PlayerPaused, Gid), await service.EligibilityAsync(claimant.UserId, default));
    }

    [Fact]
    public async Task ClaimAll_redeems_every_unredeemed_active_code_in_order()
    {
        using var env = await RegisteredAsync();
        var a = await env.PublishAsync("AAA111");
        var b = await env.PublishAsync("BBB222");
        var c = await env.PublishAsync("CCC333");
        var claimant = await ApprovedClaimantAsync(env);
        env.Game.Script.Enqueue(new RedeemAnswer(RedeemOutcome.Success, "SUCCESS"));
        env.Game.Script.Enqueue(new RedeemAnswer(RedeemOutcome.AlreadyRedeemed, "ALREADY"));
        env.Game.Script.Enqueue(new RedeemAnswer(RedeemOutcome.Success, "SUCCESS"));

        var result = await Claim(env).ClaimAllAsync(claimant.UserId, default);

        Assert.Equal(new ClaimAllResult(2, 1, 0, ClaimStop.None), result);
        Assert.Equal(InOrder, env.Game.Calls.Select(x => x.Code).ToArray());
        Assert.Equal("success", await env.StatusAsync(a, Gid));
        Assert.Equal("already", await env.StatusAsync(b, Gid));
        Assert.Equal("success", await env.StatusAsync(c, Gid));
    }

    [Fact]
    public async Task ClaimAll_counts_other_outcomes_as_attention()
    {
        using var env = await RegisteredAsync();
        await env.PublishAsync("DEAD01");
        await env.PublishAsync("NOPE02");
        await env.PublishAsync("MAN003");
        var claimant = await ApprovedClaimantAsync(env);
        env.Game.Script.Enqueue(new RedeemAnswer(RedeemOutcome.CodeDead, "EXPIRED"));
        env.Game.Script.Enqueue(new RedeemAnswer(RedeemOutcome.Rejected, "LEVEL"));
        // A captcha pauses auto-redeem, so it is the last code here.
        env.Game.Script.Enqueue(new RedeemAnswer(RedeemOutcome.NeedsManual, "CAPTCHA"));

        var result = await Claim(env).ClaimAllAsync(claimant.UserId, default);

        Assert.Equal(new ClaimAllResult(0, 0, 3, ClaimStop.None), result);
        Assert.Equal(3, env.Game.Calls.Count);
    }

    [Fact]
    public async Task ClaimAll_stops_on_pause()
    {
        using var env = await RegisteredAsync();
        await env.PublishAsync("AAA111");
        await env.PublishAsync("BBB222");
        await env.PublishAsync("CCC333");
        var claimant = await ApprovedClaimantAsync(env);
        // The owner pauses auto-redeem while the second code is being sent.
        env.Game.OnCall = async () =>
        {
            if (env.Game.Calls.Count == 2)
                await env.Queue.PauseAsync(GiftRedeemService.PauseOwner, null);
        };

        var result = await Claim(env).ClaimAllAsync(claimant.UserId, default);

        Assert.Equal(new ClaimAllResult(2, 0, 0, ClaimStop.Paused), result);
        Assert.Equal(2, env.Game.Calls.Count);
    }

    [Fact]
    public async Task ClaimAll_stops_on_postpone()
    {
        using var env = await RegisteredAsync();
        await env.PublishAsync("AAA111");
        await env.PublishAsync("BBB222");
        var claimant = await ApprovedClaimantAsync(env);
        // The player is paused while the first code is being sent, so the second code has no work left.
        env.Game.OnCall = async () =>
        {
            if (env.Game.Calls.Count == 1)
                await env.Players.SetPausedAsync(Gid, true);
        };

        var result = await Claim(env).ClaimAllAsync(claimant.UserId, default);

        Assert.Equal(new ClaimAllResult(1, 0, 0, ClaimStop.Postponed), result);
        Assert.Single(env.Game.Calls);
    }

    [Fact]
    public async Task ClaimAll_is_capped_and_reports_CapReached()
    {
        using var env = await RegisteredAsync();
        for (var i = 1; i <= 5; i++)
            await env.PublishAsync($"CODE{i:D2}");
        var claimant = await ApprovedClaimantAsync(env);
        await env.Configure(s => s with { HomeClaimMaxCodes = 2 });

        var result = await Claim(env).ClaimAllAsync(claimant.UserId, default);

        Assert.Equal(new ClaimAllResult(2, 0, 0, ClaimStop.CapReached), result);
        Assert.Equal(2, env.Game.Calls.Count);
    }

    [Fact]
    public async Task ClaimAll_runs_codes_sequentially()
    {
        using var env = await RegisteredAsync();
        for (var i = 1; i <= 3; i++)
            await env.PublishAsync($"SEQ00{i}");
        var claimant = await ApprovedClaimantAsync(env);

        var gate = new object();
        var inFlight = 0;
        var maxInFlight = 0;
        env.Game.OnCall = async () =>
        {
            lock (gate)
            {
                inFlight++;
                maxInFlight = Math.Max(maxInFlight, inFlight);
            }

            await Task.Delay(5);
            lock (gate)
                inFlight--;
        };

        var result = await Claim(env).ClaimAllAsync(claimant.UserId, default);

        Assert.Equal(new ClaimAllResult(3, 0, 0, ClaimStop.None), result);
        Assert.Equal(1, maxInFlight);
    }

    [Fact]
    public async Task Concurrent_double_click_redeems_once()
    {
        using var env = await RegisteredAsync();
        await env.PublishAsync("AAA111");
        await env.PublishAsync("BBB222");
        var claimant = await ApprovedClaimantAsync(env);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        env.Game.OnCall = () =>
        {
            entered.TrySetResult();
            return release.Task;
        };
        var service = Claim(env);

        var first = service.ClaimAllAsync(claimant.UserId, default);
        await entered.Task;
        var second = await service.ClaimAllAsync(claimant.UserId, default);
        release.SetResult();

        Assert.Equal(new ClaimAllResult(0, 0, 0, ClaimStop.NotEligible), second);
        Assert.Equal(new ClaimAllResult(2, 0, 0, ClaimStop.None), await first);
        Assert.Equal(2, env.Game.Calls.Count);
        Assert.Equal(2, env.Game.Calls.Select(x => x.Code).Distinct().Count());
    }

    [Fact]
    public async Task Ineligible_post_redeems_nothing()
    {
        using var env = await RegisteredAsync();
        var code = await env.PublishAsync("VIP777");
        // Signed in and linked, but no approved claim: the server refuses whatever the form says.
        var linked = await env.PlayerAsync(Gid, "linked");

        var res = await linked.PostFormAsync("/privacy/remove-player", "/home/claim");

        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.Equal("/#gift-card", res.Headers.Location!.OriginalString);
        Assert.Empty(env.Game.Calls);
        Assert.Equal("queued", await env.StatusAsync(code, Gid));
    }

    [Fact]
    public async Task Eligible_post_redeems_and_returns_to_home()
    {
        using var env = await RegisteredAsync();
        await env.PublishAsync("VIP777");
        var claimant = await ApprovedClaimantAsync(env);

        var res = await claimant.PostFormAsync("/privacy/remove-player", "/home/claim");

        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.Equal("/#gift-card", res.Headers.Location!.OriginalString);
        Assert.Single(env.Game.Calls);
    }

    [Fact]
    public async Task Anonymous_post_is_sent_to_sign_in_and_changes_nothing()
    {
        using var env = await RegisteredAsync();
        await env.PublishAsync("VIP777");
        var anonymous = new UserSession(env.Site);

        var res = await anonymous.PostFormAsync("/privacy/remove-player", "/home/claim");

        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.Equal("/signin?returnUrl=" + Uri.EscapeDataString("/"), res.Headers.Location!.OriginalString);
        Assert.Empty(env.Game.Calls);
    }

    [Fact]
    public async Task Post_without_anti_forgery_token_is_refused()
    {
        using var env = await RegisteredAsync();
        var claimant = await ApprovedClaimantAsync(env);

        var res = await claimant.PostAsync("/home/claim", new Dictionary<string, string>());

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Empty(env.Game.Calls);
    }

    [Fact]
    public async Task Hidden_redeem_feature_is_not_found()
    {
        using var env = await RegisteredAsync();
        await env.PublishAsync("VIP777");
        var claimant = await ApprovedClaimantAsync(env);
        await env.Get<FeatureAccessStore>().SaveAsync(GiftCodeFeatures.Redeem, Audiences.Off);

        var res = await claimant.PostFormAsync("/privacy/remove-player", "/home/claim");

        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
        Assert.Empty(env.Game.Calls);
    }
}

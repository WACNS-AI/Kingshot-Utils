using System.Net;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.Home;
using Kingshot_Utils.Features.GiftCodes;
using Kingshot_Utils.Features.GiftCodes.Redeem;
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
    internal static async Task<RedeemEnv> RegisteredAsync()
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
    internal static async Task<UserSession> ApprovedClaimantAsync(RedeemEnv env, UserSession? holder = null)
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
    public async Task Ineligible_post_redeems_nothing()
    {
        using var env = await RegisteredAsync();
        var code = await env.PublishAsync("VIP777");
        // Signed in and linked, but no approved claim: the server refuses whatever the form says.
        var linked = await env.PlayerAsync(Gid, "linked");

        var res = await linked.PostFormAsync("/privacy/remove-player", "/home/claim");

        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.Equal("/?claim=not-eligible#gift-card", res.Headers.Location!.OriginalString);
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
        Assert.True(await Eventually.UntilAsync(() => Task.FromResult(env.Game.Calls.Count == 1)));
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

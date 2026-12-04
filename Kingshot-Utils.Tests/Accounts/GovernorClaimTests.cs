using System.Net;
using System.Text.RegularExpressions;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.MightPulse.Keys;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Accounts;

/// <summary>Claims on a governor ID another account linked: screenshot + in-game code, reviewed by the owner.</summary>
public class GovernorClaimTests
{
    private const string Gid = "183828662"; // player_full.json
    private const string OwnerGovernor = "11122233";

    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, .. new byte[64]];

    private static SiteFactory NewSite()
    {
        var fake = new FakeMightPulseClient();
        fake.Player.Returns(TestFixtures.Load<PlayerDto>("player_full.json"));
        return TestSignInStartupFilter
            .UseTestSignIn(new SiteFactory())
            .ConfigureTestServices(s =>
            {
                s.AddSingleton<IMightPulseClientFactory>(new FakeMightPulseClientFactory(fake));
                s.AddSingleton<IApiKeyStore>(new FakeApiKeyStore().Add(1));
            });
    }

    private static Task SettingsAsync(SiteFactory f, Func<SiteSettings, SiteSettings>? change = null) =>
        f
            .Services.GetRequiredService<ISiteSettingsService>()
            .SaveAsync((change ?? (s => s))(new SiteSettings { ClaimContactGovernorId = OwnerGovernor }));

    private static Task<UserSession> SignInAsync(SiteFactory f, string key) =>
        UserSession.SignedInAsync(f, SignInFlowTests.Id("Google", key, name: "Claim " + key));

    /// <summary>A site where "holder" has linked <see cref="Gid"/>, and "claimant" is signed in.</summary>
    private static async Task<(UserSession Holder, UserSession Claimant)> HeldAsync(SiteFactory f)
    {
        var holder = await SignInAsync(f, "holder");
        var claimant = await SignInAsync(f, "claimant");
        await holder.PostFormAsync("/account", "/account/player", new() { ["governorId"] = Gid });
        return (holder, claimant);
    }

    private static Task<HttpResponseMessage> FileAsync(UserSession s, byte[]? shot, string id = Gid) =>
        s.PostFileAsync(
            "/account", // any page of the signed-in user carries a valid token
            "/account/claim",
            new() { ["governorId"] = id, ["note"] = "my main" },
            "screenshot",
            shot
        );

    private static GovernorClaimStore Claims(SiteFactory f) => f.Services.GetRequiredService<GovernorClaimStore>();

    private static Task<long?> HolderAsync(SiteFactory f) => f.Services.GetRequiredService<GovernorLinkStore>().HolderOfAsync(Gid);

    [Theory]
    [InlineData(false, "limit")]
    [InlineData(true, "duplicate")]
    public async Task Simultaneous_claims_respect_the_account_limit_and_duplicate_check(bool sameId, string expected)
    {
        using var f = NewSite();
        var claimant = await SignInAsync(f, "concurrent");
        var store = Claims(f);
        Task<string?> Attempt(string id) =>
            store.TryCreateAsync(id, claimant.UserId!.Value, null, null, Png, "image/png", 1, default);

        var results = await Task.WhenAll(Attempt(Gid), Attempt(sameId ? Gid : OwnerGovernor));

        Assert.Single(results, result => result is null);
        Assert.Single(results, result => result == expected);
        Assert.Single(await store.OpenAsync());
    }

    [Fact]
    public async Task A_claim_with_proof_moves_the_id_once_the_owner_approves()
    {
        using var f = NewSite();
        await SettingsAsync(f);
        var (holder, claimant) = await HeldAsync(f);

        // Linking a held ID offers the claim and the owner's governor to message.
        var held = await claimant.PostFormAsync("/account", "/account/player", new() { ["governorId"] = Gid });
        var account = await (await claimant.GetAsync(SignInFlowTests.Loc(held))).Content.ReadAsStringAsync();
        Assert.Contains($"href=\"/account/claim?id={Gid}\"", account);
        Assert.Contains(OwnerGovernor, account);

        Assert.Equal("/account?r=claimed#acct-claims", SignInFlowTests.Loc(await FileAsync(claimant, Png)));
        var claim = Assert.Single(await Claims(f).OpenAsync());
        Assert.Equal(holder.UserId, claim.HolderUserId);
        Assert.Equal(holder.UserId, await HolderAsync(f)); // the holder keeps it while the claim is open

        // The claimant sees the code to send in-game, and to whom.
        var mine = await (await claimant.GetAsync("/account")).Content.ReadAsStringAsync();
        Assert.Contains($"data-claim-code>{claim.Code}<", mine);
        Assert.Contains(OwnerGovernor, mine);

        // The owner sees the claim, the code to match, and the screenshot.
        var owner = await AdminSession.SignedInAsync(f);
        var page = await (await owner.GetAsync("/admin/claims")).Content.ReadAsStringAsync();
        Assert.Contains($"data-claim=\"{claim.Id}\"", page);
        Assert.Contains(claim.Code, page);
        Assert.Contains("href=\"/admin/claims\"", page); // in the admin nav
        var shot = await owner.GetAsync($"/admin/claims/{claim.Id}/screenshot");
        Assert.Equal("image/png", shot.Content.Headers.ContentType?.MediaType);
        Assert.Equal(Png, await shot.Content.ReadAsByteArrayAsync());

        var approve = await owner.PostFormAsync("/admin/claims", $"/admin/claims/{claim.Id}/approve", new());
        Assert.Equal("/admin/claims?done=approved", approve.Headers.Location!.OriginalString);
        Assert.Equal(claimant.UserId, await HolderAsync(f));

        // The old holder is told.
        var told = await (await holder.GetAsync("/account")).Content.ReadAsStringAsync();
        Assert.Contains($"data-account-player-moved=\"{Gid}\"", told);
        Assert.Contains("data-account-player=\"none\"", told);
    }

    [Fact]
    public async Task HasApproved_is_true_only_for_an_approved_claim_of_that_user_and_governor()
    {
        using var f = NewSite();
        await SettingsAsync(f);
        var (holder, claimant) = await HeldAsync(f);
        var other = await SignInAsync(f, "other");
        var store = Claims(f);

        Assert.False(await store.HasApprovedAsync(claimant.UserId!.Value, Gid)); // nothing filed

        await store.CreateAsync(Gid, claimant.UserId!.Value, holder.UserId!.Value, "open", Png, "image/png");
        Assert.False(await store.HasApprovedAsync(claimant.UserId!.Value, Gid));

        var rejected = await store.CreateAsync(Gid, claimant.UserId!.Value, holder.UserId!.Value, "rejected", Png, "image/png");
        Assert.Equal(ClaimDecisionResult.Done, await store.RejectAsync(rejected.Id, "no"));
        Assert.False(await store.HasApprovedAsync(claimant.UserId!.Value, Gid));

        var withdrawn = await store.CreateAsync(Gid, claimant.UserId!.Value, holder.UserId!.Value, "withdrawn", Png, "image/png");
        Assert.True(await store.WithdrawAsync(withdrawn.Id, claimant.UserId!.Value));
        Assert.False(await store.HasApprovedAsync(claimant.UserId!.Value, Gid));

        var othersApproved = await store.CreateAsync(Gid, other.UserId!.Value, holder.UserId!.Value, "theirs", Png, "image/png");
        Assert.Equal(ClaimDecisionResult.Done, await store.ApproveAsync(othersApproved.Id, null));
        Assert.True(await store.HasApprovedAsync(other.UserId!.Value, Gid));
        Assert.False(await store.HasApprovedAsync(claimant.UserId!.Value, Gid)); // another user's approval is not theirs

        var approved = await store.CreateAsync(Gid, claimant.UserId!.Value, other.UserId!.Value, "mine", Png, "image/png");
        Assert.Equal(ClaimDecisionResult.Done, await store.ApproveAsync(approved.Id, null));
        Assert.True(await store.HasApprovedAsync(claimant.UserId!.Value, Gid));
        Assert.False(await store.HasApprovedAsync(claimant.UserId!.Value, "999999999")); // another governor
    }

    [Fact]
    public async Task A_rejected_claim_leaves_the_id_with_the_holder_and_tells_the_claimant_why()
    {
        using var f = NewSite();
        await SettingsAsync(f);
        var (holder, claimant) = await HeldAsync(f);
        await FileAsync(claimant, Png);
        var claim = Assert.Single(await Claims(f).OpenAsync());

        var owner = await AdminSession.SignedInAsync(f);
        var reject = await owner.PostFormAsync(
            "/admin/claims",
            $"/admin/claims/{claim.Id}/reject",
            new() { ["note"] = "Not your own profile" }
        );
        Assert.Equal("/admin/claims?done=rejected", reject.Headers.Location!.OriginalString);
        Assert.Equal(holder.UserId, await HolderAsync(f));

        var mine = await (await claimant.GetAsync("/account")).Content.ReadAsStringAsync();
        Assert.Contains("data-claim-status=\"rejected\"", mine);
        Assert.Contains("Not your own profile", mine);

        // A decided claim cannot be decided again.
        var again = await owner.PostFormAsync("/admin/claims", $"/admin/claims/{claim.Id}/approve", new());
        Assert.Equal("/admin/claims?error=missing", again.Headers.Location!.OriginalString);
        Assert.Equal(holder.UserId, await HolderAsync(f));
    }

    [Fact]
    public async Task Bad_uploads_are_refused_with_a_reason()
    {
        using var f = NewSite();
        await SettingsAsync(f, s => s with { ClaimScreenshotMaxKb = 64, ClaimMaxOpenPerAccount = 1 });
        var (_, claimant) = await HeldAsync(f);

        Assert.Equal($"/account/claim?id={Gid}&e=file", SignInFlowTests.Loc(await FileAsync(claimant, null)));
        Assert.Equal(
            $"/account/claim?id={Gid}&e=type",
            SignInFlowTests.Loc(await FileAsync(claimant, "<html>not an image</html>"u8.ToArray()))
        );
        Assert.Equal($"/account/claim?id={Gid}&e=size", SignInFlowTests.Loc(await FileAsync(claimant, [.. Png, .. new byte[65 * 1024]])));
        Assert.Empty(await Claims(f).OpenAsync());

        await FileAsync(claimant, Png);
        Assert.Equal($"/account/claim?id={Gid}&e=duplicate", SignInFlowTests.Loc(await FileAsync(claimant, Png)));

        var error = await (await claimant.GetAsync($"/account/claim?id={Gid}&e=size")).Content.ReadAsStringAsync();
        Assert.Contains("data-claim-error=\"size\"", error);
    }

    [Fact]
    public async Task Open_claims_per_account_are_limited()
    {
        using var f = NewSite();
        await SettingsAsync(f, s => s with { ClaimMaxOpenPerAccount = 1 });
        var (holder, claimant) = await HeldAsync(f);
        var other = await SignInAsync(f, "other");
        await other.PostFormAsync("/account", "/account/player", new() { ["governorId"] = "12345678" });

        await FileAsync(claimant, Png);
        Assert.Equal("/account/claim?id=12345678&e=limit", SignInFlowTests.Loc(await FileAsync(claimant, Png, "12345678")));
    }

    [Fact]
    public async Task Claims_are_closed_without_the_owners_governor_id()
    {
        using var f = NewSite();
        await f.Services.GetRequiredService<ISiteSettingsService>().SaveAsync(new SiteSettings());
        var (_, claimant) = await HeldAsync(f);

        var held = await claimant.PostFormAsync("/account", "/account/player", new() { ["governorId"] = Gid });
        var account = await (await claimant.GetAsync(SignInFlowTests.Loc(held))).Content.ReadAsStringAsync();
        Assert.DoesNotContain("data-account-claim-link", account);
        Assert.Equal("/account?r=claimsoff#acct-player", SignInFlowTests.Loc(await claimant.GetAsync($"/account/claim?id={Gid}")));
        Assert.Equal("/account?r=claimsoff#acct-player", SignInFlowTests.Loc(await FileAsync(claimant, Png)));
    }

    [Fact]
    public async Task Claiming_an_id_nobody_holds_just_links_it()
    {
        using var f = NewSite();
        await SettingsAsync(f);
        var claimant = await SignInAsync(f, "claimant");

        Assert.Equal("/account?r=claimfree#acct-player", SignInFlowTests.Loc(await claimant.GetAsync($"/account/claim?id={Gid}")));
    }

    [Fact]
    public async Task The_claimant_can_withdraw_an_open_claim()
    {
        using var f = NewSite();
        await SettingsAsync(f);
        var (_, claimant) = await HeldAsync(f);
        await FileAsync(claimant, Png);
        var claim = Assert.Single(await Claims(f).OpenAsync());

        var res = await claimant.PostFormAsync("/account", $"/account/claim/{claim.Id}/withdraw", new());
        Assert.Equal("/account?r=withdrawn#acct-claims", SignInFlowTests.Loc(res));
        Assert.Empty(await Claims(f).OpenAsync());
        Assert.Equal(GovernorClaimStatus.Withdrawn, (await Claims(f).GetAsync(claim.Id))!.Status);
    }

    [Fact]
    public async Task Screenshots_are_deleted_after_the_decision_and_only_the_owner_sees_them()
    {
        using var f = NewSite();
        await SettingsAsync(f, s => s with { ClaimScreenshotKeepDays = 0 });
        var (holder, claimant) = await HeldAsync(f);
        await FileAsync(claimant, Png);
        var claim = Assert.Single(await Claims(f).OpenAsync());

        Assert.NotEqual(HttpStatusCode.OK, (await claimant.GetAsync($"/admin/claims/{claim.Id}/screenshot")).StatusCode);
        Assert.NotEqual(HttpStatusCode.OK, (await holder.GetAsync($"/admin/claims/{claim.Id}/screenshot")).StatusCode);

        var owner = await AdminSession.SignedInAsync(f);
        await owner.PostFormAsync("/admin/claims", $"/admin/claims/{claim.Id}/reject", new());
        await owner.GetAsync("/admin/claims"); // the page prunes decided screenshots past the keep window
        Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync($"/admin/claims/{claim.Id}/screenshot")).StatusCode);
        Assert.False((await Claims(f).GetAsync(claim.Id))!.HasScreenshot);
    }

    [Fact]
    public async Task Owner_saves_the_claim_settings_and_a_bad_governor_id_is_refused()
    {
        using var f = NewSite();
        var owner = await AdminSession.SignedInAsync(f);
        var form = new Dictionary<string, string>
        {
            ["ClaimsEnabled"] = "true",
            ["ClaimContactGovernorId"] = "12ab",
            ["ClaimScreenshotMaxKb"] = "2048",
            ["ClaimMaxOpenPerAccount"] = "3",
            ["ClaimScreenshotKeepDays"] = "14",
            ["ClaimNoticeDays"] = "30",
        };

        var bad = await owner.PostFormAsync("/admin/claims", "/admin/claims/settings", form);
        Assert.Contains("data-admin-errors=\"ClaimContactGovernorId\"", await bad.Content.ReadAsStringAsync());

        form["ClaimContactGovernorId"] = OwnerGovernor;
        var ok = await owner.PostFormAsync("/admin/claims", "/admin/claims/settings", form);
        Assert.Equal("/admin/claims?done=saved", ok.Headers.Location!.OriginalString);
        var s = await f.Services.GetRequiredService<ISiteSettingsService>().GetAsync();
        Assert.Equal(OwnerGovernor, s.ClaimContactGovernorId);
        Assert.Equal(2048, s.ClaimScreenshotMaxKb);
        Assert.Equal(3, s.ClaimMaxOpenPerAccount);
        Assert.Equal(14, s.ClaimScreenshotKeepDays);
    }

    [Theory]
    [InlineData(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, "image/png")]
    [InlineData(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }, "image/jpeg")]
    [InlineData(new byte[] { 0x52, 0x49, 0x46, 0x46, 0, 0, 0, 0, 0x57, 0x45, 0x42, 0x50 }, "image/webp")]
    [InlineData(new byte[] { 0x47, 0x49, 0x46, 0x38, 0x39, 0x61 }, null)] // GIF
    [InlineData(new byte[] { 0x3C, 0x73, 0x76, 0x67 }, null)] // <svg
    public void Screenshot_type_comes_from_the_files_first_bytes(byte[] head, string? expected) =>
        Assert.Equal(expected, ClaimScreenshot.ContentTypeOf(head));

    [Fact]
    public void Codes_avoid_look_alike_characters()
    {
        for (var i = 0; i < 200; i++)
            Assert.Matches(new Regex("^[A-HJKMNP-Z2-9]{6}$"), GovernorClaimStore.NewCode());
    }
}

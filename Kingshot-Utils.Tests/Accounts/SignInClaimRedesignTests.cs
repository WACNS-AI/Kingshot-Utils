using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.MightPulse.Keys;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using static Kingshot_Utils.Tests.Accounts.SignInFlowTests;

namespace Kingshot_Utils.Tests.Accounts;

public class SignInClaimRedesignTests
{
    private const string Gid = "183828662"; // player_full.json
    private const string OwnerGovernor = "11122233";

    private static SiteFactory NewFactory() => TestSignInStartupFilter.UseTestSignIn(new SiteFactory());

    private static SiteFactory NewClaimableFactory()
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

    /// <summary>A site where "holder" has linked <see cref="Gid"/>, and "claimant" is signed in with claims open.</summary>
    private static async Task<UserSession> ClaimantAsync(SiteFactory f)
    {
        await f.Services.GetRequiredService<ISiteSettingsService>()
            .SaveAsync(new SiteSettings { ClaimContactGovernorId = OwnerGovernor });
        var holder = await UserSession.SignedInAsync(f, Id("Google", "holder", name: "Holder"));
        var claimant = await UserSession.SignedInAsync(f, Id("Google", "claimant", name: "Claimant"));
        await holder.PostFormAsync("/account", "/account/player", new() { ["governorId"] = Gid });
        return claimant;
    }

    [Fact]
    public async Task SignIn_is_a_hero_with_tagline()
    {
        using var f = NewFactory();
        await EnableAsync(f, "Google");
        var html = await (await new UserSession(f).GetAsync("/signin")).Content.ReadAsStringAsync();

        Assert.Contains("kc7-signin", html);
        Assert.Contains("kc-hero", html);
        Assert.Contains("data-provider=\"Google\"", html);
        Assert.Matches("<button[^>]*class=\"kc7-provider-btn kc-btn kc-btn--secondary\"", html);
        Assert.Contains("Sign in to keep your player, home kingdom and plan on every device.", html);
    }

    [Fact]
    public async Task SignIn_without_providers_keeps_the_notice()
    {
        using var f = NewFactory();
        var html = await (await new UserSession(f).GetAsync("/signin")).Content.ReadAsStringAsync();

        Assert.Contains("data-no-providers", html);
        Assert.DoesNotContain("provider-form", html);
    }

    [Fact]
    public async Task SignIn_error_notice_kept()
    {
        using var f = NewFactory();
        await EnableAsync(f, "Google");
        var html = await (await new UserSession(f).GetAsync("/signin?error=denied")).Content.ReadAsStringAsync();

        Assert.Contains("data-signin-error=\"denied\"", html);
    }

    [Fact]
    public async Task EmailInUse_page_keeps_hooks()
    {
        using var f = NewFactory();
        await EnableAsync(f, "Google", "Discord");
        await UserSession.SignedInAsync(f, Id("Google", "g1", "a@example.com", true));

        var s = new UserSession(f);
        await s.ExternalAsync(Id("Discord", "d1", "a@example.com", true));
        var res = await s.GetAsync("/signin/callback");
        var html = await res.Content.ReadAsStringAsync();

        Assert.Contains("data-email-in-use", html);
        Assert.Contains("kc7-signin", html);
    }

    [Fact]
    public async Task Claim_page_has_four_steps_and_form()
    {
        using var f = NewClaimableFactory();
        var claimant = await ClaimantAsync(f);
        var html = await (await claimant.GetAsync($"/account/claim?id={Gid}")).Content.ReadAsStringAsync();

        var from = html.IndexOf("kc7-steps", StringComparison.Ordinal);
        Assert.True(from >= 0, "kc7-steps missing");
        var list = html[from..html.IndexOf("</ol>", from, StringComparison.Ordinal)];
        Assert.Equal(4, list.Split("<li").Length - 1);

        Assert.Contains("data-claim-form", html);
        Assert.Contains("enctype=\"multipart/form-data\"", html);
        Assert.Contains("name=\"screenshot\"", html);
        Assert.Contains("name=\"note\"", html);
        Assert.Contains("name=\"governorId\"", html);
        Assert.Contains($"<span dir=\"ltr\" class=\"num\">{OwnerGovernor}</span>", html);
    }

    [Fact]
    public async Task Claim_step_chips_are_numbered()
    {
        using var f = NewClaimableFactory();
        var claimant = await ClaimantAsync(f);
        var html = await (await claimant.GetAsync($"/account/claim?id={Gid}")).Content.ReadAsStringAsync();

        var steps = html[html.IndexOf("kc7-steps", StringComparison.Ordinal)..];
        steps = steps[..steps.IndexOf("</ol>", StringComparison.Ordinal)];
        for (var n = 1; n <= 4; n++)
            Assert.Contains($"<span class=\"kc-chip\">Step {n}</span>", steps);
    }

    [Fact]
    public async Task Claim_lede_renders_governor_id_in_a_real_ltr_span()
    {
        using var f = NewClaimableFactory();
        var claimant = await ClaimantAsync(f);
        var html = await (await claimant.GetAsync($"/account/claim?id={Gid}")).Content.ReadAsStringAsync();

        Assert.Contains($"<span dir=\"ltr\" class=\"num\">{Gid}</span>", html);
        Assert.DoesNotContain("&lt;span", html);
    }
}

using System.Net;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Tests.Accounts;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Access;

/// <summary>Test-only controller; nothing in the app is gated yet, so the filter and partial are exercised through it.</summary>
public sealed class GateProbeController : Controller
{
    [HttpGet("/__test/gate/lookup"), RequireFeature("player.lookup")]
    public IActionResult Lookup() => Content("lookup-body");

    [HttpGet("/__test/gate/notice/{kind}")]
    public IActionResult Notice(string kind, string? also = null)
    {
        FeatureGate gate = kind switch
        {
            "link" => new FeatureGate.NeedsLink { AlsoPlanName = also },
            "verify" => new FeatureGate.NeedsVerification { AlsoPlanName = also },
            "role" => new FeatureGate.NeedsRole(4) { AlsoPlanName = also },
            "role-weak" => new FeatureGate.NeedsRole(4, WeakMethod: true),
            "role-unknown" => new FeatureGate.NeedsRole(4, RoleUnknown: true),
            "preview" => new FeatureGate.Preview(),
            _ => new FeatureGate.Hidden(),
        };
        return PartialView("_FeatureGate", gate);
    }

    [HttpGet("/__test/gate/partial")]
    public async Task<IActionResult> Partial([FromServices] IAccessService access) =>
        PartialView("_FeatureGate", await access.GateAsync("player.lookup"));
}

public class RequireFeatureTests
{
    private static SiteFactory NewFactory() =>
        TestSignInStartupFilter.UseTestSignIn(
            new SiteFactory().ConfigureTestServices(s =>
                s.AddControllersWithViews().AddApplicationPart(typeof(GateProbeController).Assembly)
            )
        );

    private static async Task SetAsync(SiteFactory f, string audience) =>
        await f.Services.GetRequiredService<FeatureAccessStore>().SaveAsync("player.lookup", audience);

    private static Task<UserSession> UserAsync(SiteFactory f) =>
        UserSession.SignedInAsync(f, SignInFlowTests.Id("Google", "probe-user", name: "Probe"));

    [Fact]
    public async Task Allowed_runs_the_action()
    {
        using var f = NewFactory();
        var res = await new UserSession(f).GetAsync("/__test/gate/lookup");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("lookup-body", await res.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Guest_sees_sign_in_page_with_200_and_return_link()
    {
        using var f = NewFactory();
        await Kingshot_Utils.Tests.Accounts.SignInFlowTests.EnableAsync(f, "Google");
        await SetAsync(f, "signed-in");
        var res = await new UserSession(f).GetAsync("/__test/gate/lookup?x=1");
        var html = await res.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.DoesNotContain("lookup-body", html);
        Assert.Contains("data-feature-gate=\"signin\"", html);
        Assert.Contains("Sign in to see this", html);
        Assert.Contains("href=\"/signin?returnUrl=%2F__test%2Fgate%2Flookup%3Fx%3D1\"", html);
    }

    [Fact]
    public async Task Wrong_plan_sees_plan_page_naming_the_plan()
    {
        using var f = NewFactory();
        await SetAsync(f, "plan:supporter");
        var html = await (await (await UserAsync(f)).GetAsync("/__test/gate/lookup")).Content.ReadAsStringAsync();
        Assert.Contains("data-feature-gate=\"plan\"", html);
        Assert.Contains("Available on Supporter", html);
        Assert.Contains("href=\"/plans\"", html);
        Assert.DoesNotContain("lookup-body", html);
    }

    [Fact]
    public async Task Hidden_is_404_and_partial_renders_nothing()
    {
        using var f = NewFactory();
        await SetAsync(f, "off");
        var user = await UserAsync(f);
        Assert.Equal(HttpStatusCode.NotFound, (await user.GetAsync("/__test/gate/lookup")).StatusCode);
        var partial = await user.GetAsync("/__test/gate/partial");
        Assert.Equal(HttpStatusCode.OK, partial.StatusCode);
        Assert.Equal("", (await partial.Content.ReadAsStringAsync()).Trim());
    }

    [Fact]
    public async Task Partial_renders_notice_for_sign_in()
    {
        using var f = NewFactory();
        await Kingshot_Utils.Tests.Accounts.SignInFlowTests.EnableAsync(f, "Google");
        await SetAsync(f, "signed-in");
        var html = await (await new UserSession(f).GetAsync("/__test/gate/partial")).Content.ReadAsStringAsync();
        Assert.Contains("data-feature-gate=\"signin\"", html);
        Assert.Contains("/signin?returnUrl=", html);
    }

    [Theory]
    [InlineData("link", "data-feature-gate=\"link\"", "Link your player to use this.", "Link my player")]
    [InlineData("verify", "data-feature-gate=\"verify\"", "Verify your player to use this.", "Verify")]
    [InlineData("role", "data-feature-gate=\"role\"", "Only alliance officers (R4 and above) can use this.", "")]
    [InlineData("role-weak", "data-feature-gate=\"role\"", "Verify with a rename code to use officer tools.", "")]
    [InlineData("role-unknown", "data-feature-gate=\"role\"", "We cannot read your role right now.", "")]
    [InlineData("preview", "data-feature-gate=\"signin\"", "Sign in to see this", "")]
    public async Task Each_new_gate_has_its_own_notice(string kind, string marker, string text, string button)
    {
        using var f = NewFactory();
        var html = await (await new UserSession(f).GetAsync($"/__test/gate/notice/{kind}")).Content.ReadAsStringAsync();
        Assert.Contains(marker, html);
        Assert.Contains(text, html);
        if (button != "")
            Assert.Contains(button, html);
        Assert.DoesNotContain("Or get the", html);
    }

    [Fact]
    public async Task A_gate_that_also_names_a_plan_adds_the_second_line()
    {
        using var f = NewFactory();
        var html = await (await new UserSession(f).GetAsync("/__test/gate/notice/verify?also=Supporter")).Content.ReadAsStringAsync();
        Assert.Contains("Verify your player to use this.", html);
        Assert.Contains("Or get the Supporter plan.", html);
    }

    [Fact]
    public async Task The_hidden_notice_renders_nothing()
    {
        using var f = NewFactory();
        Assert.Equal("", (await (await new UserSession(f).GetAsync("/__test/gate/notice/hidden")).Content.ReadAsStringAsync()).Trim());
    }

    /// <summary>
    /// <c>player.lookup</c> at <c>preview</c> must not run a whole controller's actions for an anonymous visitor: nothing here is
    /// [Previewable] yet, so the filter shows the sign-in gate page, never the action.
    /// </summary>
    [Fact]
    public async Task A_preview_audience_on_an_action_that_cannot_preview_shows_the_sign_in_gate()
    {
        using var f = NewFactory();
        await SignInFlowTests.EnableAsync(f, "Google");
        await SetAsync(f, "preview");
        var guest = await new UserSession(f).GetAsync("/__test/gate/lookup");
        var html = await guest.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, guest.StatusCode);
        Assert.DoesNotContain("lookup-body", html);
        Assert.Contains("data-feature-gate=\"signin\"", html);

        // A signed-in user passes a preview audience.
        var user = await (await UserAsync(f)).GetAsync("/__test/gate/lookup");
        Assert.Equal("lookup-body", await user.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task A_verified_audience_asks_a_signed_in_user_to_link_a_player()
    {
        using var f = NewFactory();
        await SetAsync(f, "verified");
        var html = await (await (await UserAsync(f)).GetAsync("/__test/gate/lookup")).Content.ReadAsStringAsync();
        Assert.Contains("data-feature-gate=\"link\"", html);
        Assert.DoesNotContain("lookup-body", html);
    }

    [Fact]
    public async Task A_verified_audience_with_a_plan_adds_the_plan_line()
    {
        using var f = NewFactory();
        await SetAsync(f, "verified|plan:supporter");
        var html = await (await (await UserAsync(f)).GetAsync("/__test/gate/lookup")).Content.ReadAsStringAsync();
        Assert.Contains("data-feature-gate=\"link\"", html);
        Assert.Contains("Or get the Supporter plan.", html);
    }
}

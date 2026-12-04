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
}

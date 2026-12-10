using System.Net;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Accounts;
using Kingshot_Utils.Tests.Diagnostics;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Access;

public class SystemPagesRedesignTests
{
    private static async Task<string> Body(HttpResponseMessage r) => await r.Content.ReadAsStringAsync();

    /// <summary>The gate fragment only, so links elsewhere in the layout do not count.</summary>
    private static string GateSection(string html)
    {
        var start = html.IndexOf("k-gate", StringComparison.Ordinal);
        Assert.True(start >= 0, "k-gate section missing");
        var end = html.IndexOf("</section>", start, StringComparison.Ordinal);
        return html[start..end];
    }

    [Fact]
    public async Task NotFound_is_a_hero()
    {
        using var f = new SiteFactory();
        var res = await f.CreateClient().GetAsync("/nope");
        var html = await Body(res);

        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
        Assert.Contains("k-status", html);
        Assert.Contains("data-status-page=\"404\"", html);
        Assert.Contains("class=\"k-topbar\"", html);
        Assert.DoesNotContain("kc7-status", html);
    }

    [Fact]
    public async Task TooMany_keeps_retry_meta_and_problem()
    {
        var fake = new FakeMightPulseClient();
        fake.Kingdom.Returns(new KingdomDetailDto());
        using var f = new SiteFactory().ConfigureTestServices(s => s.AddSingleton<IMightPulseClient>(fake));
        await f
            .Services.GetRequiredService<ISiteSettingsService>()
            .SaveAsync(new SiteSettings { PerIpPermitsPerMinute = 1, HomeKingdomId = 42 });
        var client = f.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        // Home reads stored data only (S9-c), so it is out of the live-API limiter; a player page that cannot be read spends the permit instead.
        Assert.Equal(HttpStatusCode.Redirect, (await client.GetAsync("/players/1")).StatusCode);

        var res = await client.GetAsync("/players/1");
        var html = await Body(res);

        Assert.Equal(HttpStatusCode.TooManyRequests, res.StatusCode);
        Assert.Contains("name=\"retry-after\"", html);
        Assert.Contains("data-problem=\"QuotaExhausted\"", html);
        Assert.Contains("data-status-page=\"429\"", html);
    }

    [Fact]
    public async Task Error_page_shows_request_id_with_copy()
    {
        using var f = new SiteFactory()
            .WithEnvironment("Production")
            .ConfigureTestServices(s =>
            {
                s.AddSingleton<IStartupFilter>(new FailingPagesStartupFilter("page-boom"));
                s.AddControllersWithViews().AddApplicationPart(typeof(ThrowingPostController).Assembly);
            });

        var res = await f.CreateClient().GetAsync("/__test/boom?page=2");
        var html = await Body(res);

        Assert.Equal(HttpStatusCode.InternalServerError, res.StatusCode);
        Assert.Contains("k-status__ref", html);
        Assert.Contains("data-copy=", html);
        Assert.Contains("class=\"k-topbar\"", html);
        Assert.Matches(@"<a[^>]*data-error-retry[^>]*href=""/__test/boom\?page=2""|<a[^>]*href=""/__test/boom\?page=2""[^>]*data-error-retry", html);
    }

    private sealed class ThrowingThemeResolver : Kingshot_Utils.Features.Theming.IThemeResolver
    {
        public Task<Kingshot_Utils.Features.Theming.ThemeId> ResolveAsync(Microsoft.AspNetCore.Http.HttpContext ctx, CancellationToken ct) =>
            throw new InvalidOperationException("theme store down");
    }

    [Fact]
    public async Task Error_page_still_renders_in_the_shell_when_the_theme_cannot_be_resolved()
    {
        using var f = new SiteFactory()
            .WithEnvironment("Production")
            .ConfigureTestServices(s =>
            {
                s.AddSingleton<IStartupFilter>(new FailingPagesStartupFilter("page-boom"));
                s.AddControllersWithViews().AddApplicationPart(typeof(ThrowingPostController).Assembly);
                s.AddSingleton<Kingshot_Utils.Features.Theming.IThemeResolver, ThrowingThemeResolver>();
            });

        var res = await f.CreateClient().GetAsync("/__test/boom?page=2");
        var html = await Body(res);

        Assert.Equal(HttpStatusCode.InternalServerError, res.StatusCode);
        Assert.Contains("class=\"k-topbar\"", html);
        Assert.Contains("data-theme=\"auto\"", html);
        Assert.Contains("data-status-page=\"error\"", html);
    }

    [Fact]
    public async Task Gate_page_keeps_hooks()
    {
        using var f = TestSignInStartupFilter.UseTestSignIn(
            new SiteFactory().ConfigureTestServices(s =>
                s.AddControllersWithViews().AddApplicationPart(typeof(GateProbeController).Assembly)
            )
        );
        await EnableSignIn(f);
        await f.Services.GetRequiredService<FeatureAccessStore>().SaveAsync("player.lookup", "signed-in");

        var html = await Body(await new UserSession(f).GetAsync("/__test/gate/lookup"));

        Assert.Contains("k-gate", html);
        Assert.Contains("data-feature-gate=\"signin\"", html);
        Assert.Contains("k-btn", html);
        Assert.DoesNotMatch(@"class=""[^""]*(?<![\w-])kc-", html);
    }

    [Fact]
    public async Task Gate_without_providers_drops_the_link()
    {
        using var f = TestSignInStartupFilter.UseTestSignIn(
            new SiteFactory().ConfigureTestServices(s =>
                s.AddControllersWithViews().AddApplicationPart(typeof(GateProbeController).Assembly)
            )
        );
        await f.Services.GetRequiredService<FeatureAccessStore>().SaveAsync("player.lookup", "signed-in");

        var section = GateSection(await Body(await new UserSession(f).GetAsync("/__test/gate/lookup")));

        Assert.Contains("data-feature-gate=\"signin\"", section);
        Assert.DoesNotContain("href=\"/signin", section);
    }

    [Fact]
    public async Task Plan_gate_links_to_plans()
    {
        using var f = TestSignInStartupFilter.UseTestSignIn(
            new SiteFactory().ConfigureTestServices(s =>
                s.AddControllersWithViews().AddApplicationPart(typeof(GateProbeController).Assembly)
            )
        );
        await f.Services.GetRequiredService<FeatureAccessStore>().SaveAsync("player.lookup", "plan:supporter");

        var html = await Body(await (await UserSession.SignedInAsync(f, SignInFlowTests.Id("Google", "plan-user", name: "Plan"))).GetAsync("/__test/gate/lookup"));

        Assert.Contains("data-feature-gate=\"plan\"", html);
        Assert.Contains("href=\"/plans\"", html);
    }

    private static Task EnableSignIn(SiteFactory f) => SignInFlowTests.EnableAsync(f, "Google");
}

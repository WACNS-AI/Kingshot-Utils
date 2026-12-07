using System.Net;
using System.Text.RegularExpressions;
using Kingshot_Utils.Tests.Accounts;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace Kingshot_Utils.Tests.Advisor;

/// <summary>The advisor is drawn in the v2 shell with v2 components only: no old <c>kc-</c> class, every section a fold, the plan stats and notices from the shared partials.</summary>
public sealed class AdvisorV2MarkupTests
{
    private static SiteFactory NewSite() =>
        TestSignInStartupFilter
            .UseTestSignIn(new SiteFactory())
            .WithConfig("Jobs:Enabled", "false")
            .ConfigureTestServices(services =>
                services.AddSingleton<TimeProvider>(new FakeTimeProvider(new DateTimeOffset(2026, 11, 27, 12, 0, 0, TimeSpan.Zero)))
            );

    [Fact]
    public async Task The_advisor_uses_the_v2_shell_and_components_only()
    {
        using var site = NewSite();
        var player = await UserSession.SignedInAsync(site, SignInFlowTests.Id("Google", "advisor-v2-markup"));
        Assert.Equal(
            HttpStatusCode.Redirect,
            (await AdvisorResultsPinTests.SaveAsync(player, AdvisorResultsPinTests.ChecklistEntries())).StatusCode
        );

        var response = await player.GetAsync("/advisor");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();

        Assert.Contains("k-page-header", html);
        Assert.DoesNotMatch(@"class=""[^""]*(?<![\w-])kc-", html);
        Assert.Contains("class=\"k-card k-card--hero", html);
        Assert.Contains("k-stat__value", html);
        // Fourteen form sections, each a v2 fold.
        Assert.Equal(14, Regex.Matches(html, "<details id=\"advisor-[a-z-]+\" class=\"k-fold\"").Count);
        Assert.Contains("class=\"k-field", html);
    }

    [Fact]
    public async Task A_ticked_box_round_trips_and_unticking_it_saves_false()
    {
        using var site = NewSite();
        var player = await UserSession.SignedInAsync(site, SignInFlowTests.Id("Google", "advisor-v2-check"));
        var box = new Regex("<input(?=[^>]*name=\"Account.BuilderAvailable\")(?=[^>]*type=\"checkbox\")[^>]*>");

        var on = new Dictionary<string, string> { ["Account.BuilderAvailable"] = "true" };
        Assert.Equal(HttpStatusCode.Redirect, (await AdvisorResultsPinTests.SaveAsync(player, on)).StatusCode);
        var html = await (await player.GetAsync("/advisor")).Content.ReadAsStringAsync();
        Assert.Contains("checked", box.Match(html).Value);

        var off = new Dictionary<string, string> { ["Account.BuilderAvailable"] = "false" };
        Assert.Equal(HttpStatusCode.Redirect, (await AdvisorResultsPinTests.SaveAsync(player, off)).StatusCode);
        html = await (await player.GetAsync("/advisor")).Content.ReadAsStringAsync();
        Assert.True(box.IsMatch(html));
        Assert.DoesNotContain("checked", box.Match(html).Value);
    }
}

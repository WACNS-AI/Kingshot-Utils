using Kingshot_Utils.Features.Plans;
using System.Net;
using System.Text.RegularExpressions;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Tests.Accounts;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Access;

public class AdminAccessPageTests
{
    private static string Loc(HttpResponseMessage res) => res.Headers.Location!.ToString();

    [Fact]
    public async Task Lists_all_catalog_features_with_current_audience()
    {
        using var f = new SiteFactory();
        await f.Services.GetRequiredService<FeatureAccessStore>().SaveAsync("player.compare", "plan:supporter");
        var owner = await AdminSession.SignedInAsync(f);

        var html = await (await owner.GetAsync("/admin/access")).Content.ReadAsStringAsync();
        foreach (var feature in FeatureCatalog.All)
        {
            Assert.Contains($"data-feature=\"{feature.Key}\"", html);
        }

        Assert.Equal(FeatureCatalog.All.Count, Regex.Matches(html, "data-feature=\"").Count);
        Assert.Contains("data-current=\"signed-in\"", html);
        Assert.Contains("data-current=\"plan:supporter\"", html);
        Assert.Contains("Player location", html);
    }

    [Fact]
    public async Task Plan_options_listed_by_rank()
    {
        using var f = new SiteFactory();
        var plans = f.Services.GetRequiredService<PlanService>();
        await plans.SaveAsync(new Plan(0, "bronze", "Bronze", null, 5, 100, 5, false, true));
        var owner = await AdminSession.SignedInAsync(f);

        var html = await (await owner.GetAsync("/admin/access")).Content.ReadAsStringAsync();
        var block = html[html.IndexOf("data-feature=\"player.lookup\"", StringComparison.Ordinal)..];
        var everyone = block.IndexOf("value=\"everyone\"", StringComparison.Ordinal);
        var free = block.IndexOf("value=\"plan:free\"", StringComparison.Ordinal);
        var bronze = block.IndexOf("value=\"plan:bronze\"", StringComparison.Ordinal);
        var supporter = block.IndexOf("value=\"plan:supporter\"", StringComparison.Ordinal);
        var ownerOpt = block.IndexOf("value=\"owner\"", StringComparison.Ordinal);
        var off = block.IndexOf("value=\"off\"", StringComparison.Ordinal);
        Assert.True(
            everyone >= 0 && everyone < free && free < bronze && bronze < supporter && supporter < ownerOpt && ownerOpt < off,
            $"{everyone} {free} {bronze} {supporter} {ownerOpt} {off}"
        );
    }

    [Fact]
    public async Task Hidden_plans_are_marked_in_options()
    {
        using var f = new SiteFactory();
        await f.Services.GetRequiredService<PlanService>().SaveAsync(new Plan(0, "secret", "Secret", null, 5, 100, 5, false, false));
        var owner = await AdminSession.SignedInAsync(f);
        var html = await (await owner.GetAsync("/admin/access")).Content.ReadAsStringAsync();
        Assert.Contains("Secret plan or higher (hidden)", html);
        Assert.DoesNotContain("Supporter plan or higher (hidden)", html);
    }

    [Fact]
    public async Task Saves_an_audience_and_redirects()
    {
        using var f = new SiteFactory();
        var owner = await AdminSession.SignedInAsync(f);
        var res = await owner.PostFormAsync(
            "/admin/access",
            "/admin/access/save",
            new() { ["featureKey"] = "kvk.matchups", ["audience"] = "plan:supporter" }
        );
        Assert.Equal("/admin/access?done=saved", Loc(res));
        Assert.Equal("plan:supporter", (await f.Services.GetRequiredService<FeatureAccessStore>().GetAllAsync())["kvk.matchups"]);
        Assert.Contains("data-admin-done=\"saved\"", await (await owner.GetAsync("/admin/access?done=saved")).Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Rejects_unknown_audience()
    {
        using var f = new SiteFactory();
        var owner = await AdminSession.SignedInAsync(f);

        foreach (var bad in new[] { "bogus", "plan:nope", "" })
        {
            var res = await owner.PostFormAsync(
                "/admin/access",
                "/admin/access/save",
                new() { ["featureKey"] = "kvk.matchups", ["audience"] = bad }
            );
            Assert.Equal("/admin/access?error=Audience", Loc(res));
        }

        Assert.Equal("everyone", (await f.Services.GetRequiredService<FeatureAccessStore>().GetAllAsync())["kvk.matchups"]);
        Assert.Contains(
            "data-admin-error=\"Audience\"",
            await (await owner.GetAsync("/admin/access?error=Audience")).Content.ReadAsStringAsync()
        );
        // An arbitrary error code in the query string is not rendered.
        Assert.DoesNotContain(
            "data-admin-error",
            await (await owner.GetAsync("/admin/access?error=%3Cb%3Ex%3C%2Fb%3E")).Content.ReadAsStringAsync()
        );

        var unknown = await owner.PostFormAsync(
            "/admin/access",
            "/admin/access/save",
            new() { ["featureKey"] = "no.such", ["audience"] = "off" }
        );
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }

    [Fact]
    public async Task Requires_owner()
    {
        using var f = TestSignInStartupFilter.UseTestSignIn(new SiteFactory());
        var anon = await new UserSession(f).GetAsync("/admin/access");
        Assert.Equal(HttpStatusCode.Redirect, anon.StatusCode);
        Assert.StartsWith("/signin", Loc(anon));

        var user = await UserSession.SignedInAsync(f, SignInFlowTests.Id("Google", "plain", name: "Plain"));
        var boss = await UserSession.SignedInAsync(f, SignInFlowTests.Id("Google", "boss", name: "Boss"));
        await boss.PostFormAsync("/admin/claim", "/admin/claim", new() { ["password"] = AdminSession.OwnerPassword });
        Assert.Equal(HttpStatusCode.Forbidden, (await user.GetAsync("/admin/access")).StatusCode);
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (
                await user.PostFormAsync("/account", "/admin/access/save", new() { ["featureKey"] = "kvk.matchups", ["audience"] = "off" })
            ).StatusCode
        );
        Assert.Equal("everyone", (await f.Services.GetRequiredService<FeatureAccessStore>().GetAllAsync())["kvk.matchups"]);
    }
}

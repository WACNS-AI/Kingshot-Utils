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
        // The level list runs from closed to open; the "also allow plan" list follows, by plan rank.
        var levels = new[] { "off", "owner", "officer", "verified", "signed-in", "preview", "everyone" }
            .Select(l => block.IndexOf($"value=\"{l}\"", StringComparison.Ordinal))
            .ToList();
        var none = block.IndexOf("name=\"alsoPlan\"", StringComparison.Ordinal);
        var free = block.IndexOf("value=\"free\"", StringComparison.Ordinal);
        var bronze = block.IndexOf("value=\"bronze\"", StringComparison.Ordinal);
        var supporter = block.IndexOf("value=\"supporter\"", StringComparison.Ordinal);
        Assert.True(levels[0] >= 0 && levels.Zip(levels.Skip(1)).All(p => p.First < p.Second), string.Join(",", levels));
        Assert.True(levels[^1] < none && none < free && free < bronze && bronze < supporter, $"{none} {free} {bronze} {supporter}");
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

        // The form posts a level and an optional plan, which the page turns into the grammar.
        var form = await owner.PostFormAsync(
            "/admin/access",
            "/admin/access/save",
            new() { ["featureKey"] = "kvk.matchups", ["level"] = "verified", ["alsoPlan"] = "supporter" }
        );
        Assert.Equal("/admin/access?done=saved", Loc(form));
        Assert.Equal("verified|plan:supporter", (await f.Services.GetRequiredService<FeatureAccessStore>().GetAllAsync())["kvk.matchups"]);
        Assert.Contains("data-admin-done=\"saved\"", await (await owner.GetAsync("/admin/access?done=saved")).Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Rejects_unknown_audience()
    {
        using var f = new SiteFactory();
        var owner = await AdminSession.SignedInAsync(f);

        foreach (var bad in new[] { "bogus", "plan:nope", "", "off|plan:supporter" })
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

    private static string Row(string html, string key)
    {
        var start = html.IndexOf($"data-feature=\"{key}\"", StringComparison.Ordinal);
        Assert.True(start >= 0, key);
        var end = html.IndexOf("data-feature=\"", start + 10, StringComparison.Ordinal);
        return end < 0 ? html[start..] : html[start..end];
    }

    [Fact]
    public async Task Preview_level_is_offered_only_on_previewable_keys()
    {
        using var f = new SiteFactory();
        var owner = await AdminSession.SignedInAsync(f);
        var html = await (await owner.GetAsync("/admin/access")).Content.ReadAsStringAsync();

        Assert.Contains("value=\"preview\"", Row(html, "player.lookup"));
        Assert.Contains("data-feature-previewable", Row(html, "player.lookup"));
        Assert.DoesNotContain("value=\"preview\"", Row(html, "player.compare"));
        Assert.DoesNotContain("data-feature-previewable", Row(html, "player.compare"));

        // A key that is not previewable refuses the level when posted by hand.
        var res = await owner.PostFormAsync("/admin/access", "/admin/access/save", new() { ["featureKey"] = "player.compare", ["level"] = "preview" });
        Assert.Equal("/admin/access?error=Audience", Loc(res));
        var ok = await owner.PostFormAsync("/admin/access", "/admin/access/save", new() { ["featureKey"] = "player.lookup", ["level"] = "preview" });
        Assert.Equal("/admin/access?done=saved", Loc(ok));
        Assert.Equal("preview", (await f.Services.GetRequiredService<FeatureAccessStore>().GetAllAsync())["player.lookup"]);
    }

    [Fact]
    public async Task Rows_show_the_group_tag_and_the_sensitive_badge()
    {
        using var f = new SiteFactory();
        var owner = await AdminSession.SignedInAsync(f);
        var html = await (await owner.GetAsync("/admin/access")).Content.ReadAsStringAsync();

        Assert.Contains("data-feature-group-tag=\"Intel\"", Row(html, "player.shield-burn"));
        Assert.Contains("data-feature-group-tag=\"KvK\"", Row(html, "kvk.shield-status"));
        foreach (var key in new[] { "player.shield-burn", "alliance.shield-burn", "kvk.shield-status", "player.location" })
        {
            Assert.Contains("data-feature-sensitive", Row(html, key));
        }

        Assert.DoesNotContain("data-feature-sensitive", Row(html, "player.lookup"));
        Assert.Equal(FeatureCatalog.All.Count(x => x.Sensitivity != FeatureSensitivity.None), Regex.Matches(html, "data-feature-sensitive").Count);
        Assert.Contains("Player shield and burn status", Row(html, "player.shield-burn"));
    }

    [Fact]
    public async Task Effective_for_shows_the_gate_of_a_signed_out_signed_in_and_verified_visitor()
    {
        using var f = new SiteFactory();
        var store = f.Services.GetRequiredService<FeatureAccessStore>();
        await store.SaveAsync("player.compare", "verified|plan:supporter");
        await store.SaveAsync("player.lookup", "preview");
        await store.SaveAsync("alliance.compare", "officer");
        var owner = await AdminSession.SignedInAsync(f);
        var html = await (await owner.GetAsync("/admin/access")).Content.ReadAsStringAsync();

        string Gates(string key) => string.Join(",", Regex.Matches(Row(html, key), "data-effective-gate=\"([A-Za-z]+)\"").Select(m => m.Groups[1].Value));
        Assert.Equal("NeedsSignIn,NeedsLink,Allowed", Gates("player.compare"));
        Assert.Equal("Preview,Allowed,Allowed", Gates("player.lookup"));
        Assert.Equal("NeedsSignIn,NeedsLink,NeedsRole", Gates("alliance.compare"));
        Assert.Equal("Allowed,Allowed,Allowed", Gates("kvk.matchups"));
        Assert.Equal("Hidden,Hidden,Hidden", Gates("history.quiet"));
    }

    [Fact]
    public async Task A_stored_audience_that_cannot_be_read_shows_red_and_owner_only()
    {
        using var f = new SiteFactory();
        await f.Services.GetRequiredService<Kingshot_Utils.Data.IMySqlDb>()
            .ExecuteAsync("INSERT INTO feature_access (feature_key, audience, updated_utc) VALUES ('player.compare', 'nonsense', UTC_TIMESTAMP(6))");
        var owner = await AdminSession.SignedInAsync(f);
        var html = await (await owner.GetAsync("/admin/access")).Content.ReadAsStringAsync();
        var row = Row(html, "player.compare");
        Assert.Contains("data-valid=\"false\"", row);
        Assert.Contains("owner only", row);
        Assert.Contains("data-effective-gate=\"Hidden\"", row);
    }

    [Fact]
    public async Task Bulk_action_moves_the_three_shield_keys_together_and_can_be_refused()
    {
        using var f = new SiteFactory();
        var owner = await AdminSession.SignedInAsync(f);
        var store = f.Services.GetRequiredService<FeatureAccessStore>();
        var html = await (await owner.GetAsync("/admin/access")).Content.ReadAsStringAsync();
        Assert.Contains("data-bulk-sensitive", html);

        var res = await owner.PostFormAsync("/admin/access", "/admin/access/bulk-sensitive", new() { ["level"] = "verified", ["alsoPlan"] = "supporter" });
        Assert.Equal("/admin/access?done=bulk", Loc(res));
        var all = await store.GetAllAsync();
        Assert.Equal("verified|plan:supporter", all["player.shield-burn"]);
        Assert.Equal("verified|plan:supporter", all["alliance.shield-burn"]);
        Assert.Equal("verified|plan:supporter", all["kvk.shield-status"]);
        Assert.Equal("signed-in", all["player.location"]);

        var bad = await owner.PostFormAsync("/admin/access", "/admin/access/bulk-sensitive", new() { ["level"] = "preview" });
        Assert.Equal("/admin/access?error=Audience", Loc(bad));
        Assert.Equal("verified|plan:supporter", (await store.GetAllAsync())["player.shield-burn"]);
    }

    [Fact]
    public async Task A_legacy_plan_audience_shows_as_owner_plus_that_plan()
    {
        using var f = new SiteFactory();
        await f.Services.GetRequiredService<FeatureAccessStore>().SaveAsync("kvk.matchups", "plan:supporter");
        var owner = await AdminSession.SignedInAsync(f);
        var html = await (await owner.GetAsync("/admin/access")).Content.ReadAsStringAsync();
        var row = Row(html, "kvk.matchups");
        Assert.Contains("data-current=\"plan:supporter\"", row);
        Assert.Matches("<option value=\"owner\" selected", row);
        Assert.Matches("<option value=\"supporter\" selected", row);
        Assert.Equal("NeedsSignIn,NeedsPlan,NeedsPlan", string.Join(",", Regex.Matches(row, "data-effective-gate=\"([A-Za-z]+)\"").Select(m => m.Groups[1].Value)));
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

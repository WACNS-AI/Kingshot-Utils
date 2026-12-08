using System.Net;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Accounts;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Access;

/// <summary>The owner's switch that hides the whole site behind sign-in (SiteSettings.RequireSignIn).</summary>
public class RequireSignInTests
{
    private static HttpClient Anonymous(SiteFactory f) =>
        f.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private static async Task TurnOn(SiteFactory f)
    {
        var settings = f.Services.GetRequiredService<ISiteSettingsService>();
        await settings.SaveAsync((await settings.GetAsync()) with { RequireSignIn = true });
    }

    private static async Task<HttpResponseMessage> GetAsync(HttpClient client, string url, params (string Name, string Value)[] headers)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        foreach (var (name, value) in headers)
            req.Headers.TryAddWithoutValidation(name, value);
        return await client.SendAsync(req);
    }

    [Fact]
    public async Task Appearance_stays_open_to_everyone_so_the_sign_in_page_can_change_theme_and_language()
    {
        using var f = new SiteFactory();
        await TurnOn(f);

        using var res = await GetAsync(Anonymous(f), "/appearance");

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var html = await res.Content.ReadAsStringAsync();
        Assert.Contains("action=\"/theme\"", html);
        Assert.Contains("action=\"/language/set\"", html);
    }

    [Fact]
    public void Off_by_default() => Assert.False(new SiteSettings().RequireSignIn);

    [Fact]
    public async Task Off_leaves_pages_open_to_anonymous_visitors()
    {
        using var f = new SiteFactory();
        var client = Anonymous(f);
        foreach (var url in new[] { "/", "/kingdoms", "/plans" })
        {
            var res = await GetAsync(client, url);
            Assert.True(res.StatusCode == HttpStatusCode.OK, $"{url}: {(int)res.StatusCode}");
        }

        Assert.False((await GetAsync(client, "/signin")).Headers.Contains("X-Robots-Tag"));
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/intel")]
    [InlineData("/players/183828662")]
    [InlineData("/alliances/1241/ABC")]
    [InlineData("/kingdoms")]
    [InlineData("/plans")]
    public async Task On_sends_anonymous_page_requests_to_sign_in_with_return_url(string url)
    {
        using var f = new SiteFactory();
        await TurnOn(f);

        var res = await GetAsync(Anonymous(f), url, ("Accept", "text/html,application/xhtml+xml,*/*;q=0.8"));

        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.Equal("/signin?returnUrl=" + Uri.EscapeDataString(url), res.Headers.Location!.ToString());
    }

    [Fact]
    public async Task On_serves_share_cards_as_the_default_image_only()
    {
        using var f = new SiteFactory();
        var features = f.Services.GetRequiredService<Kingshot_Utils.Features.Access.FeatureAccessStore>();
        await features.SaveAsync("player.lookup", Kingshot_Utils.Features.Access.Audiences.Everyone);
        var db = f.Services.GetRequiredService<Kingshot_Utils.Data.IMySqlDb>();
        await db.ExecuteAsync("INSERT INTO search_players (governor_id, uid, nick_name, kid, alliance_tag, power, updated_utc) VALUES (7, 70, 'Nova', 12, 'ABC', 123400000, UTC_TIMESTAMP())");
        var client = Anonymous(f);
        var open = await (await GetAsync(client, "/og/player/7.png")).Content.ReadAsByteArrayAsync();

        await TurnOn(f);
        var res = await GetAsync(client, "/og/player/7.png");
        var hidden = await res.Content.ReadAsByteArrayAsync();

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("image/png", res.Content.Headers.ContentType?.MediaType);
        Assert.NotEqual(open, hidden); // the drawn card is not served
        Assert.Equal(File.ReadAllBytes(Path.Combine(Kingshot_Utils.Tests.Features.SiteCssTests.RepoRoot(), "Kingshot-Utils", "wwwroot", "img", "k", "og-default.png")), hidden);
    }

    [Fact]
    public async Task On_answers_script_requests_with_401()
    {
        using var f = new SiteFactory();
        await TurnOn(f);
        var client = Anonymous(f);

        var suggest = await GetAsync(client, "/intel/suggest?q=ab", ("X-Requested-With", "fetch"));
        Assert.Equal(HttpStatusCode.Unauthorized, suggest.StatusCode);
        Assert.Null(suggest.Headers.Location);

        var json = await GetAsync(client, "/kingdoms", ("Accept", "application/json"));
        Assert.Equal(HttpStatusCode.Unauthorized, json.StatusCode);
    }

    [Theory]
    [InlineData("/signin")]
    [InlineData("/privacy")]
    [InlineData("/privacy/delete-data")]
    [InlineData("/privacy/remove-player")]
    [InlineData("/admin/login")]
    [InlineData("/Home/Error")]
    [InlineData("/site.webmanifest")]
    [InlineData("/sw.js")]
    [InlineData("/offline")]
    [InlineData("/css/app.css")]
    [InlineData("/img/k/og-default.png")]
    [InlineData("/favicon.ico")]
    public async Task On_keeps_sign_in_and_public_pages_reachable(string url)
    {
        using var f = new SiteFactory();
        await TurnOn(f);

        var res = await GetAsync(Anonymous(f), url);

        Assert.True(res.StatusCode == HttpStatusCode.OK, $"{url}: {(int)res.StatusCode}");
    }

    [Fact]
    public async Task On_status_pages_keep_their_code_and_render()
    {
        using var f = new SiteFactory();
        await TurnOn(f);

        var res = await GetAsync(Anonymous(f), "/status/404");

        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
        Assert.Contains("<header class=\"k-topbar\">", await res.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task On_marks_the_sign_in_page_noindex()
    {
        using var f = new SiteFactory();
        await TurnOn(f);

        var res = await GetAsync(Anonymous(f), "/signin");

        Assert.Equal("noindex", Assert.Single(res.Headers.GetValues("X-Robots-Tag")));
    }

    [Fact]
    public async Task On_lets_a_signed_in_user_through()
    {
        using var f = TestSignInStartupFilter.UseTestSignIn(new SiteFactory());
        await TurnOn(f);
        var user = await UserSession.SignedInAsync(f, SignInFlowTests.Id("Google", "member", name: "Member"));

        foreach (var url in new[] { "/", "/kingdoms", "/intel", "/plans" })
        {
            var res = await user.GetAsync(url);
            Assert.True(res.StatusCode == HttpStatusCode.OK, $"{url}: {(int)res.StatusCode}");
        }
    }

    [Fact]
    public async Task On_lets_the_owner_through_and_the_owner_can_switch_it_off()
    {
        using var f = new SiteFactory();
        await TurnOn(f);
        var owner = await AdminSession.SignedInAsync(f);

        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync("/")).StatusCode);
        Assert.Contains("data-require-signin=\"on\"", await (await owner.GetAsync("/admin/access")).Content.ReadAsStringAsync());

        var res = await owner.PostFormAsync("/admin/access", "/admin/access/sign-in", new() { ["requireSignIn"] = "false" });

        Assert.Equal("/admin/access?done=signin-off", res.Headers.Location!.ToString());
        Assert.False((await f.Services.GetRequiredService<ISiteSettingsService>().GetAsync()).RequireSignIn);
        Assert.Equal(HttpStatusCode.OK, (await GetAsync(Anonymous(f), "/")).StatusCode);
    }

    [Fact]
    public async Task Admin_toggle_saves_and_is_audited()
    {
        using var f = new SiteFactory();
        var owner = await AdminSession.SignedInAsync(f);
        var page = await (await owner.GetAsync("/admin/access")).Content.ReadAsStringAsync();
        Assert.Contains("data-require-signin=\"off\"", page);
        Assert.Contains("action=\"/admin/access/sign-in\"", page);

        var res = await owner.PostFormAsync("/admin/access", "/admin/access/sign-in", new() { ["requireSignIn"] = "true" });

        Assert.Equal("/admin/access?done=signin-on", res.Headers.Location!.ToString());
        Assert.True((await f.Services.GetRequiredService<ISiteSettingsService>().GetAsync()).RequireSignIn);
        Assert.Contains(
            "data-admin-done=\"signin-on\"",
            await (await owner.GetAsync("/admin/access?done=signin-on")).Content.ReadAsStringAsync()
        );
        var audit = await (await owner.GetAsync("/admin/audit")).Content.ReadAsStringAsync();
        Assert.Contains("admin.access.save-sign-in", audit);
    }

    [Fact]
    public async Task Toggle_requires_the_owner()
    {
        using var f = TestSignInStartupFilter.UseTestSignIn(new SiteFactory());
        var boss = await UserSession.SignedInAsync(f, SignInFlowTests.Id("Google", "boss", name: "Boss"));
        await boss.PostFormAsync("/admin/claim", "/admin/claim", new() { ["password"] = AdminSession.OwnerPassword });
        var user = await UserSession.SignedInAsync(f, SignInFlowTests.Id("Google", "plain", name: "Plain"));

        var res = await user.PostFormAsync("/account", "/admin/access/sign-in", new() { ["requireSignIn"] = "true" });

        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
        Assert.False((await f.Services.GetRequiredService<ISiteSettingsService>().GetAsync()).RequireSignIn);
    }
}

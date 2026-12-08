using System.Net;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Accounts;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Access;

/// <summary>
/// The preview of a signed-out visitor on the real pages, with and without the sign-in wall. Needs the test database (CI):
/// the access store, site settings and the signed-in session are real.
/// </summary>
public class PreviewPagesTests
{
    private static HttpClient Anonymous(SiteFactory f) =>
        f.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private static async Task Wall(SiteFactory f, bool on)
    {
        var settings = f.Services.GetRequiredService<ISiteSettingsService>();
        await settings.SaveAsync((await settings.GetAsync()) with { RequireSignIn = on });
    }

    private static Task Audience(SiteFactory f, string key, string audience) =>
        f.Services.GetRequiredService<FeatureAccessStore>().SaveAsync(key, audience);

    private static async Task<HttpResponseMessage> PageAsync(HttpClient c, string url)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.TryAddWithoutValidation("Accept", "text/html,application/xhtml+xml,*/*;q=0.8");
        return await c.SendAsync(req);
    }

    [Fact]
    public async Task Behind_the_wall_a_previewable_page_at_preview_shows_the_preview_with_noindex()
    {
        using var f = new SiteFactory();
        await Wall(f, true);
        await Audience(f, "kvk.matchups", "preview");

        var res = await PageAsync(Anonymous(f), "/kvk/matchups");
        var html = await res.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains("data-preview", html);
        Assert.Contains("Preview. Sign in to see everything.", html);
        Assert.Contains("data-preview-panel", html);
        Assert.Equal("noindex", res.Headers.GetValues("X-Robots-Tag").Single());
    }

    [Fact]
    public async Task Behind_the_wall_a_player_link_not_in_our_records_previews_without_a_fetch()
    {
        using var f = new SiteFactory();
        await Wall(f, true);
        await Audience(f, "player.lookup", "preview");

        var res = await PageAsync(Anonymous(f), "/players/12345678");
        var html = await res.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains("data-preview", html);
        Assert.Contains("data-preview-not-stored", html); // nothing stored for 7, and nothing was fetched
        Assert.Contains("data-preview-panel", html);
    }

    [Fact]
    public async Task Behind_the_wall_other_actions_under_the_same_key_stay_walled()
    {
        using var f = new SiteFactory();
        await Wall(f, true);
        await Audience(f, "player.lookup", "preview");
        await Audience(f, "events.signups", "preview");

        // The old /players search pages are legacy redirects to /intel now (S3-c2); My sign-ups is a non-previewable action under a preview key.
        foreach (var url in new[] { "/players/compare?ids=1,2", "/sign-ups/mine" })
        {
            var res = await PageAsync(Anonymous(f), url);
            Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
            Assert.StartsWith("/signin?returnUrl=", res.Headers.Location!.ToString());
        }
    }

    [Fact]
    public async Task Without_the_wall_other_actions_under_a_preview_key_get_the_sign_in_notice_not_the_full_action()
    {
        using var f = new SiteFactory();
        await Audience(f, "events.signups", "preview");

        var res = await PageAsync(Anonymous(f), "/sign-ups/mine");
        var html = await res.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains("data-feature-gate=\"signin\"", html);
        Assert.DoesNotContain("data-preview", html);
    }

    [Fact]
    public async Task Behind_the_wall_a_key_at_signed_in_still_redirects_to_sign_in()
    {
        using var f = new SiteFactory();
        await Wall(f, true);
        await Audience(f, "kvk.matchups", "signed-in");

        var res = await PageAsync(Anonymous(f), "/kvk/matchups");

        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
    }

    [Fact]
    public async Task A_signed_in_visitor_never_gets_the_preview()
    {
        using var f = TestSignInStartupFilter.UseTestSignIn(new SiteFactory());
        await Audience(f, "kvk.matchups", "preview");
        var user = await UserSession.SignedInAsync(f, SignInFlowTests.Id("Google", "preview-user", name: "Preview"));

        var html = await (await user.GetAsync("/kvk/matchups")).Content.ReadAsStringAsync();

        Assert.DoesNotContain("data-preview", html);
    }

    [Fact]
    public async Task Behind_the_wall_a_preview_key_serves_the_real_share_card()
    {
        using var f = new SiteFactory();
        await Audience(f, "player.lookup", "everyone");
        var db = f.Services.GetRequiredService<Kingshot_Utils.Data.IMySqlDb>();
        await db.ExecuteAsync("INSERT INTO search_players (governor_id, uid, nick_name, kid, alliance_tag, power, updated_utc) VALUES (7, 70, 'Nova', 12, 'ABC', 123400000, UTC_TIMESTAMP())");
        var client = Anonymous(f);
        var open = await (await client.GetAsync("/og/player/7.png")).Content.ReadAsByteArrayAsync();

        await Wall(f, true);
        await Audience(f, "player.lookup", "preview");
        var previewed = await (await client.GetAsync("/og/player/7.png")).Content.ReadAsByteArrayAsync();
        await Audience(f, "player.lookup", "signed-in");
        var walled = await (await client.GetAsync("/og/player/7.png")).Content.ReadAsByteArrayAsync();

        Assert.Equal(open, previewed);
        Assert.NotEqual(open, walled);
    }
}

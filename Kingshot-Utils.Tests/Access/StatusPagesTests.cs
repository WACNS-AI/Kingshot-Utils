using System.Net;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Access;

/// <summary>Friendly 429 (live-API rate limit) and 404 (unmatched route) pages inside the site layout.</summary>
public class StatusPagesTests
{
    private const string ArabicCookie = ".AspNetCore.Culture=c%3Dar%7Cuic%3Dar";

    private static async Task<(HttpResponseMessage Res, string Html)> GetAsync(HttpClient client, string url, bool arabic = false)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        if (arabic)
            req.Headers.Add("Cookie", ArabicCookie);
        var res = await client.SendAsync(req);
        return (res, await res.Content.ReadAsStringAsync());
    }

    private static async Task SavePermits(SiteFactory f, int permits, int? homeKid = null, string? homeTag = null) =>
        await f
            .Services.GetRequiredService<ISiteSettingsService>()
            .SaveAsync(
                new SiteSettings
                {
                    PerIpPermitsPerMinute = permits,
                    HomeKingdomId = homeKid,
                    HomeAllianceTag = homeTag,
                }
            );

    [Fact]
    public void Default_per_ip_permits_is_60()
    {
        Assert.Equal(60, new SiteSettings().PerIpPermitsPerMinute);
        Assert.Equal(60, SiteSettings.DefaultPerIpPermitsPerMinute);
    }

    [Theory]
    [InlineData(false, "The site has used up its data allowance for now.", "lang=\"en\"")]
    [InlineData(true, "استهلك الموقع", "dir=\"rtl\"")]
    public async Task Rate_limited_request_renders_429_inside_the_layout(bool arabic, string message, string htmlAttr)
    {
        using var f = new SiteFactory();
        await SavePermits(f, 1);
        var client = f.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        // An id the profile cannot read spends a permit and costs no API call (it goes on to the search page).
        Assert.Equal(HttpStatusCode.Redirect, (await GetAsync(client, "/players/1", arabic)).Res.StatusCode);

        var (res, html) = await GetAsync(client, "/players/1", arabic);

        Assert.Equal(HttpStatusCode.TooManyRequests, res.StatusCode);
        Assert.True(res.Headers.Contains("Retry-After"));
        Assert.True(int.Parse(res.Headers.GetValues("Retry-After").Single()) > 0);
        Assert.Equal("text/html", res.Content.Headers.ContentType!.MediaType);
        Assert.Contains("class=\"k-topbar\"", html);
        Assert.Contains("class=\"k-tabbar\"", html);
        Assert.Contains("data-status-page=\"429\"", html);
        Assert.Contains(htmlAttr, html);
        Assert.Contains("data-problem=\"QuotaExhausted\"", html);
        Assert.Contains(message, html);
    }

    [Fact]
    public async Task Suggestion_requests_do_not_spend_the_live_api_allowance()
    {
        using var f = new SiteFactory();
        await SavePermits(f, 1);
        using var client = f.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        Assert.Equal(HttpStatusCode.OK, (await GetAsync(client, "/intel/suggest?q=ab")).Res.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await GetAsync(client, "/intel/suggest?q=ab&type=alliances")).Res.StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await GetAsync(client, "/players/1")).Res.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await GetAsync(client, "/players/1")).Res.StatusCode);
    }

    [Fact]
    public async Task Unconfigured_home_is_never_rate_limited()
    {
        using var f = new SiteFactory();
        await SavePermits(f, 1);
        var client = f.CreateClient();
        for (var i = 0; i < 5; i++)
            Assert.Equal(HttpStatusCode.OK, (await GetAsync(client, "/")).Res.StatusCode);
    }

    [Fact]
    // S9-c: Home reads stored data only (no game-API call), so it is out of the live-API limiter; the global limiter still covers it.
    public async Task Configured_home_does_not_spend_the_live_api_allowance()
    {
        var fake = new FakeMightPulseClient();
        fake.Kingdom.Returns(new KingdomDetailDto());
        using var f = new SiteFactory().ConfigureTestServices(s => s.AddSingleton<IMightPulseClient>(fake));
        await SavePermits(f, 1, 42, null);
        var client = f.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await GetAsync(client, "/")).Res.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await GetAsync(client, "/")).Res.StatusCode);
    }

    [Theory]
    [InlineData(false, "Page not found", "lang=\"en\"")]
    [InlineData(true, "الصفحة غير موجودة", "dir=\"rtl\"")]
    public async Task Unmatched_route_renders_localized_404_inside_the_layout(bool arabic, string title, string htmlAttr)
    {
        using var f = new SiteFactory();
        var (res, html) = await GetAsync(f.CreateClient(), "/no/such/page/here", arabic);

        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
        Assert.Contains("class=\"k-topbar\"", html);
        Assert.Contains("class=\"k-tabbar\"", html);
        Assert.Contains(htmlAttr, html);
        Assert.Contains(title, html);
        Assert.Contains("data-status-page=\"404\"", html);
    }

    [Fact]
    public async Task The_404_page_links_home_and_to_players_with_plain_paths()
    {
        using var f = new SiteFactory();
        var (_, html) = await GetAsync(f.CreateClient(), "/no/such/page/here");
        var actions = html[html.IndexOf("k-status__actions", StringComparison.Ordinal)..];
        actions = actions[..actions.IndexOf("</div>", StringComparison.Ordinal)];

        Assert.Contains("href=\"/\"", actions);
        Assert.Contains("href=\"/players\"", actions);
        Assert.DoesNotContain("~", actions);
    }

    [Fact]
    public async Task Missing_static_file_stays_a_bare_404()
    {
        using var f = new SiteFactory();
        var (res, html) = await GetAsync(f.CreateClient(), "/css/does-not-exist.css");

        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
        Assert.DoesNotContain("k-topbar", html);
    }

    [Fact]
    public async Task Controller_404_with_its_own_body_is_left_alone()
    {
        var fake = new FakeMightPulseClient();
        fake.Kingdom.Returns(MightPulseStatus.NotFound);
        using var f = new SiteFactory().ConfigureTestServices(s => s.AddSingleton<IMightPulseClient>(fake));
        var (res, html) = await GetAsync(f.CreateClient(), "/kingdoms/5");

        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
        Assert.Contains("data-problem=\"NotFound\"", html);
        Assert.DoesNotContain("data-status-page=\"404\"", html);
    }
}

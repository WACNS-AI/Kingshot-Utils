using System.Net;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Access;

public class GlobalRateLimitTests
{
    private static async Task SetGlobalLimitAsync(SiteFactory f, int permits) =>
        await f.Services.GetRequiredService<ISiteSettingsService>().SaveAsync(new SiteSettings { GlobalPerIpPermitsPerMinute = permits });

    [Fact]
    public async Task A_flood_from_one_address_is_refused_with_429()
    {
        using var f = new SiteFactory();
        await SetGlobalLimitAsync(f, 60);
        var client = f.CreateClient();

        var statuses = new List<HttpStatusCode>();
        HttpResponseMessage? last = null;
        for (var i = 0; i < 61; i++)
        {
            last = await client.GetAsync("/privacy");
            statuses.Add(last.StatusCode);
        }

        Assert.Equal(60, statuses.Count(s => s == HttpStatusCode.OK));
        Assert.Equal(HttpStatusCode.TooManyRequests, last!.StatusCode);
        Assert.True(last.Headers.Contains("Retry-After"));
        // The refused visitor gets the site's 429 page, not a bodiless response.
        Assert.Contains("data-status-page=\"429\"", await last.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task A_lowered_limit_applies_to_the_same_visitor_at_once()
    {
        using var f = new SiteFactory();
        await SetGlobalLimitAsync(f, 600);
        var client = f.CreateClient();
        for (var i = 0; i < 10; i++)
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/privacy")).StatusCode);

        // The owner lowers the limit. The same visitor is now held to 60 a minute at once, not to the old 600 for the rest of the window.
        await SetGlobalLimitAsync(f, 60);
        for (var i = 0; i < 60; i++)
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/privacy")).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.GetAsync("/privacy")).StatusCode);
    }

    [Fact]
    public async Task A_404_costs_one_permit()
    {
        using var f = new SiteFactory();
        await SetGlobalLimitAsync(f, 60);
        var client = f.CreateClient();

        // 30 misses and 30 pages make 60 permits. If a miss cost two (the status page re-running the limiter), the pages would be refused.
        for (var i = 0; i < 30; i++)
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/no-such-page-{i}")).StatusCode);
        for (var i = 0; i < 30; i++)
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/privacy")).StatusCode);
    }

    [Fact]
    public async Task An_extension_on_a_page_address_is_still_counted()
    {
        using var f = new SiteFactory();
        await SetGlobalLimitAsync(f, 60);
        var client = f.CreateClient();

        // The extension exemption covers static files only: this address is a page route, so it is counted.
        for (var i = 0; i < 60; i++)
            await client.GetAsync("/Home/Index/photo.png");

        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.GetAsync("/Home/Index/photo.png")).StatusCode);
    }

    [Fact]
    public async Task Typing_the_429_page_address_is_still_counted()
    {
        using var f = new SiteFactory();
        await SetGlobalLimitAsync(f, 60);
        var client = f.CreateClient();

        // The status page itself is exempt only when the pipeline re-runs it; a visitor who types the address is counted.
        for (var i = 0; i < 60; i++)
            await client.GetAsync("/status/429");

        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.GetAsync("/privacy")).StatusCode);
    }

    [Fact]
    public async Task Static_files_are_not_counted()
    {
        using var f = new SiteFactory();
        await SetGlobalLimitAsync(f, 60);
        var client = f.CreateClient();

        for (var i = 0; i < 200; i++)
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/css/site.css")).StatusCode);
    }

    [Fact]
    public async Task A_signed_in_owner_is_not_counted()
    {
        using var f = new SiteFactory();
        await SetGlobalLimitAsync(f, 60);
        var owner = await AdminSession.SignedInAsync(f);

        for (var i = 0; i < 70; i++)
            Assert.NotEqual(HttpStatusCode.TooManyRequests, (await owner.GetAsync("/admin/settings")).StatusCode);
    }
}

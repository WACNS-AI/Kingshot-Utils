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

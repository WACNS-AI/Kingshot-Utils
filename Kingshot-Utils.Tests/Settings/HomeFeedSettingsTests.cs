using System.Net;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Settings;

public class HomeFeedSettingsTests
{
    private static Task<SiteSettings> Settings(SiteFactory f) => f.Services.GetRequiredService<ISiteSettingsService>().GetAsync();

    private static Dictionary<string, string> ValidForm(Dictionary<string, string>? overrides = null)
    {
        var form = new Dictionary<string, string>
        {
            ["Items"] = "8",
            ["WatchScan"] = "12",
            ["MinChangePercent"] = "2.5",
            ["CacheMinutes"] = "0",
            ["ClaimMaxCodes"] = "5",
        };
        foreach (var (k, v) in overrides ?? new())
            form[k] = v;
        return form;
    }

    [Fact]
    public void Defaults_are_6_10_3_10_10()
    {
        var s = new SiteSettings();

        Assert.Equal(6, s.HomeFeedItems);
        Assert.Equal(10, s.HomeFeedWatchScan);
        Assert.Equal(3, s.HomeFeedMinChangePercent);
        Assert.Equal(10, s.HomeFeedCacheMinutes);
        Assert.Equal(10, s.HomeClaimMaxCodes);
    }

    [Fact]
    public async Task Owner_can_save_valid_values()
    {
        using var f = new SiteFactory();
        var owner = await AdminSession.SignedInAsync(f);

        var res = await owner.PostFormAsync("/admin", "/admin/home-feed", ValidForm());

        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        var s = await Settings(f);
        Assert.Equal(8, s.HomeFeedItems);
        Assert.Equal(12, s.HomeFeedWatchScan);
        Assert.Equal(2.5, s.HomeFeedMinChangePercent);
        Assert.Equal(0, s.HomeFeedCacheMinutes);
        Assert.Equal(5, s.HomeClaimMaxCodes);
    }

    [Theory]
    [InlineData("Items", "2")]
    [InlineData("Items", "16")]
    [InlineData("WatchScan", "0")]
    [InlineData("MinChangePercent", "0.1")]
    [InlineData("CacheMinutes", "121")]
    [InlineData("ClaimMaxCodes", "31")]
    public async Task Out_of_range_values_are_refused_and_nothing_is_saved(string field, string value)
    {
        using var f = new SiteFactory();
        var owner = await AdminSession.SignedInAsync(f);
        var before = await Settings(f);

        var res = await owner.PostFormAsync("/admin", "/admin/home-feed", ValidForm(new() { [field] = value }));

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains("HomeFeedRange", await res.Content.ReadAsStringAsync());
        var after = await Settings(f);
        Assert.Equal(before.HomeFeedItems, after.HomeFeedItems);
        Assert.Equal(before.HomeFeedWatchScan, after.HomeFeedWatchScan);
        Assert.Equal(before.HomeFeedMinChangePercent, after.HomeFeedMinChangePercent);
        Assert.Equal(before.HomeFeedCacheMinutes, after.HomeFeedCacheMinutes);
        Assert.Equal(before.HomeClaimMaxCodes, after.HomeClaimMaxCodes);
    }

    [Fact]
    public async Task Missing_value_is_refused_and_nothing_is_saved()
    {
        using var f = new SiteFactory();
        var owner = await AdminSession.SignedInAsync(f);
        var form = ValidForm();
        form.Remove("Items");

        var res = await owner.PostFormAsync("/admin", "/admin/home-feed", form);

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains("HomeFeedRange", await res.Content.ReadAsStringAsync());
        Assert.Equal(6, (await Settings(f)).HomeFeedItems);
    }

    [Fact]
    public async Task Anonymous_post_is_redirected_to_login()
    {
        using var f = new SiteFactory();
        var anonymous = new AdminSession(f);

        var res = await anonymous.Client.PostAsync("/admin/home-feed", new FormUrlEncodedContent(ValidForm()));

        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.Equal("/signin", res.Headers.Location!.OriginalString.Split('?')[0]);
        Assert.Contains("returnUrl=%2Fadmin%2Fhome-feed", res.Headers.Location.OriginalString);
        Assert.Equal(6, (await Settings(f)).HomeFeedItems);
    }
}

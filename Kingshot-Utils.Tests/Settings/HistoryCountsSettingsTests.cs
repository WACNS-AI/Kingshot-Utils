using System.Net;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Settings;

public class HistoryCountsSettingsTests
{
    // The form's home alliance is looked up, so the site answers for it.
    private static SiteFactory NewSite()
    {
        var fake = new FakeMightPulseClient();
        fake.Alliance.Returns(new AllianceDto { Tag = "ABC" });
        return new SiteFactory().ConfigureTestServices(s => s.AddSingleton<IMightPulseClient>(fake));
    }

    private static Task<SiteSettings> Settings(SiteFactory f) => f.Services.GetRequiredService<ISiteSettingsService>().GetAsync();

    private static Dictionary<string, string> Form(string? seconds = null)
    {
        var form = new Dictionary<string, string>
        {
            ["HomeKingdomId"] = "42",
            ["HomeAllianceTag"] = "ABC",
            ["SiteName"] = "Test Realm",
            ["Banner"] = "",
            ["EnabledCultures"] = "en, ar",
            ["DefaultCulture"] = "ar",
            ["InteractiveDailyReserve"] = "2500",
            ["PerIpPermitsPerMinute"] = "12",
            ["AutoRefreshAgeHours"] = "24",
            ["HomeScoresRefreshMinutes"] = "5",
            ["HomeDataRefreshMinutes"] = "60",
            ["RefreshLogRetentionDays"] = "30",
            ["OverviewWindowHours"] = "24",
        };
        if (seconds is not null)
            form["HistoryCountsCacheSeconds"] = seconds;
        return form;
    }

    [Fact]
    public void Default_is_five_minutes_and_the_range_is_0_to_3600()
    {
        Assert.Equal(300, new SiteSettings().HistoryCountsCacheSeconds);
        Assert.Equal(0, SiteSettings.MinHistoryCountsCacheSeconds);
        Assert.Equal(3600, SiteSettings.MaxHistoryCountsCacheSeconds);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("45")]
    [InlineData("3600")]
    public async Task Valid_values_persist_from_the_admin_form(string value)
    {
        using var f = NewSite();
        var owner = await AdminSession.SignedInAsync(f);

        var res = await owner.PostFormAsync("/admin/settings", "/admin/settings", Form(value));

        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.Equal(int.Parse(value), (await Settings(f)).HistoryCountsCacheSeconds);
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("3601")]
    public async Task Out_of_range_values_are_rejected_and_not_persisted(string value)
    {
        using var f = NewSite();
        var owner = await AdminSession.SignedInAsync(f);

        var res = await owner.PostFormAsync("/admin/settings", "/admin/settings", Form(value));

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains("data-admin-error=\"HistoryCountsCacheSecondsRange\"", await res.Content.ReadAsStringAsync());
        Assert.Equal(300, (await Settings(f)).HistoryCountsCacheSeconds);
    }

    [Fact]
    public async Task Omitted_field_keeps_the_stored_value()
    {
        using var f = NewSite();
        var service = f.Services.GetRequiredService<ISiteSettingsService>();
        await service.SaveAsync((await service.GetAsync()) with { HistoryCountsCacheSeconds = 90 });
        var owner = await AdminSession.SignedInAsync(f);

        var res = await owner.PostFormAsync("/admin/settings", "/admin/settings", Form());

        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.Equal(90, (await Settings(f)).HistoryCountsCacheSeconds);
    }

    [Fact]
    public async Task Admin_settings_page_has_the_field_in_both_languages()
    {
        using var f = NewSite();
        var owner = await AdminSession.SignedInAsync(f);

        var html = await (await owner.GetAsync("/admin/settings")).Content.ReadAsStringAsync();

        var tag = System.Text.RegularExpressions.Regex.Match(html, "<input[^>]*name=\"HistoryCountsCacheSeconds\"[^>]*>").Value;
        Assert.Contains("min=\"0\"", tag);
        Assert.Contains("max=\"3600\"", tag);
        Assert.Contains("value=\"300\"", tag);
    }
}

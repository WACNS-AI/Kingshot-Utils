using System.Net;
using Kingshot_Utils.Data;
using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Settings;

public class SiteSettingsRateLimitTests
{
    private static SiteFactory FactoryWith(FakeMightPulseClient fake) =>
        new SiteFactory().ConfigureTestServices(s => s.AddSingleton<IMightPulseClient>(fake));

    private static Task<SiteSettings> Settings(SiteFactory f) => f.Services.GetRequiredService<ISiteSettingsService>().GetAsync();

    private static Dictionary<string, string> Form(Dictionary<string, string>? overrides = null)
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
        foreach (var (k, v) in overrides ?? new())
            form[k] = v;
        return form;
    }

    [Fact]
    public void Defaults()
    {
        var s = new SiteSettings();

        Assert.Equal(600, s.GlobalPerIpPermitsPerMinute);
        Assert.Equal(240, s.ImagePerIpPermitsPerMinute);
        Assert.Equal(2000, s.ImageQueueLimit);
    }

    [Fact]
    public async Task Round_trips()
    {
        using var f = new SiteFactory();
        await f
            .Services.GetRequiredService<ISiteSettingsService>()
            .SaveAsync(
                new SiteSettings
                {
                    GlobalPerIpPermitsPerMinute = 1200,
                    ImagePerIpPermitsPerMinute = 90,
                    ImageQueueLimit = 500,
                }
            );

        var fresh = new SiteSettingsService(
            f.Services.GetRequiredService<IMySqlDb>(),
            f.Services.GetRequiredService<IDomainEventPublisher>()
        );
        var s = await fresh.GetAsync();

        Assert.Equal(1200, s.GlobalPerIpPermitsPerMinute);
        Assert.Equal(90, s.ImagePerIpPermitsPerMinute);
        Assert.Equal(500, s.ImageQueueLimit);
    }

    [Fact]
    public async Task Valid_values_persist_from_the_admin_form()
    {
        var fake = new FakeMightPulseClient();
        fake.Alliance.Returns(new AllianceDto { Tag = "ABC" });
        using var f = FactoryWith(fake);
        var owner = await AdminSession.SignedInAsync(f);

        var res = await owner.PostFormAsync(
            "/admin/settings",
            "/admin/settings",
            Form(
                new()
                {
                    ["GlobalPerIpPermitsPerMinute"] = "900",
                    ["ImagePerIpPermitsPerMinute"] = "300",
                    ["ImageQueueLimit"] = "5000",
                }
            )
        );

        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        var s = await Settings(f);
        Assert.Equal(900, s.GlobalPerIpPermitsPerMinute);
        Assert.Equal(300, s.ImagePerIpPermitsPerMinute);
        Assert.Equal(5000, s.ImageQueueLimit);
    }

    [Theory]
    [InlineData("GlobalPerIpPermitsPerMinute", "59")]
    [InlineData("GlobalPerIpPermitsPerMinute", "6001")]
    [InlineData("ImagePerIpPermitsPerMinute", "29")]
    [InlineData("ImagePerIpPermitsPerMinute", "2001")]
    [InlineData("ImageQueueLimit", "99")]
    [InlineData("ImageQueueLimit", "20001")]
    public async Task Out_of_range_values_are_rejected_and_not_persisted(string field, string value)
    {
        var fake = new FakeMightPulseClient();
        fake.Alliance.Returns(new AllianceDto());
        using var f = FactoryWith(fake);
        var owner = await AdminSession.SignedInAsync(f);

        var res = await owner.PostFormAsync("/admin/settings", "/admin/settings", Form(new() { [field] = value }));

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains($"data-admin-error=\"{field}Range\"", await res.Content.ReadAsStringAsync());
        var s = await Settings(f);
        var property = typeof(SiteSettings).GetProperty(field)!;
        Assert.Equal(property.GetValue(new SiteSettings()), property.GetValue(s));
        Assert.Equal("Kingdom Command", s.SiteName);
    }

    [Fact]
    public async Task Omitted_fields_keep_the_stored_values()
    {
        var fake = new FakeMightPulseClient();
        fake.Alliance.Returns(new AllianceDto { Tag = "ABC" });
        using var f = FactoryWith(fake);
        await f
            .Services.GetRequiredService<ISiteSettingsService>()
            .SaveAsync(
                new SiteSettings
                {
                    GlobalPerIpPermitsPerMinute = 700,
                    ImagePerIpPermitsPerMinute = 500,
                    ImageQueueLimit = 800,
                }
            );
        var owner = await AdminSession.SignedInAsync(f);

        var res = await owner.PostFormAsync("/admin/settings", "/admin/settings", Form());

        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        var s = await Settings(f);
        Assert.Equal(700, s.GlobalPerIpPermitsPerMinute);
        Assert.Equal(500, s.ImagePerIpPermitsPerMinute);
        Assert.Equal(800, s.ImageQueueLimit);
    }

    [Fact]
    public async Task Admin_settings_page_has_the_fields()
    {
        using var f = FactoryWith(new FakeMightPulseClient());
        var owner = await AdminSession.SignedInAsync(f);

        var res = await owner.GetAsync("/admin/settings");
        var html = await res.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains("name=\"GlobalPerIpPermitsPerMinute\"", html);
        Assert.Contains("name=\"ImagePerIpPermitsPerMinute\"", html);
        Assert.Contains("name=\"ImageQueueLimit\"", html);
        AssertInputBounds(html, "GlobalPerIpPermitsPerMinute", 60, 6000);
        AssertInputBounds(html, "ImagePerIpPermitsPerMinute", 30, 2000);
        AssertInputBounds(html, "ImageQueueLimit", 100, 20000);
    }

    private static void AssertInputBounds(string html, string name, int min, int max)
    {
        var tag = System.Text.RegularExpressions.Regex.Match(html, $"<input[^>]*name=\"{name}\"[^>]*>").Value;
        Assert.Contains($"min=\"{min}\"", tag);
        Assert.Contains($"max=\"{max}\"", tag);
    }
}

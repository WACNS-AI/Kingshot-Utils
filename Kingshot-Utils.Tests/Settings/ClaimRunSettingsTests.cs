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

public class ClaimRunSettingsTests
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

        Assert.Equal(2, s.ClaimRunWorkers);
        Assert.Equal(7, s.ClaimRunKeepDays);
        Assert.Equal(2, s.ClaimPollSeconds);
        Assert.Equal(10, s.ClaimResultShownMinutes);
    }

    [Fact]
    public async Task Round_trips()
    {
        using var f = new SiteFactory();
        await f.Services.GetRequiredService<ISiteSettingsService>().SaveAsync(new SiteSettings { ClaimRunWorkers = 5, ClaimRunKeepDays = 30, ClaimPollSeconds = 9, ClaimResultShownMinutes = 45 });

        var fresh = new SiteSettingsService(f.Services.GetRequiredService<IMySqlDb>(), f.Services.GetRequiredService<IDomainEventPublisher>());
        var s = await fresh.GetAsync();

        Assert.Equal(5, s.ClaimRunWorkers);
        Assert.Equal(30, s.ClaimRunKeepDays);
        Assert.Equal(9, s.ClaimPollSeconds);
        Assert.Equal(45, s.ClaimResultShownMinutes);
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
            Form(new() { ["ClaimRunWorkers"] = "6", ["ClaimRunKeepDays"] = "60", ["ClaimPollSeconds"] = "12", ["ClaimResultShownMinutes"] = "90" })
        );

        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        var s = await Settings(f);
        Assert.Equal(6, s.ClaimRunWorkers);
        Assert.Equal(60, s.ClaimRunKeepDays);
        Assert.Equal(12, s.ClaimPollSeconds);
        Assert.Equal(90, s.ClaimResultShownMinutes);
    }

    [Theory]
    [InlineData("ClaimRunWorkers", "0")]
    [InlineData("ClaimRunWorkers", "9")]
    [InlineData("ClaimRunKeepDays", "0")]
    [InlineData("ClaimRunKeepDays", "91")]
    [InlineData("ClaimPollSeconds", "0")]
    [InlineData("ClaimPollSeconds", "31")]
    [InlineData("ClaimResultShownMinutes", "0")]
    [InlineData("ClaimResultShownMinutes", "121")]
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
        await f.Services.GetRequiredService<ISiteSettingsService>().SaveAsync(new SiteSettings { ClaimRunWorkers = 3, ClaimRunKeepDays = 20, ClaimPollSeconds = 15, ClaimResultShownMinutes = 60 });
        var owner = await AdminSession.SignedInAsync(f);

        var res = await owner.PostFormAsync("/admin/settings", "/admin/settings", Form());

        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        var s = await Settings(f);
        Assert.Equal(3, s.ClaimRunWorkers);
        Assert.Equal(20, s.ClaimRunKeepDays);
        Assert.Equal(15, s.ClaimPollSeconds);
        Assert.Equal(60, s.ClaimResultShownMinutes);
    }

    [Fact]
    public async Task Admin_settings_page_has_the_fields()
    {
        using var f = FactoryWith(new FakeMightPulseClient());
        var owner = await AdminSession.SignedInAsync(f);

        var html = await (await owner.GetAsync("/admin/settings")).Content.ReadAsStringAsync();

        AssertInputBounds(html, "ClaimRunWorkers", 1, 8);
        AssertInputBounds(html, "ClaimRunKeepDays", 1, 90);
        AssertInputBounds(html, "ClaimPollSeconds", 1, 30);
        AssertInputBounds(html, "ClaimResultShownMinutes", 1, 120);
    }

    private static void AssertInputBounds(string html, string name, int min, int max)
    {
        var tag = System.Text.RegularExpressions.Regex.Match(html, $"<input[^>]*name=\"{name}\"[^>]*>").Value;
        Assert.Contains($"min=\"{min}\"", tag);
        Assert.Contains($"max=\"{max}\"", tag);
    }
}

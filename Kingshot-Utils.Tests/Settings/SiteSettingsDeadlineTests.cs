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

public class SiteSettingsDeadlineTests
{
    private static SiteFactory FactoryWith(FakeMightPulseClient fake) =>
        new SiteFactory().WithRealDeadlines().ConfigureTestServices(s => s.AddSingleton<IMightPulseClient>(fake));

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

    private static readonly string[] Fields =
    [
        "RequestDeadlinePublicSeconds",
        "RequestDeadlineAdminSeconds",
        "RequestDeadlineLongSeconds",
    ];

    [Fact]
    public void Defaults()
    {
        var s = new SiteSettings();

        Assert.Equal(10, s.RequestDeadlinePublicSeconds);
        Assert.Equal(30, s.RequestDeadlineAdminSeconds);
        Assert.Equal(120, s.RequestDeadlineLongSeconds);
    }

    [Fact]
    public async Task Legacy_stored_row_loads_with_defaults()
    {
        using var f = new SiteFactory().WithRealDeadlines();
        var db = f.Services.GetRequiredService<IMySqlDb>();
        await db.ExecuteAsync(
            "INSERT INTO site_settings (id, json, updated_utc) VALUES (1, @json, UTC_TIMESTAMP(6))",
            new { json = """{"siteName":"Old"}""" }
        );

        var s = await new SiteSettingsService(db, f.Services.GetRequiredService<IDomainEventPublisher>()).GetAsync();

        Assert.Equal(10, s.RequestDeadlinePublicSeconds);
        Assert.Equal(30, s.RequestDeadlineAdminSeconds);
        Assert.Equal(120, s.RequestDeadlineLongSeconds);
    }

    [Fact]
    public async Task Round_trips()
    {
        using var f = new SiteFactory().WithRealDeadlines();
        var svc = f.Services.GetRequiredService<ISiteSettingsService>();
        await svc.SaveAsync(
            new SiteSettings
            {
                RequestDeadlinePublicSeconds = 4,
                RequestDeadlineAdminSeconds = 40,
                RequestDeadlineLongSeconds = 300,
            }
        );

        var fresh = new SiteSettingsService(
            f.Services.GetRequiredService<IMySqlDb>(),
            f.Services.GetRequiredService<IDomainEventPublisher>()
        );
        var s = await fresh.GetAsync();

        Assert.Equal(4, s.RequestDeadlinePublicSeconds);
        Assert.Equal(40, s.RequestDeadlineAdminSeconds);
        Assert.Equal(300, s.RequestDeadlineLongSeconds);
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
                    ["RequestDeadlinePublicSeconds"] = "6",
                    ["LiveWaitSeconds"] = "3", // at least two seconds shorter than the public deadline
                    ["RequestDeadlineAdminSeconds"] = "45",
                    ["RequestDeadlineLongSeconds"] = "200",
                }
            )
        );

        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        var s = await Settings(f);
        Assert.Equal(6, s.RequestDeadlinePublicSeconds);
        Assert.Equal(45, s.RequestDeadlineAdminSeconds);
        Assert.Equal(200, s.RequestDeadlineLongSeconds);
    }

    [Theory]
    [InlineData("RequestDeadlinePublicSeconds", "2")]
    [InlineData("RequestDeadlinePublicSeconds", "61")]
    [InlineData("RequestDeadlineAdminSeconds", "4")]
    [InlineData("RequestDeadlineAdminSeconds", "121")]
    [InlineData("RequestDeadlineLongSeconds", "29")]
    [InlineData("RequestDeadlineLongSeconds", "601")]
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
    public async Task A_stored_pair_that_already_breaks_the_rule_does_not_block_saving_other_settings()
    {
        var fake = new FakeMightPulseClient();
        fake.Alliance.Returns(new AllianceDto());
        using var f = FactoryWith(fake);
        await f.Services.GetRequiredService<ISiteSettingsService>().SaveAsync(new SiteSettings { LiveWaitSeconds = 9, RequestDeadlinePublicSeconds = 10 });
        var owner = await AdminSession.SignedInAsync(f);

        // Neither of the two is changed by this save, so the stored pair is let through as it is.
        var res = await owner.PostFormAsync(
            "/admin/settings",
            "/admin/settings",
            Form(new() { ["LiveWaitSeconds"] = "9", ["RequestDeadlinePublicSeconds"] = "10", ["ListPageSize"] = "33" })
        );

        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        var s = await Settings(f);
        Assert.Equal(33, s.ListPageSize);
        Assert.Equal((9, 10), (s.LiveWaitSeconds, s.RequestDeadlinePublicSeconds));

        // Touching one of them leaves the pair broken, so that is refused.
        var again = await owner.PostFormAsync(
            "/admin/settings",
            "/admin/settings",
            Form(new() { ["LiveWaitSeconds"] = "9", ["RequestDeadlinePublicSeconds"] = "9" })
        );
        Assert.Contains("data-admin-error=\"LiveWaitBelowDeadline\"", await again.Content.ReadAsStringAsync());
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
                    RequestDeadlinePublicSeconds = 7,
                    LiveWaitSeconds = 3, // at least two seconds shorter than the public deadline
                    RequestDeadlineAdminSeconds = 55,
                    RequestDeadlineLongSeconds = 400,
                }
            );
        var owner = await AdminSession.SignedInAsync(f);

        var res = await owner.PostFormAsync("/admin/settings", "/admin/settings", Form());

        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        var s = await Settings(f);
        Assert.Equal(7, s.RequestDeadlinePublicSeconds);
        Assert.Equal(55, s.RequestDeadlineAdminSeconds);
        Assert.Equal(400, s.RequestDeadlineLongSeconds);
    }

    [Fact]
    public async Task Admin_settings_page_has_the_fields()
    {
        using var f = FactoryWith(new FakeMightPulseClient());
        var owner = await AdminSession.SignedInAsync(f);

        var res = await owner.GetAsync("/admin/settings");
        var html = await res.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        foreach (var field in Fields)
            Assert.Contains($"name=\"{field}\"", html);
        AssertInputBounds(html, "RequestDeadlinePublicSeconds", 3, 60);
        AssertInputBounds(html, "RequestDeadlineAdminSeconds", 5, 120);
        AssertInputBounds(html, "RequestDeadlineLongSeconds", 30, 600);
    }

    private static void AssertInputBounds(string html, string name, int min, int max)
    {
        var tag = System.Text.RegularExpressions.Regex.Match(html, $"<input[^>]*name=\"{name}\"[^>]*>").Value;
        Assert.Contains($"min=\"{min}\"", tag);
        Assert.Contains($"max=\"{max}\"", tag);
    }
}

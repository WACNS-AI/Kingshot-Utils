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

public class SiteSettingsPagingTests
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
            ["ListPageSize"] = "25",
            ["AdminListPageSize"] = "50",
            ["SummaryCacheSeconds"] = "60",
            ["SummaryTimeoutSeconds"] = "8",
            ["TrafficMaxWindowDays"] = "90",
            ["OverviewWindowHours"] = "24",
            ["UsageCheckSeconds"] = "30",
            ["VisitorFetchSeconds"] = "20",
            ["LiveWaitSeconds"] = "6",
            ["VisitorLaneWorkers"] = "2",
            ["VisitorLaneCapacity"] = "100",
            ["LivePollSeconds"] = "2",
            ["LivePollMaxTries"] = "30",
            ["StatusPollPermitsPerMinute"] = "120",
            ["SuggestionPermitsPerMinute"] = "120",
            ["VisitorLanePerVisitor"] = "10",
        };
        foreach (var (k, v) in overrides ?? new())
            form[k] = v;
        return form;
    }

    [Fact]
    public void Defaults()
    {
        var s = new SiteSettings();

        Assert.Equal(25, s.ListPageSize);
        Assert.Equal(50, s.AdminListPageSize);
        Assert.Equal(60, s.SummaryCacheSeconds);
        Assert.Equal(8, s.SummaryTimeoutSeconds);
        Assert.Equal(90, s.TrafficMaxWindowDays);
        Assert.Equal(30, s.UsageCheckSeconds);
        Assert.Equal(20, s.VisitorFetchSeconds);
        Assert.Equal(6, s.LiveWaitSeconds);
        Assert.Equal(2, s.VisitorLaneWorkers);
        Assert.Equal(100, s.VisitorLaneCapacity);
        Assert.Equal(2, s.LivePollSeconds);
        Assert.Equal(30, s.LivePollMaxTries);
        Assert.Equal(120, s.StatusPollPermitsPerMinute);
        Assert.Equal(120, s.SuggestionPermitsPerMinute);
        Assert.Equal(10, s.VisitorLanePerVisitor);
    }

    [Fact]
    public async Task Settings_page_has_the_usage_check_field_with_bounds()
    {
        using var f = FactoryWith(new FakeMightPulseClient());
        var owner = await AdminSession.SignedInAsync(f);

        var html = await (await owner.GetAsync("/admin/settings")).Content.ReadAsStringAsync();

        Assert.Matches("id=\"UsageCheckSeconds\"[^>]*min=\"5\"[^>]*max=\"120\"", html);
        Assert.Matches("id=\"VisitorFetchSeconds\"[^>]*min=\"5\"[^>]*max=\"75\"", html);
        Assert.Matches("id=\"LiveWaitSeconds\"[^>]*min=\"1\"[^>]*max=\"30\"", html);
        Assert.Matches("id=\"VisitorLaneWorkers\"[^>]*min=\"1\"[^>]*max=\"8\"", html);
        Assert.Matches("id=\"VisitorLaneCapacity\"[^>]*min=\"10\"[^>]*max=\"1000\"", html);
        Assert.Matches("id=\"LivePollSeconds\"[^>]*min=\"1\"[^>]*max=\"30\"", html);
        Assert.Matches("id=\"LivePollMaxTries\"[^>]*min=\"1\"[^>]*max=\"120\"", html);
        Assert.Matches("id=\"StatusPollPermitsPerMinute\"[^>]*min=\"30\"[^>]*max=\"1200\"", html);
        Assert.Matches("id=\"SuggestionPermitsPerMinute\"[^>]*min=\"30\"[^>]*max=\"1200\"", html);
        Assert.Matches("id=\"VisitorLanePerVisitor\"[^>]*min=\"1\"[^>]*max=\"50\"", html);
    }

    [Fact]
    public async Task Legacy_stored_row_loads_with_defaults()
    {
        using var f = new SiteFactory();
        var db = f.Services.GetRequiredService<IMySqlDb>();
        await db.ExecuteAsync(
            "INSERT INTO site_settings (id, json, updated_utc) VALUES (1, @json, UTC_TIMESTAMP(6))",
            new { json = """{"siteName":"Old"}""" }
        );

        // A fresh service reads the raw row; the host's cached service may already hold the defaults from startup.
        var s = await new SiteSettingsService(db, f.Services.GetRequiredService<IDomainEventPublisher>()).GetAsync();

        Assert.Equal("Old", s.SiteName);
        Assert.Equal(25, s.ListPageSize);
        Assert.Equal(50, s.AdminListPageSize);
        Assert.Equal(60, s.SummaryCacheSeconds);
        Assert.Equal(8, s.SummaryTimeoutSeconds);
        Assert.Equal(90, s.TrafficMaxWindowDays);
        Assert.Equal(30, s.UsageCheckSeconds);
        Assert.Equal(20, s.VisitorFetchSeconds);
        Assert.Equal(6, s.LiveWaitSeconds);
        Assert.Equal(2, s.VisitorLaneWorkers);
        Assert.Equal(100, s.VisitorLaneCapacity);
        Assert.Equal(2, s.LivePollSeconds);
        Assert.Equal(30, s.LivePollMaxTries);
    }

    [Fact]
    public async Task Round_trips()
    {
        using var f = new SiteFactory();
        var svc = f.Services.GetRequiredService<ISiteSettingsService>();
        await svc.SaveAsync(
            new SiteSettings
            {
                ListPageSize = 10,
                AdminListPageSize = 20,
                SummaryCacheSeconds = 0,
                SummaryTimeoutSeconds = 3,
                TrafficMaxWindowDays = 7,
                UsageCheckSeconds = 45,
                VisitorFetchSeconds = 12,
                LiveWaitSeconds = 10,
                VisitorLaneWorkers = 5,
                VisitorLaneCapacity = 251,
                LivePollSeconds = 6,
                LivePollMaxTries = 40,
                StatusPollPermitsPerMinute = 300,
                VisitorLanePerVisitor = 11,
            }
        );

        var fresh = new SiteSettingsService(
            f.Services.GetRequiredService<IMySqlDb>(),
            f.Services.GetRequiredService<IDomainEventPublisher>()
        );
        var s = await fresh.GetAsync();

        Assert.Equal(10, s.ListPageSize);
        Assert.Equal(20, s.AdminListPageSize);
        Assert.Equal(0, s.SummaryCacheSeconds);
        Assert.Equal(3, s.SummaryTimeoutSeconds);
        Assert.Equal(7, s.TrafficMaxWindowDays);
        Assert.Equal(45, s.UsageCheckSeconds);
        Assert.Equal(12, s.VisitorFetchSeconds);
        Assert.Equal(10, s.LiveWaitSeconds);
        Assert.Equal(5, s.VisitorLaneWorkers);
        Assert.Equal(251, s.VisitorLaneCapacity);
        Assert.Equal(6, s.LivePollSeconds);
        Assert.Equal(40, s.LivePollMaxTries);
        Assert.Equal(300, s.StatusPollPermitsPerMinute);
        Assert.Equal(11, s.VisitorLanePerVisitor);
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
                    ["ListPageSize"] = "10",
                    ["AdminListPageSize"] = "20",
                    ["SummaryCacheSeconds"] = "30",
                    ["SummaryTimeoutSeconds"] = "5",
                    ["TrafficMaxWindowDays"] = "45",
                    ["UsageCheckSeconds"] = "45",
                    ["VisitorFetchSeconds"] = "12",
                    ["LiveWaitSeconds"] = "9",
                    ["VisitorLaneWorkers"] = "4",
                    ["VisitorLaneCapacity"] = "250",
                    ["LivePollSeconds"] = "5",
                    ["LivePollMaxTries"] = "50",
                    ["StatusPollPermitsPerMinute"] = "500",
                    ["VisitorLanePerVisitor"] = "13",
                }
            )
        );

        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        var s = await Settings(f);
        Assert.Equal(10, s.ListPageSize);
        Assert.Equal(20, s.AdminListPageSize);
        Assert.Equal(30, s.SummaryCacheSeconds);
        Assert.Equal(5, s.SummaryTimeoutSeconds);
        Assert.Equal(45, s.TrafficMaxWindowDays);
        Assert.Equal(45, s.UsageCheckSeconds);
        Assert.Equal(12, s.VisitorFetchSeconds);
        Assert.Equal(9, s.LiveWaitSeconds);
        Assert.Equal(4, s.VisitorLaneWorkers);
        Assert.Equal(250, s.VisitorLaneCapacity);
        Assert.Equal(5, s.LivePollSeconds);
        Assert.Equal(50, s.LivePollMaxTries);
        Assert.Equal(500, s.StatusPollPermitsPerMinute);
        Assert.Equal(13, s.VisitorLanePerVisitor);
    }

    [Theory]
    [InlineData("ListPageSize", "4", "ListPageSizeRange")]
    [InlineData("ListPageSize", "101", "ListPageSizeRange")]
    [InlineData("AdminListPageSize", "0", "AdminListPageSizeRange")]
    [InlineData("AdminListPageSize", "101", "AdminListPageSizeRange")]
    [InlineData("SummaryCacheSeconds", "-1", "SummaryCacheRange")]
    [InlineData("SummaryCacheSeconds", "3601", "SummaryCacheRange")]
    [InlineData("SummaryTimeoutSeconds", "0", "SummaryTimeoutRange")]
    [InlineData("SummaryTimeoutSeconds", "121", "SummaryTimeoutRange")]
    [InlineData("UsageCheckSeconds", "4", "UsageCheckSecondsRange")]
    [InlineData("UsageCheckSeconds", "121", "UsageCheckSecondsRange")]
    [InlineData("VisitorFetchSeconds", "4", "VisitorFetchSecondsRange")]
    [InlineData("VisitorFetchSeconds", "76", "VisitorFetchSecondsRange")]
    [InlineData("LiveWaitSeconds", "0", "LiveWaitSecondsRange")]
    [InlineData("LiveWaitSeconds", "31", "LiveWaitSecondsRange")]
    [InlineData("VisitorLaneWorkers", "0", "VisitorLaneWorkersRange")]
    [InlineData("VisitorLaneWorkers", "9", "VisitorLaneWorkersRange")]
    [InlineData("VisitorLaneCapacity", "9", "VisitorLaneCapacityRange")]
    [InlineData("VisitorLaneCapacity", "1001", "VisitorLaneCapacityRange")]
    [InlineData("LivePollSeconds", "0", "LivePollSecondsRange")]
    [InlineData("LivePollSeconds", "31", "LivePollSecondsRange")]
    [InlineData("LivePollMaxTries", "0", "LivePollMaxTriesRange")]
    [InlineData("LivePollMaxTries", "121", "LivePollMaxTriesRange")]
    [InlineData("StatusPollPermitsPerMinute", "29", "StatusPollPermitsPerMinuteRange")]
    [InlineData("StatusPollPermitsPerMinute", "1201", "StatusPollPermitsPerMinuteRange")]
    [InlineData("SuggestionPermitsPerMinute", "29", "SuggestionPermitsPerMinuteRange")]
    [InlineData("SuggestionPermitsPerMinute", "1201", "SuggestionPermitsPerMinuteRange")]
    [InlineData("VisitorLanePerVisitor", "0", "VisitorLanePerVisitorRange")]
    [InlineData("VisitorLanePerVisitor", "51", "VisitorLanePerVisitorRange")]
    [InlineData("TrafficMaxWindowDays", "0", "TrafficWindowRange")]
    [InlineData("TrafficMaxWindowDays", "3651", "TrafficWindowRange")]
    public async Task Out_of_range_values_are_rejected_and_not_persisted(string field, string value, string code)
    {
        var fake = new FakeMightPulseClient();
        fake.Alliance.Returns(new AllianceDto());
        using var f = FactoryWith(fake);
        var owner = await AdminSession.SignedInAsync(f);

        var res = await owner.PostFormAsync("/admin/settings", "/admin/settings", Form(new() { [field] = value }));

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains($"data-admin-error=\"{code}\"", await res.Content.ReadAsStringAsync());
        Assert.Equal(new SiteSettings().ListPageSize, (await Settings(f)).ListPageSize);
        Assert.Equal("Kingdom Command", (await Settings(f)).SiteName);
    }

    [Theory]
    [InlineData("9", "10", true)] // 9 is more than 10 - 2
    [InlineData("8", "10", false)]
    [InlineData("1", "3", false)]
    [InlineData("2", "3", true)]
    public async Task The_page_wait_must_end_two_seconds_before_the_public_deadline(string wait, string deadline, bool rejected)
    {
        var fake = new FakeMightPulseClient();
        fake.Alliance.Returns(new AllianceDto());
        using var f = FactoryWith(fake);
        var owner = await AdminSession.SignedInAsync(f);

        var res = await owner.PostFormAsync(
            "/admin/settings",
            "/admin/settings",
            Form(new() { ["LiveWaitSeconds"] = wait, ["RequestDeadlinePublicSeconds"] = deadline })
        );

        var html = await res.Content.ReadAsStringAsync();
        Assert.Equal(rejected, html.Contains("data-admin-error=\"LiveWaitBelowDeadline\""));
        Assert.Equal(rejected ? 6 : int.Parse(wait), (await Settings(f)).LiveWaitSeconds);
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
                    ListPageSize = 12,
                    AdminListPageSize = 33,
                    SummaryCacheSeconds = 120,
                    SummaryTimeoutSeconds = 9,
                    TrafficMaxWindowDays = 14,
                    UsageCheckSeconds = 60,
                    VisitorFetchSeconds = 30,
                    LiveWaitSeconds = 11,
                    VisitorLaneWorkers = 6,
                    VisitorLaneCapacity = 252,
                    LivePollSeconds = 7,
                    LivePollMaxTries = 77,
                    StatusPollPermitsPerMinute = 777,
                    VisitorLanePerVisitor = 17,
                }
            );
        var owner = await AdminSession.SignedInAsync(f);

        var form = Form();
        foreach (
            var key in new[] { "ListPageSize", "AdminListPageSize", "SummaryCacheSeconds", "SummaryTimeoutSeconds", "TrafficMaxWindowDays", "UsageCheckSeconds", "VisitorFetchSeconds", "LiveWaitSeconds", "VisitorLaneWorkers", "VisitorLaneCapacity", "LivePollSeconds", "LivePollMaxTries", "StatusPollPermitsPerMinute", "VisitorLanePerVisitor" }
        )
            form.Remove(key);
        var res = await owner.PostFormAsync("/admin/settings", "/admin/settings", form);

        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        var s = await Settings(f);
        Assert.Equal(12, s.ListPageSize);
        Assert.Equal(33, s.AdminListPageSize);
        Assert.Equal(120, s.SummaryCacheSeconds);
        Assert.Equal(9, s.SummaryTimeoutSeconds);
        Assert.Equal(14, s.TrafficMaxWindowDays);
        Assert.Equal(60, s.UsageCheckSeconds);
        Assert.Equal(30, s.VisitorFetchSeconds);
        Assert.Equal(11, s.LiveWaitSeconds);
        Assert.Equal(6, s.VisitorLaneWorkers);
        Assert.Equal(252, s.VisitorLaneCapacity);
        Assert.Equal(7, s.LivePollSeconds);
        Assert.Equal(77, s.LivePollMaxTries);
        Assert.Equal(777, s.StatusPollPermitsPerMinute);
        Assert.Equal(17, s.VisitorLanePerVisitor);
    }

    [Fact]
    public async Task Admin_settings_page_has_the_fields()
    {
        var fake = new FakeMightPulseClient();
        using var f = FactoryWith(fake);
        var owner = await AdminSession.SignedInAsync(f);

        var res = await owner.GetAsync("/admin/settings");
        var html = await res.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains("name=\"ListPageSize\"", html);
        Assert.Contains("name=\"AdminListPageSize\"", html);
        Assert.Contains("name=\"SummaryCacheSeconds\"", html);
        Assert.Contains("name=\"SummaryTimeoutSeconds\"", html);
        Assert.Contains("name=\"TrafficMaxWindowDays\"", html);
        AssertInputBounds(html, "ListPageSize", 5, 100);
        AssertInputBounds(html, "AdminListPageSize", 5, 100);
        AssertInputBounds(html, "SummaryCacheSeconds", 0, 3600);
        AssertInputBounds(html, "SummaryTimeoutSeconds", 1, 120);
        AssertInputBounds(html, "TrafficMaxWindowDays", 1, 3650);
        AssertInputBounds(html, "LiveWaitSeconds", 1, 30);
        AssertInputBounds(html, "VisitorLaneWorkers", 1, 8);
        AssertInputBounds(html, "VisitorLaneCapacity", 10, 1000);
        AssertInputBounds(html, "LivePollSeconds", 1, 30);
        AssertInputBounds(html, "LivePollMaxTries", 1, 120);
        AssertInputBounds(html, "StatusPollPermitsPerMinute", 30, 1200);
        AssertInputBounds(html, "VisitorLanePerVisitor", 1, 50);
    }

    private static void AssertInputBounds(string html, string name, int min, int max)
    {
        var tag = System.Text.RegularExpressions.Regex.Match(html, $"<input[^>]*name=\"{name}\"[^>]*>").Value;
        Assert.Contains($"min=\"{min}\"", tag);
        Assert.Contains($"max=\"{max}\"", tag);
    }
}

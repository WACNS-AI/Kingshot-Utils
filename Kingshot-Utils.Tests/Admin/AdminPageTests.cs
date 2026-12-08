using System.Net;
using System.Text.RegularExpressions;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.MightPulse.Keys;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Admin;

public class AdminPageTests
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
            ["ListPageSize"] = "10",
            ["AdminListPageSize"] = "20",
            ["RosterShowAllMax"] = "200",
            ["SummaryCacheSeconds"] = "30",
            ["SummaryTimeoutSeconds"] = "5",
            ["TrafficMaxWindowDays"] = "45",
            ["OverviewWindowHours"] = "24",
        };
        foreach (var (k, v) in overrides ?? new())
            form[k] = v;
        return form;
    }

    [Fact]
    public async Task Saving_valid_home_alliance_persists()
    {
        var fake = new FakeMightPulseClient();
        fake.Alliance.Returns(new AllianceDto { Tag = "ABC" });
        using var f = FactoryWith(fake);
        var owner = await AdminSession.SignedInAsync(f);

        var res = await owner.PostFormAsync("/admin/settings", "/admin/settings", Form());

        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        var s = await Settings(f);
        Assert.Equal(42, s.HomeKingdomId);
        Assert.Equal("ABC", s.HomeAllianceTag);
        Assert.Equal("Test Realm", s.SiteName);
        Assert.Equal("ar", s.DefaultCulture);
        Assert.Equal(["en", "ar"], s.EnabledCultures);
        Assert.Equal(2500, s.InteractiveDailyReserve);
        Assert.Equal(12, s.PerIpPermitsPerMinute);
        Assert.Equal(24, s.AutoRefreshAgeHours);
        Assert.Equal(1, fake.Alliance.Calls);
        Assert.Equal(10, s.ListPageSize);
        Assert.Equal(20, s.AdminListPageSize);
        Assert.Equal(200, s.RosterShowAllMax);
        Assert.Equal(30, s.SummaryCacheSeconds);
        Assert.Equal(5, s.SummaryTimeoutSeconds);
        Assert.Equal(45, s.TrafficMaxWindowDays);
    }

    [Fact]
    public async Task Saving_unknown_home_alliance_shows_error_and_does_not_persist()
    {
        var fake = new FakeMightPulseClient();
        fake.Alliance.Returns(MightPulseStatus.NotFound);
        using var f = FactoryWith(fake);
        var owner = await AdminSession.SignedInAsync(f);

        var res = await owner.PostFormAsync("/admin/settings", "/admin/settings", Form());
        var html = await res.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains("data-admin-error=\"HomeAllianceNotFound\"", html);
        Assert.Equal(new SiteSettings().SiteName, (await Settings(f)).SiteName);
        Assert.Null((await Settings(f)).HomeAllianceTag);
    }

    [Theory]
    [InlineData("AutoRefreshAgeHours", "721", "AutoRefreshRange")]
    [InlineData("AutoRefreshAgeHours", "-1", "AutoRefreshRange")]
    [InlineData("HomeScoresRefreshMinutes", "0", "ScoresRefreshRange")]
    [InlineData("HomeScoresRefreshMinutes", "1441", "ScoresRefreshRange")]
    [InlineData("HomeDataRefreshMinutes", "4", "DataRefreshRange")]
    [InlineData("HomeDataRefreshMinutes", "1441", "DataRefreshRange")]
    [InlineData("RefreshLogRetentionDays", "-1", "RetentionRange")]
    [InlineData("RefreshLogRetentionDays", "3651", "RetentionRange")]
    public async Task Settings_validation_rejects_out_of_range_values(string field, string value, string code)
    {
        var fake = new FakeMightPulseClient();
        fake.Alliance.Returns(new AllianceDto());
        using var f = FactoryWith(fake);
        var owner = await AdminSession.SignedInAsync(f);

        var res = await owner.PostFormAsync("/admin/settings", "/admin/settings", Form(new() { [field] = value }));

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains($"data-admin-error=\"{code}\"", await res.Content.ReadAsStringAsync());
        Assert.Equal("Kingdom Command", (await Settings(f)).SiteName);
    }

    [Theory]
    [InlineData("AutoRefreshAgeHours", "0")]
    [InlineData("AutoRefreshAgeHours", "720")]
    [InlineData("HomeScoresRefreshMinutes", "1")]
    [InlineData("HomeDataRefreshMinutes", "5")]
    [InlineData("RefreshLogRetentionDays", "3650")]
    [InlineData("RefreshLogRetentionDays", "0")]
    public async Task Settings_validation_accepts_range_edges(string field, string value)
    {
        var fake = new FakeMightPulseClient();
        fake.Alliance.Returns(new AllianceDto());
        using var f = FactoryWith(fake);
        var owner = await AdminSession.SignedInAsync(f);

        var res = await owner.PostFormAsync("/admin/settings", "/admin/settings", Form(new() { [field] = value }));

        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("721")]
    [InlineData("")]
    public async Task Overview_window_out_of_range_is_rejected(string value)
    {
        var fake = new FakeMightPulseClient();
        fake.Alliance.Returns(new AllianceDto());
        using var f = FactoryWith(fake);
        var owner = await AdminSession.SignedInAsync(f);

        var res = await owner.PostFormAsync("/admin/settings", "/admin/settings", Form(new() { ["OverviewWindowHours"] = value }));

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains("data-admin-error=\"OverviewWindowRange\"", await res.Content.ReadAsStringAsync());
        Assert.Equal(24, (await Settings(f)).OverviewWindowHours);
    }

    [Fact]
    public async Task Overview_window_valid_value_persists()
    {
        var fake = new FakeMightPulseClient();
        fake.Alliance.Returns(new AllianceDto());
        using var f = FactoryWith(fake);
        var owner = await AdminSession.SignedInAsync(f);

        var res = await owner.PostFormAsync("/admin/settings", "/admin/settings", Form(new() { ["OverviewWindowHours"] = "48" }));

        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.Equal(48, (await Settings(f)).OverviewWindowHours);
    }

    [Theory]
    [InlineData("4")]
    [InlineData("1441")]
    public async Task Job_stall_time_out_of_range_is_rejected(string value)
    {
        var fake = new FakeMightPulseClient();
        fake.Alliance.Returns(new AllianceDto());
        using var f = FactoryWith(fake);
        var owner = await AdminSession.SignedInAsync(f);

        var res = await owner.PostFormAsync("/admin/settings", "/admin/settings", Form(new() { ["JobStallMinutes"] = value }));

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains("data-admin-error=\"JobStallRange\"", await res.Content.ReadAsStringAsync());
        Assert.Equal(30, (await Settings(f)).JobStallMinutes);
    }

    [Fact]
    public async Task Job_stall_time_valid_value_persists_and_the_page_shows_the_field()
    {
        var fake = new FakeMightPulseClient();
        fake.Alliance.Returns(new AllianceDto());
        using var f = FactoryWith(fake);
        var owner = await AdminSession.SignedInAsync(f);

        var res = await owner.PostFormAsync("/admin/settings", "/admin/settings", Form(new() { ["JobStallMinutes"] = "90" }));

        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.Equal(90, (await Settings(f)).JobStallMinutes);
        Assert.Contains("name=\"JobStallMinutes\"", await (await owner.GetAsync("/admin/settings")).Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Settings_page_shows_overview_window_field()
    {
        using var f = FactoryWith(new FakeMightPulseClient());
        var owner = await AdminSession.SignedInAsync(f);

        var res = await owner.GetAsync("/admin/settings");
        var html = await res.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains("name=\"OverviewWindowHours\"", html);
        Assert.Contains("value=\"24\"", html);
    }

    [Fact]
    public async Task Saving_default_culture_not_in_enabled_list_is_rejected()
    {
        var fake = new FakeMightPulseClient();
        fake.Alliance.Returns(new AllianceDto());
        using var f = FactoryWith(fake);
        var owner = await AdminSession.SignedInAsync(f);

        var res = await owner.PostFormAsync(
            "/admin/settings",
            "/admin/settings",
            Form(new() { ["EnabledCultures"] = "en", ["DefaultCulture"] = "ar" })
        );

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains("data-admin-error=\"DefaultCultureNotEnabled\"", await res.Content.ReadAsStringAsync());
        Assert.Equal("Kingdom Command", (await Settings(f)).SiteName);
    }

    [Fact]
    public async Task Saving_an_invalid_culture_code_is_rejected()
    {
        var fake = new FakeMightPulseClient();
        fake.Alliance.Returns(new AllianceDto());
        using var f = FactoryWith(fake);
        var owner = await AdminSession.SignedInAsync(f);

        var res = await owner.PostFormAsync(
            "/admin/settings",
            "/admin/settings",
            Form(new() { ["EnabledCultures"] = "en, not_a_culture!!", ["DefaultCulture"] = "en" })
        );

        Assert.Contains("data-admin-error=\"InvalidCulture\"", await res.Content.ReadAsStringAsync());
        Assert.Equal("Kingdom Command", (await Settings(f)).SiteName);
    }

    [Theory]
    [InlineData(true, "mighty", "Mighty")]
    [InlineData(false, "free", "Free")]
    [InlineData(null, "unknown", "Not available")]
    public async Task Status_shows_the_key_tier(bool? mighty, string tier, string text)
    {
        var fake = new FakeMightPulseClient();
        fake.Usage.Returns(new UsageDto
        {
            Ok = true,
            Mighty = mighty,
            Daily = new UsageWindowDto { Used = 1, Limit = 10 },
            Minute = new UsageWindowDto { Used = 1, Limit = 10 },
        });
        using var f = new SiteFactory().ConfigureTestServices(s =>
        {
            s.AddSingleton<IMightPulseClientFactory>(new FakeMightPulseClientFactory(fake));
            s.AddSingleton<IApiKeyTester>(new UsageCheckTestSupport.FixedApiKeyTester(MightPulseStatus.Ok, false));
        });
        await f.Services.GetRequiredService<ApiKeyStore>().AddAsync("main", "kss_abcdef1234567890WXYZ");
        var owner = await AdminSession.SignedInAsync(f);
        await UsageCheckTestSupport.CheckedAsync(f);

        var html = await (await owner.GetAsync("/admin/status")).Content.ReadAsStringAsync();

        Assert.Matches($"data-key-tier=\"{tier}\"[^>]*>{text}<", html);
    }

    [Theory]
    [InlineData("42", "ABCDEFGHIJK", "HomeTagTooLong")]
    [InlineData("1000000", "ABC", "HomeKingdomRange")]
    [InlineData("0", "ABC", "HomeKingdomRange")]
    public async Task Saving_an_out_of_range_home_alliance_is_rejected(string kid, string tag, string error)
    {
        var fake = new FakeMightPulseClient();
        fake.Alliance.Returns(new AllianceDto());
        using var f = FactoryWith(fake);
        var owner = await AdminSession.SignedInAsync(f);

        var res = await owner.PostFormAsync(
            "/admin/settings",
            "/admin/settings",
            Form(new() { ["HomeKingdomId"] = kid, ["HomeAllianceTag"] = tag })
        );

        Assert.Contains($"data-admin-error=\"{error}\"", await res.Content.ReadAsStringAsync());
        Assert.Null((await Settings(f)).HomeKingdomId);
        Assert.Equal(0, fake.Alliance.Calls);
    }

    [Fact]
    public async Task Saving_the_longest_valid_home_alliance_persists()
    {
        var fake = new FakeMightPulseClient();
        fake.Alliance.Returns(new AllianceDto());
        using var f = FactoryWith(fake);
        var owner = await AdminSession.SignedInAsync(f);

        var res = await owner.PostFormAsync(
            "/admin/settings",
            "/admin/settings",
            Form(new() { ["HomeKingdomId"] = "999999", ["HomeAllianceTag"] = "ABCDEFGHIJ" })
        );

        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.Equal(999999, (await Settings(f)).HomeKingdomId);
        Assert.Equal("ABCDEFGHIJ", (await Settings(f)).HomeAllianceTag);
    }

    [Fact]
    public async Task Home_fields_carry_the_input_limits()
    {
        using var f = FactoryWith(new FakeMightPulseClient());
        var owner = await AdminSession.SignedInAsync(f);

        var html = await (await owner.GetAsync("/admin/settings")).Content.ReadAsStringAsync();

        Assert.Matches("id=\"HomeAllianceTag\"[^>]*maxlength=\"10\"", html);
        Assert.Matches("id=\"HomeKingdomId\"[^>]*max=\"999999\"", html);
    }

    [Fact]
    public async Task Status_never_contains_full_api_key()
    {
        using var f = FactoryWith(new FakeMightPulseClient());
        var owner = await AdminSession.SignedInAsync(f);

        var res = await owner.GetAsync("/admin/status");
        var html = await res.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.DoesNotContain("test-key", html);
        Assert.DoesNotContain("data-api-key", html);
        Assert.Contains("/admin/keys", html);
    }

    [Fact]
    public async Task Cached_only_toggle_updates_settings()
    {
        using var f = FactoryWith(new FakeMightPulseClient());
        var owner = await AdminSession.SignedInAsync(f);

        var on = await owner.PostFormAsync("/admin/controls", "/admin/cached-only", new() { ["enabled"] = "true" });
        Assert.Equal(HttpStatusCode.Redirect, on.StatusCode);
        Assert.True((await Settings(f)).CachedOnlyMode);

        await owner.PostFormAsync("/admin/controls", "/admin/cached-only", new() { ["enabled"] = "false" });
        Assert.False((await Settings(f)).CachedOnlyMode);
    }

    [Fact]
    public async Task Clear_cache_empties_the_cache()
    {
        using var f = FactoryWith(new FakeMightPulseClient());
        var cache = f.Services.GetRequiredService<MightPulseCache>();
        cache.Set("k", new MightPulseResult<UsageDto>(MightPulseStatus.Ok, new UsageDto()));
        var owner = await AdminSession.SignedInAsync(f);

        var res = await owner.PostFormAsync("/admin/controls", "/admin/cache/clear", new());

        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.Equal(0, cache.Count);
    }

    [Fact]
    public async Task Test_connection_reports_unauthorized()
    {
        var fake = new FakeMightPulseClient();
        fake.Usage.Returns(MightPulseStatus.Unauthorized);
        using var f = FactoryWith(fake);
        var owner = await AdminSession.SignedInAsync(f);

        var res = await owner.PostFormAsync("/admin/controls", "/admin/test-connection", new());
        var follow = await owner.GetAsync(res.Headers.Location!.OriginalString);

        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.Contains("data-connection=\"Unauthorized\"", await follow.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Password_change_with_wrong_current_is_rejected()
    {
        using var f = FactoryWith(new FakeMightPulseClient());
        var owner = await AdminSession.SignedInAsync(f);

        var res = await owner.PostFormAsync("/admin/password", "/admin/password", new() { ["current"] = "nope", ["next"] = "a-much-longer-secret" });

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains("data-admin-error=\"PasswordChangeFailed\"", await res.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Password_change_succeeds()
    {
        using var f = FactoryWith(new FakeMightPulseClient());
        var owner = await AdminSession.SignedInAsync(f);

        var res = await owner.PostFormAsync(
            "/admin/password",
            "/admin/password",
            new() { ["current"] = AdminSession.OwnerPassword, ["next"] = "a-much-longer-secret" }
        );

        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        var again = await new AdminSession(f).LoginAsync("a-much-longer-secret");
        Assert.Equal(HttpStatusCode.Redirect, again.StatusCode);
    }

    [Fact]
    public async Task Admin_actions_require_the_owner()
    {
        using var f = FactoryWith(new FakeMightPulseClient());
        var anon = new AdminSession(f);

        Assert.Equal(HttpStatusCode.Redirect, (await anon.GetAsync("/admin/backup")).StatusCode);
        // The login form supplies a valid antiforgery token for the anonymous client.
        var res = await anon.PostFormAsync("/admin/login", "/admin/cache/clear", new());
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.StartsWith("/signin", res.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task Backup_returns_sql_dump()
    {
        using var f = FactoryWith(new FakeMightPulseClient());
        var owner = await AdminSession.SignedInAsync(f);

        var res = await owner.GetAsync("/admin/backup");
        var sql = await res.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("application/sql", res.Content.Headers.ContentType!.MediaType);
        Assert.Matches(@"^kingshot-\d{8}\.sql$", res.Content.Headers.ContentDisposition!.FileName!.Trim('"'));
        Assert.Contains("CREATE TABLE", sql);
        Assert.Contains("site_settings", sql);
    }

    [Fact]
    public async Task Refresh_endpoint_is_rate_limited_like_the_live_api_pages()
    {
        using var f = new SiteFactory();
        await f.Services.GetRequiredService<ISiteSettingsService>().SaveAsync(new SiteSettings { PerIpPermitsPerMinute = 1 });
        var s = new Kingshot_Utils.Tests.Infrastructure.UserSession(f);

        // A bad resource key answers 400 without any MightPulse call, but still spends a permit.
        var bad = new Dictionary<string, string> { ["resourceKey"] = "nope", ["returnUrl"] = "/" };
        Assert.Equal(HttpStatusCode.BadRequest, (await s.PostFormAsync("/admin/login", "/refresh", bad)).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await s.PostFormAsync("/admin/login", "/refresh", bad)).StatusCode);
    }

    [Fact]
    public async Task Live_api_rate_limit_returns_localized_429_after_permits_used()
    {
        using var f = new SiteFactory();
        await f.Services.GetRequiredService<ISiteSettingsService>().SaveAsync(new SiteSettings { PerIpPermitsPerMinute = 2 });
        var client = f.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        // id=1 fails validation, so these spend rate-limit permits without spending MightPulse calls.
        Assert.Equal(HttpStatusCode.Redirect, (await client.GetAsync("/players/1")).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await client.GetAsync("/players/1")).StatusCode);
        var third = await client.GetAsync("/players/1");

        Assert.Equal(HttpStatusCode.TooManyRequests, third.StatusCode);
        Assert.Contains("data-problem=\"QuotaExhausted\"", await third.Content.ReadAsStringAsync());
        Assert.True(third.Headers.Contains("Retry-After"));
    }

    [Fact]
    public async Task Saving_a_localized_site_name_persists_for_that_language()
    {
        var fake = new FakeMightPulseClient();
        fake.Alliance.Returns(new AllianceDto { Tag = "ABC" });
        using var f = FactoryWith(fake);
        var owner = await AdminSession.SignedInAsync(f);

        var res = await owner.PostFormAsync(
            "/admin/settings",
            "/admin/settings",
            Form(new() { ["DefaultCulture"] = "en", ["LocalizedSiteNames[ar]"] = "اسم" })
        );

        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.Equal("اسم", (await Settings(f)).LocalizedSiteNames["ar"]);
    }

    [Fact]
    public async Task Blank_localized_site_name_removes_the_entry()
    {
        var fake = new FakeMightPulseClient();
        fake.Alliance.Returns(new AllianceDto { Tag = "ABC" });
        using var f = FactoryWith(fake);
        var owner = await AdminSession.SignedInAsync(f);

        await owner.PostFormAsync("/admin/settings", "/admin/settings", Form(new() { ["DefaultCulture"] = "en", ["LocalizedSiteNames[ar]"] = " " }));

        Assert.False((await Settings(f)).LocalizedSiteNames.ContainsKey("ar"));
    }

    [Fact]
    public async Task Localized_site_name_over_60_characters_shows_error_and_does_not_persist()
    {
        var fake = new FakeMightPulseClient();
        fake.Alliance.Returns(new AllianceDto { Tag = "ABC" });
        using var f = FactoryWith(fake);
        var owner = await AdminSession.SignedInAsync(f);

        var res = await owner.PostFormAsync(
            "/admin/settings",
            "/admin/settings",
            Form(new() { ["DefaultCulture"] = "en", ["LocalizedSiteNames[ar]"] = new string('ا', 61) })
        );

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains("data-admin-error=\"LocalizedSiteName\"", await res.Content.ReadAsStringAsync());
        Assert.Equal("قيادة المملكة", (await Settings(f)).LocalizedSiteNames["ar"]);
    }

    [Fact]
    public async Task Saving_keeps_the_stored_name_of_a_language_that_was_not_submitted()
    {
        var fake = new FakeMightPulseClient();
        fake.Alliance.Returns(new AllianceDto { Tag = "ABC" });
        using var f = FactoryWith(fake);
        await f
            .Services.GetRequiredService<ISiteSettingsService>()
            .SaveAsync(
                new SiteSettings
                {
                    LocalizedSiteNames = new Dictionary<string, string> { ["ar"] = "X", ["fr"] = "Y" },
                }
            );
        var owner = await AdminSession.SignedInAsync(f);

        // Only en and ar are enabled, so French has no field on the form.
        var res = await owner.PostFormAsync(
            "/admin/settings",
            "/admin/settings",
            Form(new() { ["DefaultCulture"] = "en", ["LocalizedSiteNames[ar]"] = "اسم" })
        );

        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        var names = (await Settings(f)).LocalizedSiteNames;
        Assert.Equal("Y", names["fr"]);
        Assert.Equal("اسم", names["ar"]);
    }

    [Fact]
    public async Task Making_a_stored_language_the_default_drops_its_localized_name()
    {
        var fake = new FakeMightPulseClient();
        fake.Alliance.Returns(new AllianceDto { Tag = "ABC" });
        using var f = FactoryWith(fake);
        await f
            .Services.GetRequiredService<ISiteSettingsService>()
            .SaveAsync(new SiteSettings { LocalizedSiteNames = new Dictionary<string, string> { ["ar"] = "X" } });
        var owner = await AdminSession.SignedInAsync(f);

        // Arabic becomes the default, so its field is not on the form and its stored name must go.
        var res = await owner.PostFormAsync("/admin/settings", "/admin/settings", Form(new() { ["DefaultCulture"] = "ar", ["SiteName"] = "New" }));

        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        var settings = await Settings(f);
        Assert.False(settings.LocalizedSiteNames.ContainsKey("ar"));
        Assert.Equal("New", settings.NameFor("ar"));

        owner.SetCookie(".AspNetCore.Culture", "c=ar|uic=ar");
        var arHtml = await (await owner.GetAsync("/intel")).Content.ReadAsStringAsync();
        Assert.Matches("<title>[^<]*· New</title>", arHtml);
    }

    [Fact]
    public async Task Settings_page_has_a_name_input_for_each_non_default_enabled_language()
    {
        using var f = FactoryWith(new FakeMightPulseClient());
        var owner = await AdminSession.SignedInAsync(f);

        var html = await (await owner.GetAsync("/admin/settings")).Content.ReadAsStringAsync();

        Assert.Contains("name=\"LocalizedSiteNames[ar]\"", html);
        Assert.DoesNotContain("name=\"LocalizedSiteNames[en]\"", html);
    }

    [Fact]
    public async Task Old_tab_urls_redirect_permanently()
    {
        using var f = FactoryWith(new FakeMightPulseClient());
        var owner = await AdminSession.SignedInAsync(f);

        var status = await owner.GetAsync("/admin?tab=status");
        Assert.Equal(HttpStatusCode.MovedPermanently, status.StatusCode);
        Assert.Equal("/admin/status", status.Headers.Location!.OriginalString);

        var controls = await owner.GetAsync("/admin?tab=controls&conn=Ok&done=cache");
        Assert.Equal(HttpStatusCode.MovedPermanently, controls.StatusCode);
        Assert.Equal("/admin/controls?done=cache&conn=Ok", controls.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task Anonymous_old_tab_urls_do_not_redirect_to_the_new_pages()
    {
        using var f = FactoryWith(new FakeMightPulseClient());

        var res = await new AdminSession(f).GetAsync("/admin?tab=status");

        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.Equal("/signin", res.Headers.Location!.OriginalString.Split('?')[0]);
    }

    [Theory]
    [InlineData("/admin/settings")]
    [InlineData("/admin/controls")]
    [InlineData("/admin/status")]
    [InlineData("/admin/password")]
    public async Task New_admin_pages_require_the_owner(string url)
    {
        using var f = FactoryWith(new FakeMightPulseClient());

        var res = await new AdminSession(f).GetAsync(url);

        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.Equal("/signin", res.Headers.Location!.OriginalString.Split('?')[0]);
    }

    [Fact]
    public async Task Overview_is_the_admin_home()
    {
        using var f = FactoryWith(new FakeMightPulseClient());
        var owner = await AdminSession.SignedInAsync(f);

        var res = await owner.GetAsync("/admin");
        var html = await res.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Matches("<a[^>]*data-admin-nav=\"overview\"[^>]*aria-current=\"page\"", html);
        Assert.Contains("data-admin-cat=\"overview\"", html);
    }

    [Fact]
    public async Task Each_old_function_exists_on_its_new_page()
    {
        using var f = FactoryWith(new FakeMightPulseClient());
        var owner = await AdminSession.SignedInAsync(f);

        var settings = await (await owner.GetAsync("/admin/settings")).Content.ReadAsStringAsync();
        Assert.Contains("action=\"/admin/settings\"", settings);
        foreach (
            var name in new[]
            {
                "HomeKingdomId",
                "HomeAllianceTag",
                "SiteName",
                "Banner",
                "EnabledCultures",
                "DefaultCulture",
                "InteractiveDailyReserve",
                "PerIpPermitsPerMinute",
                "AutoRefreshAgeHours",
                "HomeScoresRefreshMinutes",
                "HomeDataRefreshMinutes",
                "RefreshLogRetentionDays",
            }
        )
            Assert.Contains($"name=\"{name}\"", settings);

        var controls = await (await owner.GetAsync("/admin/controls")).Content.ReadAsStringAsync();
        Assert.Contains("action=\"/admin/cached-only\"", controls);
        Assert.Contains("action=\"/admin/test-connection\"", controls);
        Assert.Contains("action=\"/admin/cache/clear\"", controls);
        Assert.Contains("href=\"/admin/backup\"", controls);
        Assert.Contains("data-cached-only=", controls);

        var status = await (await owner.GetAsync("/admin/status")).Content.ReadAsStringAsync();
        Assert.Contains("data-key-tier=", status);
        Assert.Contains("href=\"/admin/keys\"", status);
        Assert.Contains(">Reachable</span>", status);

        var password = await (await owner.GetAsync("/admin/password")).Content.ReadAsStringAsync();
        Assert.Contains("action=\"/admin/password\"", password);
        Assert.Contains("name=\"current\"", password);
        Assert.Contains("name=\"next\"", password);
    }

    /// <summary>Counts plan checks; answers at once so a check that does run never stalls a test.</summary>
    private sealed class CountingTester : IApiKeyTester
    {
        public int Calls;

        public Task<ApiKeyCheck> TestAsync(string key, CancellationToken ct = default)
        {
            Interlocked.Increment(ref Calls);
            return Task.FromResult(new ApiKeyCheck(MightPulseStatus.Ok, false));
        }
    }

    [Fact]
    public async Task No_admin_page_starts_an_outside_call_while_it_renders()
    {
        // Any outside call made by a page would be recorded by the factory or the tester, and its answer never comes.
        var factory = new FakeMightPulseClientFactory(new FakeMightPulseClient { UsageGate = new TaskCompletionSource().Task });
        var tester = new CountingTester();
        using var f = new SiteFactory().WithConfig("MightPulse:ApiKey", "").ConfigureTestServices(s =>
        {
            s.AddSingleton<IMightPulseClientFactory>(factory);
            s.AddSingleton<IApiKeyTester>(tester);
        });
        await f.Services.GetRequiredService<ApiKeyStore>().AddAsync("main", "kss_abcdef1234567890WXYZ");
        var owner = await AdminSession.SignedInAsync(f);

        // Pages that show no provider data: they return at once and start nothing.
        foreach (
            var url in new[]
            {
                "/admin",
                "/admin/settings",
                "/admin/controls",
                "/admin/password",
                "/admin/api-accounts",
                "/admin/users",
                "/admin/access",
                "/admin/plans",
                "/admin/traffic",
                "/admin/audit",
                "/admin/site-log",
                "/admin/events",
                "/admin/history",
                "/admin/style",
                "/admin/crawler",
                "/admin/providers",
                "/admin/blocking",
                "/admin/claims",
                "/admin/gift-codes",
                "/admin/gift-redeem",
                "/admin/bear-hunt",
            }
        )
            Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync(url).WaitAsync(TimeSpan.FromSeconds(10))).StatusCode);
        Assert.Empty(factory.Requests);
        Assert.Equal(0, tester.Calls);

        // Pages that show the usage: each returns at once. Only the first visit starts the one background check.
        foreach (var url in new[] { "/admin/keys", "/admin/usage", "/admin/status", "/admin/keys", "/admin/usage", "/admin/status" })
            Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync(url).WaitAsync(TimeSpan.FromSeconds(10))).StatusCode);
        await Eventually.UntilAsync(() => factory.Requests.Count > 0);
        Assert.Single(factory.Requests);
        Assert.Equal(1, tester.Calls);
    }

    [Fact]
    public async Task Status_key_list_is_paged_by_the_admin_page_size()
    {
        var keys = new FakeApiKeyStore();
        for (var id = 1; id <= 7; id++)
            keys.Add(id);
        using var f = new SiteFactory().ConfigureTestServices(s =>
        {
            s.AddSingleton<IMightPulseClient>(new FakeMightPulseClient());
            s.AddSingleton<IMightPulseClientFactory>(new FakeMightPulseClientFactory(new FakeMightPulseClient()));
            s.AddSingleton<IApiKeyStore>(keys);
        });
        var settings = f.Services.GetRequiredService<ISiteSettingsService>();
        await settings.SaveAsync((await settings.GetAsync()) with { AdminListPageSize = 5 });
        var owner = await AdminSession.SignedInAsync(f);

        var first = await (await owner.GetAsync("/admin/status")).Content.ReadAsStringAsync();
        Assert.Equal(5, Regex.Matches(first, "data-key-id=").Count);
        Assert.Contains("href=\"/admin/status?keys=2\"", first);

        var second = await (await owner.GetAsync("/admin/status?keys=2")).Content.ReadAsStringAsync();
        Assert.Equal(2, Regex.Matches(second, "data-key-id=").Count);

        var res = await owner.GetAsync("/admin/status?keys=99");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal(2, Regex.Matches(await res.Content.ReadAsStringAsync(), "data-key-id=").Count);
    }

    [Fact]
    public async Task Status_key_rows_start_closed()
    {
        var keys = new FakeApiKeyStore().Add(1).Add(2);
        using var f = new SiteFactory().ConfigureTestServices(s =>
        {
            s.AddSingleton<IMightPulseClient>(new FakeMightPulseClient());
            s.AddSingleton<IMightPulseClientFactory>(new FakeMightPulseClientFactory(new FakeMightPulseClient()));
            s.AddSingleton<IApiKeyStore>(keys);
        });
        var owner = await AdminSession.SignedInAsync(f);

        var html = await (await owner.GetAsync("/admin/status")).Content.ReadAsStringAsync();
        var folds = Regex.Matches(html, "<details[^>]*k-fold[^>]*>");

        Assert.Equal(2, folds.Count);
        foreach (Match fold in folds)
            Assert.DoesNotMatch("\\sopen[\\s>=]", fold.Value);
    }
}

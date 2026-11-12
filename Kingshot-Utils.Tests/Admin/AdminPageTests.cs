using System.Net;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Admin;

public class AdminPageTests
{
    private static SiteFactory FactoryWith(FakeMightPulseClient fake) =>
        new SiteFactory().ConfigureTestServices(s => s.AddSingleton<IMightPulseClient>(fake));

    private static Task<SiteSettings> Settings(SiteFactory f) =>
        f.Services.GetRequiredService<ISiteSettingsService>().GetAsync();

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
        };
        foreach (var (k, v) in overrides ?? new()) form[k] = v;
        return form;
    }

    [Fact]
    public async Task Saving_valid_home_alliance_persists()
    {
        var fake = new FakeMightPulseClient();
        fake.Alliance.Returns(new AllianceDto { Tag = "ABC" });
        using var f = FactoryWith(fake);
        var owner = await AdminSession.SignedInAsync(f);

        var res = await owner.PostFormAsync("/admin", "/admin/settings", Form());

        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        var s = await Settings(f);
        Assert.Equal(42, s.HomeKingdomId);
        Assert.Equal("ABC", s.HomeAllianceTag);
        Assert.Equal("Test Realm", s.SiteName);
        Assert.Equal("ar", s.DefaultCulture);
        Assert.Equal(["en", "ar"], s.EnabledCultures);
        Assert.Equal(2500, s.InteractiveDailyReserve);
        Assert.Equal(12, s.PerIpPermitsPerMinute);
        Assert.Equal(1, fake.Alliance.Calls);
    }

    [Fact]
    public async Task Saving_unknown_home_alliance_shows_error_and_does_not_persist()
    {
        var fake = new FakeMightPulseClient();
        fake.Alliance.Returns(MightPulseStatus.NotFound);
        using var f = FactoryWith(fake);
        var owner = await AdminSession.SignedInAsync(f);

        var res = await owner.PostFormAsync("/admin", "/admin/settings", Form());
        var html = await res.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains("data-admin-error=\"HomeAllianceNotFound\"", html);
        Assert.Equal(new SiteSettings().SiteName, (await Settings(f)).SiteName);
        Assert.Null((await Settings(f)).HomeAllianceTag);
    }

    [Fact]
    public async Task Saving_default_culture_not_in_enabled_list_is_rejected()
    {
        var fake = new FakeMightPulseClient();
        fake.Alliance.Returns(new AllianceDto());
        using var f = FactoryWith(fake);
        var owner = await AdminSession.SignedInAsync(f);

        var res = await owner.PostFormAsync("/admin", "/admin/settings",
            Form(new() { ["EnabledCultures"] = "en", ["DefaultCulture"] = "ar" }));

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains("data-admin-error=\"DefaultCultureNotEnabled\"", await res.Content.ReadAsStringAsync());
        Assert.Equal("Kingshot Utils", (await Settings(f)).SiteName);
    }

    [Fact]
    public async Task Saving_an_invalid_culture_code_is_rejected()
    {
        var fake = new FakeMightPulseClient();
        fake.Alliance.Returns(new AllianceDto());
        using var f = FactoryWith(fake);
        var owner = await AdminSession.SignedInAsync(f);

        var res = await owner.PostFormAsync("/admin", "/admin/settings",
            Form(new() { ["EnabledCultures"] = "en, not_a_culture!!", ["DefaultCulture"] = "en" }));

        Assert.Contains("data-admin-error=\"InvalidCulture\"", await res.Content.ReadAsStringAsync());
        Assert.Equal("Kingshot Utils", (await Settings(f)).SiteName);
    }

    [Fact]
    public async Task Status_never_contains_full_api_key()
    {
        using var f = FactoryWith(new FakeMightPulseClient());
        var owner = await AdminSession.SignedInAsync(f);

        var res = await owner.GetAsync("/admin");
        var html = await res.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.DoesNotContain("test-key", html);
        Assert.Contains("kss_…-key", html);
    }

    [Fact]
    public async Task Cached_only_toggle_updates_settings()
    {
        using var f = FactoryWith(new FakeMightPulseClient());
        var owner = await AdminSession.SignedInAsync(f);

        var on = await owner.PostFormAsync("/admin", "/admin/cached-only", new() { ["enabled"] = "true" });
        Assert.Equal(HttpStatusCode.Redirect, on.StatusCode);
        Assert.True((await Settings(f)).CachedOnlyMode);

        await owner.PostFormAsync("/admin", "/admin/cached-only", new() { ["enabled"] = "false" });
        Assert.False((await Settings(f)).CachedOnlyMode);
    }

    [Fact]
    public async Task Clear_cache_empties_the_cache()
    {
        using var f = FactoryWith(new FakeMightPulseClient());
        var cache = f.Services.GetRequiredService<MightPulseCache>();
        cache.Set("k", new MightPulseResult<UsageDto>(MightPulseStatus.Ok, new UsageDto()));
        var owner = await AdminSession.SignedInAsync(f);

        var res = await owner.PostFormAsync("/admin", "/admin/cache/clear", new());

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

        var res = await owner.PostFormAsync("/admin", "/admin/test-connection", new());
        var follow = await owner.GetAsync(res.Headers.Location!.OriginalString);

        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.Contains("data-connection=\"Unauthorized\"", await follow.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Password_change_with_wrong_current_is_rejected()
    {
        using var f = FactoryWith(new FakeMightPulseClient());
        var owner = await AdminSession.SignedInAsync(f);

        var res = await owner.PostFormAsync("/admin", "/admin/password",
            new() { ["current"] = "nope", ["next"] = "a-much-longer-secret" });

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains("data-admin-error=\"PasswordChangeFailed\"", await res.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Password_change_succeeds()
    {
        using var f = FactoryWith(new FakeMightPulseClient());
        var owner = await AdminSession.SignedInAsync(f);

        var res = await owner.PostFormAsync("/admin", "/admin/password",
            new() { ["current"] = AdminSession.OwnerPassword, ["next"] = "a-much-longer-secret" });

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
        Assert.StartsWith("/admin/login", res.Headers.Location!.AbsolutePath);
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
    public async Task Live_api_policy_returns_localized_429_after_permits_used()
    {
        using var f = new SiteFactory().ConfigureTestServices(s =>
            s.AddControllers().AddApplicationPart(typeof(LiveProbeController).Assembly));
        await f.Services.GetRequiredService<ISiteSettingsService>()
            .SaveAsync(new SiteSettings { PerIpPermitsPerMinute = 2 });
        var client = f.CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/__probe/live")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/__probe/live")).StatusCode);
        var third = await client.GetAsync("/__probe/live");

        Assert.Equal(HttpStatusCode.TooManyRequests, third.StatusCode);
        Assert.Contains("data-problem=\"QuotaExhausted\"", await third.Content.ReadAsStringAsync());
        Assert.True(third.Headers.Contains("Retry-After"));
    }

    [Fact(Skip = "until Task 10")]
    public async Task Live_api_rate_limit_returns_429_after_permits_used()
    {
        using var f = new SiteFactory();
        await f.Services.GetRequiredService<ISiteSettingsService>()
            .SaveAsync(new SiteSettings { PerIpPermitsPerMinute = 2 });
        var client = f.CreateClient();

        await client.GetAsync("/players/lookup?id=1");
        await client.GetAsync("/players/lookup?id=1");
        var third = await client.GetAsync("/players/lookup?id=1");

        Assert.Equal(HttpStatusCode.TooManyRequests, third.StatusCode);
    }
}

/// <summary>Test-only stand-in for the Task 10 live-data controllers: proves the "live-api" policy opts in by attribute.</summary>
[ApiController]
[EnableRateLimiting("live-api")]
public sealed class LiveProbeController : ControllerBase
{
    [HttpGet("/__probe/live")]
    public IActionResult Get() => Ok("ok");
}

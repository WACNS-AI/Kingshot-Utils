using System.Net;
using Kingshot_Utils.Data;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Diagnostics;
using Kingshot_Utils.Tests.Infrastructure;
using Kingshot_Utils.Traffic;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Admin;

public class UserAgentInfoTests
{
    [Theory]
    [InlineData(
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36",
        "desktop",
        "Windows",
        "Chrome",
        false
    )]
    [InlineData(
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36 Edg/131.0.0.0",
        "desktop",
        "Windows",
        "Edge",
        false
    )]
    [InlineData(
        "Mozilla/5.0 (iPhone; CPU iPhone OS 18_1 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.1 Mobile/15E148 Safari/604.1",
        "mobile",
        "iOS",
        "Safari",
        false
    )]
    [InlineData(
        "Mozilla/5.0 (Linux; Android 14; SM-S918B) AppleWebKit/537.36 (KHTML, like Gecko) SamsungBrowser/26.0 Chrome/122.0.0.0 Mobile Safari/537.36",
        "mobile",
        "Android",
        "Samsung Internet",
        false
    )]
    [InlineData(
        "Mozilla/5.0 (Linux; Android 13; SM-X700) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36",
        "tablet",
        "Android",
        "Chrome",
        false
    )]
    [InlineData(
        "Mozilla/5.0 (iPad; CPU OS 17_0 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/17.0 Mobile/15E148 Safari/604.1",
        "tablet",
        "iPadOS",
        "Safari",
        false
    )]
    [InlineData(
        "Mozilla/5.0 (Macintosh; Intel Mac OS X 14.5; rv:132.0) Gecko/20100101 Firefox/132.0",
        "desktop",
        "macOS",
        "Firefox",
        false
    )]
    [InlineData("Mozilla/5.0 (compatible; Googlebot/2.1; +http://www.google.com/bot.html)", "bot", null, null, true)]
    [InlineData("Mozilla/5.0 (compatible; Discordbot/2.0; +https://discordapp.com)", "bot", null, null, true)]
    [InlineData("curl/8.5.0", "bot", null, null, true)]
    [InlineData("python-requests/2.32.3", "bot", null, null, true)]
    [InlineData("", "unknown", null, null, true)]
    public void Parses_device_os_browser_and_bots(string ua, string device, string? os, string? browser, bool bot)
    {
        var info = UserAgentInfo.Parse(ua);
        Assert.Equal(device, info.Device);
        Assert.Equal(os, info.Os);
        Assert.Equal(browser, info.Browser);
        Assert.Equal(bot, info.IsBot);
    }

    [Theory]
    [InlineData("?q=abc&page=2", "?q=abc&page=2")]
    [InlineData("?code=SECRET&state=XYZ&returnUrl=%2F", "?code=***&state=***&returnUrl=***")]
    [InlineData("?token=a&apikey=b&x=1", "?token=***&apikey=***&x=1")]
    [InlineData("?%65dit=example&EDIT=second&page=2", "?edit=***&edit=***&page=2")]
    [InlineData("", null)]
    public void Query_strings_hide_secret_looking_values(string query, string? expected) =>
        Assert.Equal(expected, RequestLogMiddleware.RedactQuery(query));

    [Fact]
    public void ReferrersKeepOnlyTheUrlBeforeQueryAndFragment() =>
        Assert.Equal("https://example.com/sign-ups/event",
            RequestLogMiddleware.RefererWithoutQuery("https://example.com/sign-ups/event?edit=example#form"));

    [Theory]
    [InlineData("/css/site.css", true)]
    [InlineData("/lib/bootstrap/dist/js/bootstrap.bundle.min.js", true)]
    [InlineData("/favicon.ico", true)]
    [InlineData("/players/123", false)]
    [InlineData("/", false)]
    public void Static_files_are_recognised(string path, bool expected) => Assert.Equal(expected, RequestLogMiddleware.IsStatic(path));

    [Fact]
    public void Location_headers_are_trusted_only_through_a_trusted_proxy_and_utf8_cities_are_decoded()
    {
        static DefaultHttpContext Ctx(bool trusted)
        {
            var c = new DefaultHttpContext();
            c.Request.Path = "/players";
            c.Request.Headers["CF-IPCountry"] = "eg";
            c.Request.Headers["cf-region"] = "Cairo Governorate";
            // "القاهرة" as Kestrel hands it over: UTF-8 bytes read as Latin-1.
            c.Request.Headers["cf-ipcity"] = new string(System.Text.Encoding.UTF8.GetBytes("القاهرة").Select(b => (char)b).ToArray());
            if (trusted)
                c.Request.Headers["X-Original-For"] = "127.0.0.1:5000";
            return c;
        }

        var s = new SiteSettings();
        var via = RequestLogMiddleware.Build(Ctx(trusted: true), s, DateTime.UtcNow, TimeSpan.FromMilliseconds(12), failed: false)!;
        Assert.Equal("EG", via.Country);
        Assert.Equal("Cairo Governorate", via.Region);
        Assert.Equal("القاهرة", via.City);
        Assert.Equal(12, via.DurationMs);

        var direct = RequestLogMiddleware.Build(Ctx(trusted: false), s, DateTime.UtcNow, TimeSpan.Zero, failed: false)!;
        Assert.Null(direct.Country);
        Assert.Null(direct.City);
    }
}

public class RequestLogTests
{
    private const string Chrome =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";

    private static async Task<HttpResponseMessage> Get(SiteFactory f, string url, string ua = Chrome)
    {
        var c = f.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.TryAddWithoutValidation("User-Agent", ua);
        return await c.SendAsync(req);
    }

    private static async Task<IReadOnlyList<TrafficRow>> Rows(SiteFactory f, string? path = null, bool includeStatic = true)
    {
        await f.Services.GetRequiredService<RequestLogWriter>().FlushAsync();
        var q = new TrafficQuery(DateTime.UtcNow.AddHours(-1), DateTime.UtcNow.AddHours(1), Path: path, IncludeStatic: includeStatic);
        return (await f.Services.GetRequiredService<TrafficStats>().RowsAsync(q)).Rows;
    }

    [Fact]
    public async Task Requests_are_recorded_with_status_timing_and_client()
    {
        using var f = new SiteFactory();
        await Get(f, "/privacy?x=1");
        await Get(f, "/no-such-page");

        var ok = Assert.Single(await Rows(f, "/privacy"));
        Assert.Equal("GET", ok.Method);
        Assert.Equal(200, ok.Status);
        Assert.Equal("?x=1", ok.Query);
        Assert.Equal("desktop", ok.Device);
        Assert.Equal("Chrome", ok.Browser);
        Assert.Equal("Windows", ok.Os);
        Assert.False(ok.IsBot);
        Assert.Null(ok.UserId);

        Assert.Equal(404, Assert.Single(await Rows(f, "/no-such-page")).Status);
    }

    [Fact]
    public async Task Settings_switch_recording_off_and_skip_files_bots_and_query_strings()
    {
        using var f = new SiteFactory();
        var settings = f.Services.GetRequiredService<ISiteSettingsService>();
        await settings.SaveAsync(
            (await settings.GetAsync()) with
            {
                RequestLogStaticFiles = false,
                RequestLogBots = false,
                RequestLogQueryStrings = false,
            }
        );

        await Get(f, "/css/site.css");
        await Get(f, "/privacy", "curl/8.5.0");
        await Get(f, "/privacy?secret-ish=1");
        var rows = await Rows(f);
        var only = Assert.Single(rows);
        Assert.Equal("/privacy", only.Path);
        Assert.Null(only.Query);

        await settings.SaveAsync((await settings.GetAsync()) with { RequestLogEnabled = false });
        await Get(f, "/privacy");
        Assert.Single(await Rows(f));
    }

    [Fact]
    public async Task Requests_store_the_route_template_they_matched_and_null_when_none_matched()
    {
        using var f = new SiteFactory();
        await Get(f, "/players/1241");
        await Get(f, "/no-such-page");
        await f.Services.GetRequiredService<RequestLogWriter>().FlushAsync();

        var db = f.Services.GetRequiredService<IMySqlDb>();
        Assert.Equal("players/{id}", await db.ExecuteScalarAsync<string>("SELECT route FROM request_log WHERE path = '/players/1241'"));
        Assert.Null(await db.ExecuteScalarAsync<string>("SELECT route FROM request_log WHERE path = '/no-such-page'"));
    }

    [Fact]
    public async Task A_matched_action_that_throws_keeps_its_own_route_when_the_error_page_is_shown()
    {
        using var f = new SiteFactory()
            .WithEnvironment("Production")
            .ConfigureTestServices(s => s.AddControllersWithViews().AddApplicationPart(typeof(ThrowingPostController).Assembly));
        using var req = new HttpRequestMessage(HttpMethod.Post, "/__test/post-boom");
        req.Headers.Add("X-Forwarded-For", "203.0.113.9"); // through the tunnel: the exception handler shows the error page
        req.Headers.Add("X-Forwarded-Proto", "https");

        var res = await f.CreateClient().SendAsync(req);
        Assert.Equal(HttpStatusCode.InternalServerError, res.StatusCode);
        Assert.Contains("k-status__code", await res.Content.ReadAsStringAsync()); // the v2 error page shows its status code in this element

        await f.Services.GetRequiredService<RequestLogWriter>().FlushAsync();
        var db = f.Services.GetRequiredService<IMySqlDb>();
        Assert.Equal("__test/post-boom", await db.ExecuteScalarAsync<string>("SELECT route FROM request_log ORDER BY id DESC LIMIT 1"));
    }

    [Fact]
    public async Task Conventional_routes_are_stored_as_controller_and_action_not_their_template()
    {
        using var f = new SiteFactory();
        await Get(f, "/");
        await f.Services.GetRequiredService<RequestLogWriter>().FlushAsync();

        // The conventional template {controller=Home}/{action=Index}/{id?} is shared by every such page; the report needs the names.
        var db = f.Services.GetRequiredService<IMySqlDb>();
        Assert.Equal(
            "Home/Index",
            await db.ExecuteScalarAsync<string>("SELECT route FROM request_log WHERE path = '/' ORDER BY id DESC LIMIT 1")
        );
    }

    [Fact]
    public async Task Static_files_are_stored_without_a_route()
    {
        using var f = new SiteFactory();
        Assert.Equal(HttpStatusCode.OK, (await Get(f, "/css/site.css")).StatusCode);
        await f.Services.GetRequiredService<RequestLogWriter>().FlushAsync();

        // The asset is a route endpoint of its own; it must not become a row of the route report.
        var db = f.Services.GetRequiredService<IMySqlDb>();
        Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM request_log WHERE path = '/css/site.css'"));
        Assert.Null(await db.ExecuteScalarAsync<string>("SELECT route FROM request_log WHERE path = '/css/site.css'"));
    }

    [Fact]
    public async Task A_matched_route_that_answers_a_bodiless_error_keeps_its_route_template()
    {
        using var f = new SiteFactory();
        // A hidden feature answers the matched profile route with a bodiless 404, which the status-page re-run replaces.
        await f.Services.GetRequiredService<Kingshot_Utils.Features.Access.FeatureAccessStore>().SaveAsync("player.lookup", "off");

        Assert.Equal(HttpStatusCode.NotFound, (await Get(f, "/players/183828662")).StatusCode);
        await f.Services.GetRequiredService<RequestLogWriter>().FlushAsync();

        var db = f.Services.GetRequiredService<IMySqlDb>();
        Assert.Equal(
            "players/{id}",
            await db.ExecuteScalarAsync<string>("SELECT route FROM request_log WHERE path = '/players/183828662'")
        );
    }

    [Fact]
    public async Task Retention_prunes_old_rows()
    {
        using var f = new SiteFactory();
        var db = f.Services.GetRequiredService<IMySqlDb>();
        await db.ExecuteAsync(
            "INSERT INTO request_log (utc, method, path, status, duration_ms, device) VALUES (@old, 'GET', '/old', 200, 1, 'desktop')",
            new { old = DateTime.UtcNow.AddDays(-40) }
        );
        await f.Services.GetRequiredService<RequestLogWriter>().PruneAsync(DateTime.UtcNow.AddDays(-30));
        Assert.Equal(0, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM request_log WHERE path = '/old'"));
    }

    [Fact]
    public async Task Traffic_page_is_owner_only_and_shows_totals_rows_and_filters()
    {
        using var f = new SiteFactory();
        Assert.NotEqual(HttpStatusCode.OK, (await new AdminSession(f).GetAsync("/admin/traffic")).StatusCode);

        await Get(f, "/privacy");
        await Get(f, "/no-such-page");
        var admin = await AdminSession.SignedInAsync(f);

        var html = await (await admin.GetAsync("/admin/traffic")).Content.ReadAsStringAsync();
        Assert.Contains("data-request-path=\"/privacy\"", html);
        Assert.Contains("data-request-path=\"/no-such-page\"", html);
        Assert.Contains("data-stat=\"requests\"", html);

        var notFound = await (await admin.GetAsync("/admin/traffic?status=4xx")).Content.ReadAsStringAsync();
        Assert.Contains("data-request-path=\"/no-such-page\"", notFound);
        Assert.DoesNotContain("data-request-path=\"/privacy\"", notFound);

        var byPath = await (await admin.GetAsync("/admin/traffic?range=7d&path=privacy")).Content.ReadAsStringAsync();
        Assert.Contains("data-request-path=\"/privacy\"", byPath);
        Assert.DoesNotContain("data-request-path=\"/no-such-page\"", byPath);
    }

    [Fact]
    public async Task Traffic_settings_save_and_validate()
    {
        using var f = new SiteFactory();
        var admin = await AdminSession.SignedInAsync(f);
        var settings = f.Services.GetRequiredService<ISiteSettingsService>();

        var bad = await admin.PostFormAsync(
            "/admin/traffic",
            "/admin/traffic/settings",
            new() { ["enabled"] = "true", ["retentionDays"] = "99999" }
        );
        Assert.Contains("error=range", bad.Headers.Location!.OriginalString);

        var ok = await admin.PostFormAsync(
            "/admin/traffic",
            "/admin/traffic/settings",
            new()
            {
                ["enabled"] = "true",
                ["retentionDays"] = "0",
                ["bots"] = "true",
                ["routeLatencyRows"] = "10",
                ["routeLatencyMinSamples"] = "5",
            }
        );
        Assert.Contains("done=saved", ok.Headers.Location!.OriginalString);
        var s = await settings.GetAsync();
        Assert.True(s.RequestLogEnabled);
        Assert.Equal(0, s.RequestLogRetentionDays); // forever
        Assert.True(s.RequestLogBots);
        Assert.False(s.RequestLogStaticFiles);
        Assert.False(s.RequestLogOwner);
        Assert.Equal(10, s.RouteLatencyRows);
        Assert.Equal(5, s.RouteLatencyMinSamples);
    }
}

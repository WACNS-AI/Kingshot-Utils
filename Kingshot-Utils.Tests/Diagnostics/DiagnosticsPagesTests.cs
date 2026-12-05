using Kingshot_Utils.Paging;
using System.Net;
using Kingshot_Utils.Data;
using Kingshot_Utils.Diagnostics;
using Kingshot_Utils.Models;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Diagnostics;

public class DiagnosticsPagesTests
{
    private const string Trace = "abcdef0123456789abcdef0123456789";

    private static async Task SeedTraceAsync(SiteFactory f)
    {
        var db = f.Services.GetRequiredService<IMySqlDb>();
        var now = DateTime.UtcNow;
        await db.ExecuteAsync(
            "INSERT INTO request_log (utc, method, path, status, duration_ms, device, is_bot, is_static, is_owner, trace_id) "
                + "VALUES (@now, 'GET', '/players/42', 500, 12, 'desktop', 0, 0, 0, @t)",
            new { now, t = Trace }
        );
        await db.ExecuteAsync(
            "INSERT INTO audit_log (utc, actor_admin_cookie, action, outcome, trace_id) VALUES (@now, 1, 'admin.seeded-action', 'ok', @t)",
            new { now, t = Trace }
        );
        await db.ExecuteAsync(
            "INSERT INTO app_log (utc, level, category, message, trace_id) VALUES (@now, 'Warning', 'Kingshot_Utils.Seed', 'seeded-log-line', @t)",
            new { now, t = Trace }
        );
        await f
            .Services.GetRequiredService<ErrorLog>()
            .RecordAsync(new InvalidOperationException("seeded-failure"), Trace, "request", null, CancellationToken.None);
    }

    [Theory]
    [InlineData("/admin/errors")]
    [InlineData("/admin/logs")]
    [InlineData("/admin/trace/" + Trace)]
    public async Task Only_the_owner_can_open_diagnostics(string url)
    {
        using var f = new SiteFactory();
        var anonymous = f.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        Assert.NotEqual(HttpStatusCode.OK, (await anonymous.GetAsync(url)).StatusCode);
        var owner = await AdminSession.SignedInAsync(f);
        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync(url)).StatusCode);
    }

    [Fact]
    public async Task Errors_page_finds_an_error_by_reference_prefix()
    {
        using var f = new SiteFactory();
        await SeedTraceAsync(f);
        var owner = await AdminSession.SignedInAsync(f);

        var found = await (await owner.GetAsync("/admin/errors?ref=ABCDEF01")).Content.ReadAsStringAsync();
        var missed = await (await owner.GetAsync("/admin/errors?ref=ffffffff")).Content.ReadAsStringAsync();

        Assert.Contains("seeded-failure", found);
        Assert.Contains($"href=\"/admin/trace/{Trace}\"", found);
        Assert.DoesNotContain("seeded-failure", missed);
    }

    [Fact]
    public async Task Error_detail_shows_the_stack_left_to_right()
    {
        using var f = new SiteFactory();
        await SeedTraceAsync(f);
        var owner = await AdminSession.SignedInAsync(f);
        var id = (await f.Services.GetRequiredService<ErrorLog>().SearchAsync(null, null, KeysetRequest.FirstPage(50), CancellationToken.None)).Rows[0].Id;

        var html = await (await owner.GetAsync($"/admin/errors/{id}")).Content.ReadAsStringAsync();

        Assert.Contains("<pre dir=\"ltr\"", html);
        Assert.Contains("System.InvalidOperationException: seeded-failure", html);
    }

    [Fact]
    public async Task Trace_page_joins_request_errors_logs_and_audit()
    {
        using var f = new SiteFactory();
        await SeedTraceAsync(f);
        var owner = await AdminSession.SignedInAsync(f);

        var html = await (await owner.GetAsync($"/admin/trace/{Trace}")).Content.ReadAsStringAsync();

        Assert.Contains("data-trace-kind=\"request\"", html);
        Assert.Contains("data-trace-kind=\"error\"", html);
        Assert.Contains("data-trace-kind=\"log\"", html);
        Assert.Contains("data-trace-kind=\"audit\"", html);
        Assert.Contains("/players/42", html);
        Assert.Contains("seeded-log-line", html);
        Assert.Contains("admin.seeded-action", html);
    }

    [Fact]
    public async Task Logs_page_filters_by_level_and_text()
    {
        using var f = new SiteFactory();
        var db = f.Services.GetRequiredService<IMySqlDb>();
        await db.ExecuteAsync(
            "INSERT INTO app_log (utc, level, category, message) VALUES (UTC_TIMESTAMP(6), 'Warning', 'A', 'alpha-line'), (UTC_TIMESTAMP(6), 'Error', 'B', 'beta-line')"
        );
        var owner = await AdminSession.SignedInAsync(f);

        var errors = await (await owner.GetAsync("/admin/logs?level=Error")).Content.ReadAsStringAsync();
        var alpha = await (await owner.GetAsync("/admin/logs?q=alpha")).Content.ReadAsStringAsync();

        Assert.Contains("beta-line", errors);
        Assert.DoesNotContain("alpha-line", errors);
        Assert.Contains("alpha-line", alpha);
        Assert.DoesNotContain("beta-line", alpha);
    }

    [Fact]
    public async Task Owner_sets_retention_and_level_within_bounds()
    {
        using var f = new SiteFactory();
        var owner = await AdminSession.SignedInAsync(f);
        var settings = f.Services.GetRequiredService<ISiteSettingsService>();

        await owner.PostFormAsync("/admin/logs", "/admin/logs/settings", new() { ["retentionDays"] = "7", ["level"] = "Information" });
        await owner.PostFormAsync("/admin/errors", "/admin/errors/settings", new() { ["retentionDays"] = "90" });
        var saved = await settings.GetAsync();
        Assert.Equal(7, saved.AppLogRetentionDays);
        Assert.Equal("Information", saved.AppLogMinLevel);
        Assert.Equal(90, saved.ErrorLogRetentionDays);

        var bad = await owner.PostFormAsync("/admin/logs", "/admin/logs/settings", new() { ["retentionDays"] = "7", ["level"] = "Trace" });
        Assert.Contains("error=", bad.Headers.Location?.OriginalString ?? "");
        Assert.Equal("Information", (await settings.GetAsync()).AppLogMinLevel);
    }

    [Fact]
    public async Task Traffic_and_audit_rows_link_to_their_trace()
    {
        using var f = new SiteFactory();
        await SeedTraceAsync(f);
        var owner = await AdminSession.SignedInAsync(f);

        var audit = await (await owner.GetAsync("/admin/audit")).Content.ReadAsStringAsync();
        var traffic = await (await owner.GetAsync("/admin/traffic")).Content.ReadAsStringAsync();

        Assert.Contains($"href=\"/admin/trace/{Trace}\"", audit);
        Assert.Contains($"href=\"/admin/trace/{Trace}\"", traffic);
    }

    [Fact]
    public async Task Diagnostics_pages_render_in_arabic()
    {
        using var f = new SiteFactory();
        var owner = await AdminSession.SignedInAsync(f);
        owner.SetCookie(".AspNetCore.Culture", "c%3Dar%7Cuic%3Dar");

        var errors = await (await owner.GetAsync("/admin/errors")).Content.ReadAsStringAsync();
        var logs = await (await owner.GetAsync("/admin/logs")).Content.ReadAsStringAsync();

        Assert.Contains("dir=\"rtl\"", errors);
        Assert.Contains("الأخطاء", errors);
        Assert.Contains("السجلات", logs);
    }

    private static SiteFactory FailingSite() =>
        new SiteFactory()
            .WithEnvironment("Production")
            .ConfigureTestServices(s =>
            {
                s.AddSingleton<IStartupFilter>(new FailingPagesStartupFilter("page-boom"));
                s.AddControllersWithViews().AddApplicationPart(typeof(ThrowingPostController).Assembly);
            });

    [Fact]
    public async Task Error_page_links_home_and_back_to_the_failed_page()
    {
        using var f = FailingSite();

        var html = await (await f.CreateClient().GetAsync("/__test/boom?page=2")).Content.ReadAsStringAsync();

        Assert.Contains("href=\"/\"", html);
        Assert.Matches("""<a\b[^>]*\bdata-error-retry\b[^>]*\bhref="/__test/boom\?page=2"|<a\b[^>]*\bhref="/__test/boom\?page=2"[^>]*\bdata-error-retry""", html); // the v2 button writes its own attributes
    }

    [Fact]
    public async Task Error_page_omits_retry_for_post_and_offsite_paths()
    {
        using var f = FailingSite();

        var res = await f.CreateClient().PostAsync("/__test/post-boom", new FormUrlEncodedContent([]));
        var html = await res.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.InternalServerError, res.StatusCode);
        Assert.Contains("href=\"/\"", html);
        Assert.DoesNotContain("data-error-retry", html);
        Assert.Null(ErrorViewModel.SafeRetryPath("GET", "//evil.example/x", ""));
        Assert.Null(ErrorViewModel.SafeRetryPath("GET", @"/\evil.example/x", ""));
        Assert.Null(ErrorViewModel.SafeRetryPath("GET", "evil.example", ""));
        Assert.Null(ErrorViewModel.SafeRetryPath("POST", "/players/123", ""));
        Assert.Equal("/players/123?x=1", ErrorViewModel.SafeRetryPath("GET", "/players/123", "?x=1"));
    }
}

/// <summary>A form POST that fails, so the error page can be checked for a request that must not be retried.</summary>
[AllowAnonymous]
[IgnoreAntiforgeryToken]
public sealed class ThrowingPostController : Controller
{
    [HttpPost("__test/post-boom")]
    public IActionResult Boom() => throw new InvalidOperationException("post-boom");
}

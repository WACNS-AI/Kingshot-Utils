using System.Net;
using System.Text.RegularExpressions;
using Kingshot_Utils.Admin;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.V2;

/// <summary>Test-only controller: renders the admin nav partial for a chosen current page (the real Razor output).</summary>
public sealed class AdminNavProbeController : Controller
{
    [HttpGet("/__test/k/admin-nav/{section}")]
    public IActionResult Nav(string section, [FromQuery] bool sheet = false) => PartialView("K/_AdminNav", (section, sheet));

    [HttpGet("/__test/k/admin-nav-none")]
    public IActionResult NavNone() => PartialView("K/_AdminNav", ((string?)null, false));
}

/// <summary>The v2 owner shell (_AdminLayout, K/_AdminNav) and the admin bundle that only it loads.</summary>
public class AdminShellTests
{
    private static string CssDir => Path.Combine(Features.SiteCssTests.RepoRoot(), "Kingshot-Utils", "wwwroot", "css");

    private static SiteFactory NewFactory() =>
        new SiteFactory().ConfigureTestServices(s => s.AddControllersWithViews().AddApplicationPart(typeof(AdminNavProbeController).Assembly));

    private static async Task<string> OwnerPageAsync(SiteFactory f, string path = "/admin/style", string? cookie = null)
    {
        var owner = await AdminSession.SignedInAsync(f);
        if (cookie is not null)
            owner.SetCookie(".AspNetCore.Culture", cookie);
        var res = await owner.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return await res.Content.ReadAsStringAsync();
    }

    [Fact]
    public async Task Admin_pages_load_admin_css()
    {
        using var f = NewFactory();
        var html = await OwnerPageAsync(f);

        var app = html.IndexOf("/css/app.min.css", StringComparison.Ordinal);
        var admin = html.IndexOf("/css/admin.min.css", StringComparison.Ordinal);
        Assert.True(app >= 0, "no app.min.css");
        Assert.True(admin > app, "admin.min.css must follow app.min.css");
        Assert.Single(Regex.Matches(html, "admin[.]min[.]css"));
        // The v2 shell with its admin chrome: sidebar, the phone sheet and a labelled landmark for each.
        Assert.Contains("class=\"k-adm-side\"", html);
        Assert.Contains("data-k-sheet=\"admin-menu\"", html);
        Assert.Contains("<dialog class=\"k-sheet\" id=\"admin-menu\"", html);
        Assert.Contains("action=\"/admin/logout\"", html);
        Assert.All(Regex.Matches(html, "<nav [^>]*>").Select(m => m.Value), tag => Assert.Contains("aria-label=\"", tag));
    }

    [Fact]
    public async Task Admin_shell_mirrors_in_arabic()
    {
        using var f = NewFactory();
        var html = await OwnerPageAsync(f, cookie: "c=ar|uic=ar");

        Assert.Contains("<html lang=\"ar\" dir=\"rtl\"", html);
        Assert.Contains("تسجيل الخروج", html);
    }

    [Fact]
    public async Task Public_pages_never_load_admin_css()
    {
        using var f = NewFactory();
        foreach (var path in new[] { "/privacy", "/plans" })
        {
            var res = await f.CreateClient().GetAsync(path);
            var html = await res.Content.ReadAsStringAsync();
            Assert.DoesNotContain("admin.min.css", html);
            Assert.DoesNotContain("admin.css", html);
        }
    }

    [Fact]
    public void Admin_bundle_within_40_KB()
    {
        foreach (var file in new[] { "admin.css", "admin.min.css" })
        {
            var size = new FileInfo(Path.Combine(CssDir, file)).Length;
            Assert.True(size <= 40 * 1024, $"{file} is {size} bytes");
        }
    }

    [Fact]
    public async Task Admin_nav_marks_current_page()
    {
        using var f = NewFactory();
        var res = await new UserSession(f).GetAsync("/__test/k/admin-nav/users");
        var html = await res.Content.ReadAsStringAsync();

        // Exactly one page is current; it is Users, and its category is open.
        var current = Regex.Matches(html, "<a [^>]*aria-current=\"page\"[^>]*>").Select(m => m.Value).ToList();
        var only = Assert.Single(current);
        Assert.Contains("href=\"/admin/users\"", only);
        Assert.Matches("<details class=\"k-adm-cat\" data-admin-cat=\"members\" open", html);
        Assert.DoesNotMatch("<details class=\"k-adm-cat\" data-admin-cat=\"site\" open", html);
        // Every owner page is reachable.
        foreach (var s in AdminNavigation.Categories.SelectMany(c => c.Sections))
            Assert.Contains($"href=\"{s.Href}\"", html);
    }

    [Fact]
    public async Task Admin_nav_on_a_page_outside_the_map_marks_nothing_and_opens_every_category()
    {
        using var f = NewFactory();
        var html = await (await new UserSession(f).GetAsync("/__test/k/admin-nav-none")).Content.ReadAsStringAsync();

        Assert.DoesNotContain("aria-current", html);
        Assert.Equal(AdminNavigation.Categories.Count, Regex.Matches(html, "<details class=\"k-adm-cat\"[^>]* open").Count);
    }

    [Theory]
    [InlineData("/admin", "overview")]
    [InlineData("/admin/", "overview")]
    [InlineData("/admin/data/reset", "datareset")]
    [InlineData("/admin/data", "data")]
    [InlineData("/admin/users/12/edit", "users")]
    [InlineData("/admin/style", null)]
    [InlineData("/players", null)]
    public void Section_is_found_from_the_path(string path, string? expected) =>
        Assert.Equal(expected, AdminSectionLocator.IdFor(path));
}

using System.Net;
using System.Text.RegularExpressions;
using Kingshot_Utils.Admin;
using Kingshot_Utils.Tests.Accounts;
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
        new SiteFactory().ConfigureTestServices(s => s.AddShellProbes());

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
        // The two copies of the menu are told apart for a screen reader.
        Assert.Contains("aria-label=\"Admin sections\"", html);
        Assert.Contains("aria-label=\"Admin menu\"", html);
        Assert.Contains("action=\"/admin/logout\"", html);
        Assert.All(Regex.Matches(html, "<nav [^>]*>").Select(m => m.Value), tag => Assert.Contains("aria-label=\"", tag));
    }

    private static SiteFactory SignInFactory() =>
        Infrastructure.TestSignInStartupFilter.UseTestSignIn(NewFactory());

    [Fact]
    public async Task Anonymous_visitors_get_a_bare_bar_without_the_owner_chrome()
    {
        using var f = NewFactory();
        var res = await f.CreateClient().GetAsync("/admin/__probe/x");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        AssertBare(await res.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Signed_in_non_owners_get_a_bare_bar_without_the_owner_chrome()
    {
        using var f = SignInFactory();
        var user = await UserSession.SignedInAsync(f, SignInFlowTests.Id("Google", "plain", name: "Plain"));
        var res = await user.GetAsync("/admin/users/__probe?status=1&done=1");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var html = await res.Content.ReadAsStringAsync();
        AssertBare(html);
        Assert.DoesNotContain("data-admin-status", html);
    }

    private static void AssertBare(string html)
    {
        Assert.Contains("class=\"k-adm-top\"", html);
        Assert.Contains("k-brand", html);
        Assert.Contains("Probe page", html);
        Assert.DoesNotContain("k-adm-side", html);
        Assert.DoesNotContain("admin-menu", html);
        Assert.DoesNotContain("k-adm-nav", html);
        Assert.DoesNotContain("/admin/logout", html);
        Assert.DoesNotContain("k-adm-where", html);
        Assert.DoesNotContain("k-adm-menu-btn", html);
        Assert.DoesNotContain("href=\"/admin/users\"", html);
    }

    [Fact]
    public async Task Shell_derives_the_section_from_the_path_and_labels_the_area()
    {
        using var f = NewFactory();
        var html = await OwnerPageAsync(f, "/admin/users/__probe");

        // One in the sidebar, one in the phone sheet: the same page.
        var current = Regex.Matches(html, "<a [^>]*aria-current=\"page\"[^>]*>").Select(m => m.Value).ToList();
        Assert.Equal(2, current.Count);
        Assert.All(current, c => Assert.Contains("href=\"/admin/users\"", c));
        Assert.Matches("<span class=\"k-adm-where-cat\" data-admin-where>Members &amp; access</span>", html);
        Assert.Contains("<span class=\"k-adm-where-root\">Owner</span>", html);
    }

    [Fact]
    public async Task Section_viewdata_overrides_the_path()
    {
        using var f = NewFactory();
        var html = await OwnerPageAsync(f, "/admin/__probe/x?section=traffic");

        // One in the sidebar, one in the phone sheet: the same page.
        var current = Regex.Matches(html, "<a [^>]*aria-current=\"page\"[^>]*>").Select(m => m.Value).ToList();
        Assert.Equal(2, current.Count);
        Assert.All(current, c => Assert.Contains("href=\"/admin/traffic\"", c));
        Assert.Contains("data-admin-where>Monitoring</span>", html);
    }

    [Fact]
    public async Task Done_flash_carries_its_code_and_message()
    {
        using var f = NewFactory();
        var with = await OwnerPageAsync(f, "/admin/__probe/x?done=1");
        Assert.Matches("<div class=\"k-adm-flash\" role=\"status\" data-admin-done=\"probe-saved\">", with);
        Assert.Contains("Settings saved.", with);

        var without = await OwnerPageAsync(f, "/admin/__probe/x");
        Assert.DoesNotContain("data-admin-done", without);
    }

    [Fact]
    public async Task Status_chip_shows_its_tone_and_text()
    {
        using var f = NewFactory();
        var html = await OwnerPageAsync(f, "/admin/__probe/x?status=1");

        Assert.Contains("<span class=\"k-adm-status k-adm-status--ok\" data-admin-status=\"ok\" role=\"status\">All good</span>", html);
        Assert.DoesNotContain("data-admin-status", await OwnerPageAsync(f, "/admin/__probe/x"));
    }

    [Fact]
    public async Task Admin_shell_renders_no_layout_hooks()
    {
        using var f = NewFactory();
        var html = await OwnerPageAsync(f, "/admin/__probe/x");

        Assert.DoesNotContain("LayoutHook", html);
        Assert.DoesNotContain("data-slot", html);
        Assert.DoesNotContain("k-search-slot", html);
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

    // What an owner downloads is the minified file; BudgetTests holds its bound (the readable admin.css carries the comments and is not served).
    [Fact]
    public void Admin_bundle_within_40_KB()
    {
        var size = new FileInfo(Path.Combine(CssDir, "admin.min.css")).Length;
        Assert.True(size <= 40 * 1024, $"admin.min.css is {size} bytes");
    }

    [Fact]
    public async Task Admin_nav_marks_current_page()
    {
        using var f = NewFactory();
        var owner = await AdminSession.SignedInAsync(f); // the full menu is the owner's; anyone else gets the staff pages only
        var res = await owner.GetAsync("/__test/k/admin-nav/users");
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
        var owner = await AdminSession.SignedInAsync(f);
        var html = await (await owner.GetAsync("/__test/k/admin-nav-none")).Content.ReadAsStringAsync();

        Assert.DoesNotContain("aria-current", html);
        Assert.Equal(AdminNavigation.Categories.Count(c => c.Sections.Count > 0), Regex.Matches(html, "<details class=\"k-adm-cat\"[^>]* open").Count);
    }

    [Theory]
    [InlineData("/admin", "overview")]
    [InlineData("/admin/", "overview")]
    [InlineData("/admin/data/reset", "datareset")]
    [InlineData("/admin/data", "data")]
    [InlineData("/admin/users/12/edit", "users")]
    [InlineData("/admin/style", "style")]
    [InlineData("/admin/alliances/240/ABC/accent", "allianceaccents")]
    [InlineData("/admin/nothing", null)]
    [InlineData("/players", null)]
    public void Section_is_found_from_the_path(string path, string? expected) =>
        Assert.Equal(expected, AdminSectionLocator.IdFor(path));
}

using System.Net;
using System.Security.Claims;
using System.Text.RegularExpressions;
using Kingshot_Utils.Features.Shell;
using Kingshot_Utils.Features.Theming;
using Kingshot_Utils.Localization;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Kingshot_Utils.Tests.V2;

/// <summary>Final-review fixes of the shell: one theme read per request, sheets that open without scripts, the right-to-left and per-theme details.</summary>
public class ShellFinalReviewTests
{
    private static string Root => Features.SiteCssTests.RepoRoot();

    private static string Css(string area, string file) =>
        File.ReadAllText(Path.Combine(Root, "Kingshot-Utils", "wwwroot", "css", "v2", area, file)).Replace("\r\n", "\n");

    private static string Source(params string[] parts) =>
        File.ReadAllText(Path.Combine([Root, "Kingshot-Utils", .. parts])).Replace("\r\n", "\n");

    private sealed class FakeSettings(SiteSettings settings) : ISiteSettingsService
    {
        public Task<SiteSettings> GetAsync(CancellationToken ct = default) => Task.FromResult(settings);

        public Task SaveAsync(SiteSettings s, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class CountingPreferences(ThemeId saved) : IUserPreferenceStore
    {
        public int Reads { get; private set; }

        public Task<ThemeId?> GetThemeAsync(long userId, CancellationToken ct)
        {
            Reads++;
            return Task.FromResult<ThemeId?>(saved);
        }

        public Task SetThemeAsync(long userId, ThemeId theme, CancellationToken ct) => Task.CompletedTask;
    }

    private sealed class FixedTheme(ThemeId theme) : IThemeResolver
    {
        public Task<ThemeId> ResolveAsync(HttpContext ctx, CancellationToken ct) => Task.FromResult(theme);
    }

    [Fact]
    public async Task The_theme_is_read_once_per_request_however_often_it_is_asked()
    {
        var prefs = new CountingPreferences(ThemeId.Jade);
        var resolver = new ThemeResolver(
            new SafeSiteSettings(new FakeSettings(new SiteSettings()), NullLogger<SafeSiteSettings>.Instance),
            prefs
        );
        var ctx = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "7"), new Claim(ClaimTypes.Name, "x")], "test")),
        };

        var shell = await resolver.ResolveAsync(ctx, CancellationToken.None);
        var hook = await resolver.ResolveAsync(ctx, CancellationToken.None);

        Assert.Equal(ThemeId.Jade, shell);
        Assert.Equal(shell, hook);
        Assert.Equal(1, prefs.Reads);

        // A second request is worked out afresh.
        await resolver.ResolveAsync(new DefaultHttpContext { User = ctx.User }, CancellationToken.None);
        Assert.Equal(2, prefs.Reads);
    }

    private static async Task<string> PageAsync(SiteFactory f, string path = "/__test/k/app-shell")
    {
        var owner = await AdminSession.SignedInAsync(f);
        var res = await owner.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return await res.Content.ReadAsStringAsync();
    }

    private static SiteFactory Factory(ThemeId? theme = null)
    {
        var f = new SiteFactory().ConfigureTestServices(s => s.AddShellProbes());
        return theme is { } t ? f.ConfigureTestServices(s => s.AddSingleton<IThemeResolver>(new FixedTheme(t))) : f;
    }

    [Fact]
    public async Task Sheet_triggers_are_links_to_their_dialog_so_they_work_without_scripts()
    {
        using var f = Factory();
        var html = await PageAsync(f);

        Assert.Matches("<a class=\"k-tab\" href=\"#more-sheet\"[^>]*data-k-sheet=\"more-sheet\"", html);
        Assert.Matches("<a class=\"k-studio-open\" href=\"#studio-sheet\"[^>]*data-k-sheet=\"studio-sheet\"", html);
        Assert.DoesNotContain("commandfor", html);
        Assert.DoesNotContain("command=\"show-modal\"", html);
        // The dialog closes with a link to "#" (no script) that sheet.js turns into close(); no form method=dialog is left.
        Assert.Matches("<dialog class=\"k-sheet\" id=\"more-sheet\".*?<a class=\"k-sheet-close\" href=\"#\" data-k-sheet-close", Regex.Replace(html, @"\s+", " "));
        Assert.DoesNotContain("k-sheet-close-form", html);
    }

    [Fact]
    public async Task The_admin_menu_trigger_is_a_link_to_the_menu_sheet()
    {
        using var f = Factory();
        var html = await PageAsync(f, "/admin/__probe/x");

        Assert.Matches("<a class=\"k-adm-menu-btn\" href=\"#admin-menu\" data-k-sheet=\"admin-menu\"", html);
        Assert.DoesNotContain("commandfor", html);
        Assert.Contains("<dialog class=\"k-sheet\" id=\"admin-menu\"", html);
    }

    [Fact]
    public void The_target_rule_shows_a_sheet_without_scripts_and_sheet_js_takes_over_the_click()
    {
        var css = Css("app", "43-sheet.css");
        Assert.Matches(@"\.k-sheet:target:not\(\[open\]\)\s*\{[^}]*position: fixed;[^}]*display: flex;", css);

        var js = Source("wwwroot", "js", "k", "sheet.js");
        Assert.Contains("e.preventDefault();", js);
        Assert.Contains("[data-k-sheet-close]", js);
        // Escape and focus return stay the dialog's own: showModal() plus a focus() on the trigger at close.
        Assert.Contains("dialog.showModal()", js);
        Assert.Contains("trigger.focus()", js);
        // A shared #more-sheet address opens the modal and drops the hash, so the two views never show at once.
        Assert.Contains("history.replaceState", js);
    }

    [Fact]
    public void The_style_guide_sheet_sample_uses_the_link_form_too()
    {
        var samples = Source("Features", "StyleGuide", "Views", "AdminStyleGuide", "_Samples.cshtml");
        Assert.DoesNotContain("commandfor", samples);
        Assert.Contains("href=\"#@(p)sheet-demo\" data-k-sheet=\"@(p)sheet-demo\"", samples);
    }

    [Fact]
    public void Safe_area_insets_are_physical_so_the_notch_is_cleared_in_right_to_left_too()
    {
        foreach (var (area, file) in new[] { ("app", "10-shell.css"), ("admin", "10-shell.css") })
        {
            var css = Css(area, file);
            Assert.DoesNotMatch(@"(padding-inline|inset-inline|margin-inline):[^;]*safe-area-inset-(left|right)", css);
            Assert.Matches(@"(padding|)-?left: max\([^;]*safe-area-inset-left", css);
            Assert.Contains("safe-area-inset-right", css);
        }

        var shell = Css("app", "10-shell.css");
        Assert.Matches(@"\.k-tabbar \{[^}]*left: max\([^}]*right: max\(", shell);
    }

    [Fact]
    public void The_switch_thumb_mirrors_through_an_rtl_ancestor_not_dir_pseudo_class()
    {
        var css = Css("app", "21-forms.css");
        Assert.DoesNotContain(":dir(rtl)", css.Substring(css.IndexOf(".k-check-input", StringComparison.Ordinal)));
        Assert.Contains("[dir=\"rtl\"] .k-switch .k-check-input::before", css);
        Assert.Contains("[dir=\"rtl\"] .k-switch .k-check-input:checked::before", css);
    }

    [Fact]
    public void Admin_pages_opt_out_of_the_page_fade_because_they_load_no_transitions_script()
    {
        Assert.Matches(@"(?m)^@view-transition \{\s*navigation: none;\s*\}", Css("admin", "10-shell.css"));
        Assert.Matches(@"(?m)^@view-transition \{\s*navigation: auto;", Css("app", "06-transitions.css"));
        var admin = Source("Views", "Shared", "_AdminLayout.cshtml");
        Assert.DoesNotContain("transitions.js", admin);
        Assert.DoesNotContain("LayoutHookTransitions", admin);
    }

    [Fact]
    public void The_generated_css_header_names_the_real_sources()
    {
        Assert.DoesNotContain("wwwroot/css/src", SiteCssHeader());
        Assert.Contains("wwwroot/css/v2/app", SiteCssHeader());
        Assert.Contains("wwwroot/css/v2/admin", SiteCssHeader());
        Assert.StartsWith(SiteCssHeader(), File.ReadAllText(Path.Combine(Root, "Kingshot-Utils", "wwwroot", "css", "app.css")).Replace("\r\n", "\n"));
    }

    private static string SiteCssHeader() => SiteCss.Header;

    [Theory]
    [InlineData(ThemeId.Day, "mark.svg")]
    [InlineData(ThemeId.Night, "mark-on-dark.svg")]
    [InlineData(ThemeId.Ember, "mark-on-dark.svg")]
    public async Task The_top_bar_crest_fits_the_ground_of_the_theme(ThemeId theme, string mark)
    {
        using var f = Factory(theme);
        var html = await PageAsync(f);

        var crest = Regex.Match(html, "<[^>]*class=\"k-brand-mark\"[^>]*>").Value;
        Assert.Contains($"src=\"/img/k/{mark}", crest);
        Assert.DoesNotContain("<picture>", html);
    }

    [Fact]
    public async Task Auto_picks_the_crest_by_the_device_colour_scheme()
    {
        using var f = Factory(ThemeId.Auto);
        var html = await PageAsync(f);

        Assert.Matches("<picture>\\s*<source media=\"\\(prefers-color-scheme: dark\\)\" srcset=\"/img/k/mark-on-dark.svg\"/>\\s*<img class=\"k-brand-mark\" src=\"/img/k/mark.svg", html);
    }

    [Fact]
    public async Task The_admin_top_bar_uses_the_same_crest_rule()
    {
        using var f = Factory(ThemeId.Day);
        var html = await PageAsync(f, "/admin/__probe/x");

        Assert.Contains("class=\"k-brand-mark\"", html);
        Assert.Contains("src=\"/img/k/mark.svg", html);
    }
}

using System.Net;
using System.Text.RegularExpressions;
using Kingshot_Utils.Features;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Shell;
using Kingshot_Utils.Features.Theming;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewEngines;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.V2;

/// <summary>
/// The v2 page shell (_Layout). The only page that uses it so far is the owner-only style guide, so the shell is read through
/// an owner session. The same cases as the old layout's tests (landmarks, hidden features, canonical address, Arabic) hold.
/// </summary>
public class AppShellTests
{
    private const string ArabicCookie = "c=ar|uic=ar";
    private static readonly string[] TabIds = ["home", "codes", "alliance", "scout", "kvk"];

    private sealed class FixedTheme(ThemeId theme) : IThemeResolver
    {
        public Task<ThemeId> ResolveAsync(HttpContext ctx, CancellationToken ct) => Task.FromResult(theme);
    }

    private static SiteFactory NewFactory() =>
        new SiteFactory().ConfigureTestServices(s => s.AddShellProbes());

    private static async Task<string> ShellAsync(SiteFactory f, bool arabic = false, string path = "/__test/k/app-shell")
    {
        var owner = await AdminSession.SignedInAsync(f);
        if (arabic)
            owner.SetCookie(".AspNetCore.Culture", ArabicCookie);
        var res = await owner.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return await res.Content.ReadAsStringAsync();
    }

    private static string Between(string html, string open, string close)
    {
        var start = html.IndexOf(open, StringComparison.Ordinal);
        Assert.True(start >= 0, $"no {open}");
        return html[start..html.IndexOf(close, start, StringComparison.Ordinal)];
    }

    [Fact]
    public async Task Layout_has_landmarks()
    {
        using var f = NewFactory();
        var html = await ShellAsync(f);

        Assert.Single(Regex.Matches(html, "<main[ >]"));
        Assert.Contains("<main id=\"main\" class=\"k-page\" tabindex=\"-1\">", html);
        Assert.Single(Regex.Matches(html, "<header class=\"k-topbar\">"));
        Assert.Contains("<nav class=\"k-topnav\" aria-label=\"Main menu\">", html);
        Assert.Contains("<nav class=\"k-tabbar\" aria-label=\"Tab bar\">", html);
        Assert.Contains("<footer class=\"k-footer\">", html);
        // Every nav is labelled, and the two labels differ.
        Assert.All(Regex.Matches(html, "<nav [^>]*>").Select(m => m.Value), tag => Assert.Contains("aria-label=\"", tag));
        // The skip link is the first thing in the body and points at main.
        var body = html[(html.IndexOf("<body", StringComparison.Ordinal))..];
        var firstLink = Regex.Match(body, "<a [^>]*>").Value;
        Assert.Contains("class=\"k-skip\"", firstLink);
        Assert.Contains("href=\"#main\"", firstLink);
        // Language form, clocks and the spoken copy result keep working as in the old shell.
        Assert.Contains("action=\"/language/set\"", html);
        Assert.Contains("id=\"utc-clock\"", html);
        Assert.Contains("id=\"local-clock\"", html);
        Assert.Contains("id=\"copy-status\"", html);
        Assert.Contains("data-copied=\"Copied\"", html);
        // Five tabs in the bar, in order.
        var bar = Between(html, "<nav class=\"k-tabbar\"", "</nav>");
        var ids = Regex.Matches(bar, "class=\"k-tab\"[^>]*data-tab=\"(\\w+)\"").Select(m => m.Groups[1].Value).ToArray();
        Assert.Equal(TabIds, ids);
        // The Me sheet is a dialog right after the bar, not inside it; the Me button in the header opens it.
        Assert.DoesNotContain("<dialog", bar);
        Assert.DoesNotContain("more-sheet", html);
        Assert.Contains("href=\"#me-sheet\"", html);
        var afterBar = html[
            (html.IndexOf("</nav>", html.IndexOf("<nav class=\"k-tabbar\"", StringComparison.Ordinal), StringComparison.Ordinal) + 6)..
        ];
        Assert.StartsWith("<dialog class=\"k-sheet k-sheet--me\" id=\"me-sheet\"", afterBar.TrimStart());
        var sheet = Between(html, "<dialog class=\"k-sheet k-sheet--me\" id=\"me-sheet\"", "</dialog>");
        Assert.Contains("data-nav=\"me.appearance\"", sheet);
        Assert.Contains("data-nav=\"me.admin\"", sheet); // the owner's page is in the Me menu
    }

    [Fact]
    public async Task Desktop_menu_has_the_same_five_destinations_with_the_others_in_popovers()
    {
        using var f = NewFactory();
        var nav = Between(await ShellAsync(f), "<nav class=\"k-topnav\"", "</nav>");

        foreach (var id in TabIds)
            Assert.Contains($"data-tab=\"{id}\"", nav);
        foreach (var id in new[] { "home", "alliance", "scout", "kvk" })
        {
            Assert.Contains($"popovertarget=\"nav-pop-{id}\"", nav);
            Assert.Contains($"<div class=\"k-pop\" id=\"nav-pop-{id}\" popover>", nav);
        }
        Assert.Contains("data-nav=\"scout.kingdoms\"", nav);
    }

    [Fact]
    public async Task Html_carries_theme_and_mood()
    {
        using var f = NewFactory().ConfigureTestServices(s => s.AddSingleton<IThemeResolver>(new FixedTheme(ThemeId.Ember)));
        var html = await ShellAsync(f);

        Assert.Matches("<html lang=\"en\" dir=\"ltr\" data-theme=\"ember\" data-mood=\"calm\"[ >]", html);
        Assert.DoesNotContain("--k-alliance-hue", html);
        // One theme-color meta with the theme's ground colour, no media query.
        Assert.Equal(
            ["<meta name=\"theme-color\" content=\"#0c0605\"/>"],
            Regex.Matches(html, "<meta name=\"theme-color\"[^>]*>").Select(m => m.Value)
        );
    }

    [Fact]
    public async Task Auto_theme_renders_both_schemes_without_script()
    {
        using var f = NewFactory(); // the default resolver follows the device
        var html = await ShellAsync(f);

        Assert.Contains("data-theme=\"auto\"", html);
        var metas = Regex.Matches(html, "<meta name=\"theme-color\"[^>]*>").Select(m => m.Value).ToList();
        Assert.Equal(2, metas.Count);
        Assert.Contains("<meta name=\"theme-color\" content=\"#000000\" media=\"(prefers-color-scheme: dark)\"/>", metas);
        Assert.Contains("<meta name=\"theme-color\" content=\"#f5f5f7\" media=\"(prefers-color-scheme: light)\"/>", metas);
        // The server already chose the attribute: no script sets or reads a theme on the way in.
        var inline = Regex.Matches(html, "<script(?![^>]*\\bsrc=)[^>]*>.*?</script>", RegexOptions.Singleline);
        Assert.Empty(inline);
        Assert.DoesNotContain("localStorage", html);
    }

    [Fact]
    public async Task Hidden_features_drop_nav_links()
    {
        using var f = NewFactory();
        var access = f.Services.GetRequiredService<FeatureAccessStore>();
        await access.SaveAsync("giftcodes.list", "off");
        await access.SaveAsync("player.lookup", "off");
        await access.SaveAsync("alliance.lookup", "off");

        var html = await ShellAsync(f);

        Assert.DoesNotContain("data-nav=\"codes.list\"", html);
        Assert.DoesNotContain("data-nav=\"scout.search\"", html);
        Assert.DoesNotContain("data-nav=\"alliance.mine\"", html);
        // Scout keeps Kingdoms; the other groups are untouched.
        Assert.Contains("data-nav=\"scout.kingdoms\"", html);
        Assert.Contains("data-nav=\"alliance.signups\"", html);
        Assert.Contains("data-nav=\"alliance.bear\"", html);
    }

    [Fact]
    public async Task Rtl_sets_dir_and_arabic_preload()
    {
        using var f = NewFactory();
        var html = await ShellAsync(f, arabic: true);

        Assert.Contains("<html lang=\"ar\" dir=\"rtl\"", html);
        Assert.Contains("aria-label=\"القائمة الرئيسية\"", html);
        Assert.Contains("aria-label=\"شريط التنقل السفلي\"", html);
        var preloads = Regex
            .Matches(html, "<link rel=\"preload\" href=\"([^\"?]+)[^\"]*\" as=\"font\"")
            .Select(m => m.Groups[1].Value)
            .ToList();
        Assert.Equal(V2Fonts.Preloads(true).Select(p => p.StartsWith('/') ? p : "/" + p), preloads);
        Assert.True(preloads.Count <= 2, "at most two font preloads");
    }

    [Fact]
    public async Task Serves_app_min_css_versioned()
    {
        using var f = NewFactory();
        var html = await ShellAsync(f);

        var href = Regex.Match(html, "<link rel=\"stylesheet\" href=\"(/css/app\\.min\\.css\\?v=[^\"]+)\"[^>]*>").Groups[1].Value;
        Assert.NotEmpty(href);
        Assert.DoesNotContain("site.min.css", html);
        using var res = await f.CreateClient().GetAsync(href);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("text/css", res.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Scripts_are_modules_core_first_then_the_sheet()
    {
        using var f = NewFactory();
        var html = await ShellAsync(f);

        var modules = Regex.Matches(html, "<script type=\"module\" src=\"(/js/[^\"?]+)").Select(m => m.Groups[1].Value).ToList();
        Assert.Equal("/js/k/core.js", modules[0]);
        Assert.Contains("/js/k/sheet.js", modules);
        Assert.DoesNotContain("/js/core.js", modules);
        Assert.Contains("<script src=\"/js/early.js?v=", html); // marks "js" before the first paint
    }

    [Fact]
    public async Task Missing_hook_partials_render_nothing()
    {
        // The spotlight hook now exists as a file, so the test hides it from view lookup: a missing hook leaves its slots empty.
        using var f = NewFactory().ConfigureTestServices(s =>
            s.Configure<Microsoft.AspNetCore.Mvc.Razor.RazorViewEngineOptions>(o => o.ViewLocationExpanders.Add(new HideView("K/_LayoutHookSpotlight")))
        );
        var html = await ShellAsync(f);

        Assert.DoesNotContain("LayoutHook", html);
        foreach (var slot in new[] { "topbar", "tabbar", "dialog" })
            Assert.Matches($"data-slot=\"{slot}\"></div>", html); // the slot is there and empty
    }

    /// <summary>Makes one view name unfindable (no location is offered for it), as if its file did not exist.</summary>
    private sealed class HideView(string name) : Microsoft.AspNetCore.Mvc.Razor.IViewLocationExpander
    {
        public void PopulateValues(Microsoft.AspNetCore.Mvc.Razor.ViewLocationExpanderContext context) { }

        public IEnumerable<string> ExpandViewLocations(Microsoft.AspNetCore.Mvc.Razor.ViewLocationExpanderContext context, IEnumerable<string> viewLocations) =>
            context.ViewName == name ? [] : viewLocations;
    }

    /// <summary>A view engine that only knows one hook partial; it writes the model it was given, so the slot name shows in the page.</summary>
    private sealed class HookEngine : IViewEngine
    {
        private sealed class HookView : IView
        {
            public string Path => "K/_LayoutHookSpotlight";

            public async Task RenderAsync(ViewContext context) =>
                await context.Writer.WriteAsync($"<i data-hook=\"{context.ViewData.Model}\"></i>");
        }

        public ViewEngineResult FindView(ActionContext context, string viewName, bool isMainPage) =>
            viewName == "K/_LayoutHookSpotlight"
                ? ViewEngineResult.Found(viewName, new HookView())
                : ViewEngineResult.NotFound(viewName, []);

        public ViewEngineResult GetView(string? executingFilePath, string viewPath, bool isMainPage) =>
            ViewEngineResult.NotFound(viewPath, []);
    }

    [Fact]
    public async Task An_existing_hook_partial_renders_in_each_search_slot_with_the_slot_name()
    {
        using var f = NewFactory().ConfigureTestServices(s =>
            s.Configure<MvcViewOptions>(o => o.ViewEngines.Insert(0, new HookEngine()))
        );
        var html = await ShellAsync(f);

        foreach (var slot in new[] { "topbar", "tabbar", "dialog" })
            Assert.Contains($"data-slot=\"{slot}\"><i data-hook=\"{slot}\"></i></div>", html);
        // The hooks that do not exist still render nothing.
        Assert.DoesNotContain("LayoutHookAurora", html);
    }

    /// <summary>A view engine with a stub Aurora hook: a script only in the "scripts" slot, a marker in its markup slot.</summary>
    private sealed class ScriptHookEngine : IViewEngine
    {
        private sealed class ScriptHookView : IView
        {
            public string Path => "K/_LayoutHookAurora";

            public async Task RenderAsync(ViewContext context) =>
                await context.Writer.WriteAsync(
                    context.ViewData.Model as string == "scripts"
                        ? "<script type=\"module\" src=\"/js/k/stub-hook.js\"></script>"
                        : $"<i data-aurora=\"{context.ViewData.Model}\"></i>"
                );
        }

        public ViewEngineResult FindView(ActionContext context, string viewName, bool isMainPage) =>
            viewName == "K/_LayoutHookAurora"
                ? ViewEngineResult.Found(viewName, new ScriptHookView())
                : ViewEngineResult.NotFound(viewName, []);

        public ViewEngineResult GetView(string? executingFilePath, string viewPath, bool isMainPage) =>
            ViewEngineResult.NotFound(viewPath, []);
    }

    [Fact]
    public async Task A_hook_script_renders_after_core_js_and_its_markup_slot_has_no_script()
    {
        using var f = NewFactory().ConfigureTestServices(s =>
            s.Configure<MvcViewOptions>(o => o.ViewEngines.Insert(0, new ScriptHookEngine()))
        );
        var html = await ShellAsync(f);

        var modules = Regex.Matches(html, "<script type=\"module\" src=\"(/js/[^\"?]+)").Select(m => m.Groups[1].Value).ToList();
        Assert.Equal("/js/k/core.js", modules[0]);
        Assert.Equal("/js/k/stub-hook.js", modules[1]);
        Assert.Contains("<i data-aurora=\"body\"></i>", html);
        Assert.Equal(1, Regex.Count(html, "stub-hook[.]js"));
    }

    [Fact]
    public async Task Link_preview_names_an_absolute_default_image_and_the_canonical_address()
    {
        using var f = NewFactory();
        var html = await ShellAsync(f, path: "/__test/k/app-shell?b=2&a=1&utm_source=x");

        Assert.Matches("<meta property=\"og:image\" content=\"http://localhost/img/k/og-default\\.png(\\?v=[^\"]+)?\"/>", html);
        Assert.Contains("<meta name=\"twitter:card\" content=\"summary_large_image\"/>", html);
        Assert.Contains("<link rel=\"canonical\" href=\"http://localhost/__test/k/app-shell?a=1&amp;b=2\"/>", html);
        Assert.Contains("<meta property=\"og:url\" content=\"http://localhost/__test/k/app-shell\"/>", html);
    }

    [Fact]
    public void Core_script_under_15_KB()
    {
        var total = Features
            .BudgetTests.ScriptFiles("<script type=\"module\" src=\"/js/k/core.js\"></script>")
            .Sum(file => System.Text.Encoding.UTF8.GetByteCount(File.ReadAllText(file).Replace("\r\n", "\n")));

        Assert.True(total <= 15 * 1024, $"js/k/core.js and what it imports are {total} bytes; the budget is {15 * 1024}");
    }

    [Fact]
    public void Theme_colours_match_the_theme_sheet()
    {
        var css = File.ReadAllText(
            Path.Combine(Features.SiteCssTests.RepoRoot(), "Kingshot-Utils", "wwwroot", "css", "v2", "app", "02-themes.css")
        );
        foreach (var theme in ThemeIds.All)
        {
            var attr = ThemeIds.ToAttr(theme);
            var rule = Regex.Match(
                css,
                "\\[data-theme=\"" + attr + "\"\\][^{]*\\{[^}]*?--k-bg:\\s*(#[0-9a-fA-F]{6})",
                RegexOptions.Singleline
            );
            Assert.True(rule.Success, $"no --k-bg for {attr}");
            Assert.Equal(rule.Groups[1].Value, ThemeColors.Ground(theme), ignoreCase: true);
        }
    }

    [Fact]
    public void Only_auto_gets_two_theme_colour_metas()
    {
        foreach (var theme in ThemeIds.All)
            Assert.Equal(theme == ThemeId.Auto ? 2 : 1, ThemeColors.Metas(theme).Count);
        Assert.All(ThemeColors.Metas(ThemeId.Day), m => Assert.Null(m.Media));
    }

    [Fact]
    public void K_modules_live_under_js_k_and_old_ones_stay_in_features()
    {
        Assert.Equal("~/js/k/sheet.js", PageModules.Path(PageModules.KSheet));
        Assert.Equal("~/js/features/sort.js", PageModules.Path(PageModules.Sort));
        Assert.True(File.Exists(Path.Combine(Features.SiteCssTests.RepoRoot(), "Kingshot-Utils", "wwwroot", "js", "k", "sheet.js")));
    }
}

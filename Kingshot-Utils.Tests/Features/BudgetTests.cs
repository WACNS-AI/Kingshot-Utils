using System.Text.RegularExpressions;
using Kingshot_Utils.Features;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Features;

/// <summary>
/// What a visitor downloads is held to a budget: the stylesheet cannot grow, a page with no feature module carries a small script,
/// a page preloads few fonts, and no script blocks the parse (every one is a module or deferred, except early.js, which must run
/// before the first paint). Sizes are raw bytes with line endings normalised to LF, so a Windows checkout and CI agree.
/// </summary>
public class BudgetTests
{
    /// <summary>
    /// The served visitor stylesheet's size today (app.min.css, the minified build output). A ratchet, not a target: it fails when the
    /// file grows more than <see cref="StylesheetSlackBytes"/> past this value, and is lowered whenever rules are deleted.
    /// </summary>
    // The v2 spec (section 6.3.1) wants 70 KB; docs/css-budget.md says why the file is not there yet and what it would take.
    // The style guide's rules moved to admin.css (only /admin/style uses them): 117,421 to 114,683 bytes.
    // DC-2 (Arabic and wrapping fixes) adds about 0.5 KB: the Arabic resets, the countdown container query, the search-button hide rule.
    // View as user adds the owner's "viewing as" bar (61-viewas.css, about 0.4 KB).
    // Email sign-in adds one grid rule for its forms (.k-auth-form in 60-accounts.css, 47 bytes minified).
    // Me adds the verification ladder card (62-me.css, about 0.8 KB minified: the one card, three steps, logical properties).
    // DC-10 (alliance hero, roster head, one-accent tool tiles) adds about 1.7 KB: the hero grid and roster head rules, less the six tile tones.
    // DC-4 (the saved-copy line), DC-6 (the pinned kingdom card), DC-7 (one spotlight close control) add the rest, measured together.
    // S3-a (navigation by job) adds the language button, the Codes badge, the page strip, the Me sheet and the Appearance page (about 2 KB), and drops the language select and More sheet rules.
    // S3-c (unified search) adds the Intel page (type chips, filters, active-filter chips, recents) and the dialog's recents, loading rows and retry line (about 2.8 KB minified).
    // S3-d (changelog) adds the What's new page, its admin editor and the new-item dots (about 1.3 KB minified).
    // DC-9 (game art) adds the art frame and its monogram fallback (about 1.7 KB minified).
    // S8-f (languages) adds the Arabic number and bidi type rules (about 0.1 KB minified).
    // Q1 batch 3 adds the preview page, the KvK verdict and dossier styles, the power chart, troops, the waitlist, My sign-ups,
    // the gift receipts panel, the notifications inbox and the rename check, and drops the old search rules (about 6 KB minified, measured together).
    // S5-c (opponent dossier) adds the dossier layout, the shield chips, and the ring and division strip components (about 2.9 KB minified).
    // S5-b2 (war room) adds the war band and the live edge line (about 1.1 KB minified: the band, the edge rules and the reduced-motion breathing limited to the prep and battle moods).
    // S7-a (schedule page) adds the schedule list, filter chips and sign-up rows (about 0.9 KB net of the events rules it replaces); the recorded size also absorbs the S4 pages already on main.
    // S4-h (My targets) adds the list, its filter chips, the Track button and a phone hero rule (64-targets.css, about 1.2 KB minified).
    // S4-h (My targets) adds the list, its filter chips and the Track button (64-targets.css, about 0.6 KB minified).
    // S9-a (Home frame), S9-d (the "since your last visit" divider, about 0.3 KB minified), the stacked S4-k and S8-e styles and S4-d (player profile), measured together.
    // S7-b (header strip) adds 11-daystrip.css: the strip line, chips, reset block, dismiss button and the countdown tiles inline (about 2 KB minified).
    // S4-d (player profile: verdicts, badges, lineup, peers, change feed) adds about 5.3 KB minified; S4-e (alliance pulse strip, roster tool, tabs)
    // adds about 3.3 KB minified. S9-c removes the War Room, the tool tiles, the kingdom fold and the old intel feed rules. Measured together after merging both.
    // I6 (low-data mode) adds 64-lowdata.css: the system-font override and the stand-in frame for a cut picture (about 0.6 KB minified).
    private const int RecordedStylesheetBytes = 159_547;

    /// <summary>The owner bundle (admin.min.css), which only the admin layout loads on top of app.min.css.</summary>
    private const int AdminStylesheetBytes = 40_000;

    private const int StylesheetSlackBytes = 2 * 1024;

    /// <summary>Core and what it imports; what every page without a feature module downloads (14,611 bytes today).</summary>
    private const int CoreOnlyScriptBytes = 15 * 1024;

    /// <summary>
    /// Core plus the layout hooks every v2 page carries (spotlight, theme studio, transitions, sheet, aurora) and the service worker registration (pwa.js, 541 bytes): 34,022 bytes today.
    /// Each hook is a feature of the shell, so the ceiling follows what they weigh (about 1 KB spare) rather than forcing one out.
    /// </summary>
    // S7-b (header strip): every page that shows the strip carries the reset countdown (countdown.js with reveal and the rest, about 8 KB) and strip.js (about 1 KB).
    private const int CoreWithHooksScriptBytes = 44 * 1024;

    /// <summary>A page with feature modules (home carries the most, 49,305 bytes today): core, hooks, helpers and the modules it names.</summary>
    private const int FeaturePageScriptBytes = 50 * 1024;

    private const int MaxFontPreloads = 3;

    private static readonly string Repo = FindRepo();
    private static readonly string Wwwroot = Path.Combine(Repo, "Kingshot-Utils", "wwwroot");

    private static string FindRepo()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Kingshot-Utils.slnx")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }

    private static SiteFactory FactoryWith(FakeMightPulseClient fake) =>
        new SiteFactory().ConfigureTestServices(s => s.AddSingleton<IMightPulseClient>(fake));

    private static int LfBytes(string path) => System.Text.Encoding.UTF8.GetByteCount(File.ReadAllText(path).Replace("\r\n", "\n"));

    /// <summary>The module files a page's tags name, with every file they import (a file imported twice counts once).</summary>
    internal static IReadOnlyCollection<string> ScriptFiles(string html)
    {
        var entries = Regex
            .Matches(html, "<script type=\"module\" src=\"(/js/[^\"?]+)")
            .Select(m => Path.Combine(Wwwroot, m.Groups[1].Value.TrimStart('/').Replace('/', Path.DirectorySeparatorChar)));
        var seen = new HashSet<string>();
        var queue = new Queue<string>(entries);
        while (queue.Count > 0)
        {
            var file = queue.Dequeue();
            if (!seen.Add(file))
                continue;
            foreach (var spec in Imports(file))
                queue.Enqueue(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, spec)));
        }
        return seen;
    }

    internal static IEnumerable<string> Imports(string file) =>
        Regex
            .Matches(File.ReadAllText(file), "^import\\s+(?:[^\"]*from\\s+)?\"([^\"]+)\"", RegexOptions.Multiline)
            .Select(m => m.Groups[1].Value);

    private static int ScriptBytes(string html) => ScriptFiles(html).Sum(LfBytes);

    private static async Task<string> PageAsync(SiteFactory f, string url) =>
        await (
            await f.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false }).GetAsync(url)
        ).Content.ReadAsStringAsync();

    [Fact]
    public void The_stylesheet_does_not_grow()
    {
        var bytes = LfBytes(Path.Combine(Wwwroot, "css", "app.min.css"));

        Assert.True(
            bytes <= RecordedStylesheetBytes + StylesheetSlackBytes,
            $"app.min.css is {bytes} bytes; the recorded size is {RecordedStylesheetBytes} (+{StylesheetSlackBytes} allowed). Delete or share rules rather than add them, and lower RecordedStylesheetBytes when the file shrinks."
        );
    }

    [Fact]
    public void The_owner_stylesheet_stays_inside_its_bound()
    {
        var bytes = LfBytes(Path.Combine(Wwwroot, "css", "admin.min.css"));

        Assert.True(bytes <= AdminStylesheetBytes, $"admin.min.css is {bytes} bytes; the bound is {AdminStylesheetBytes}");
    }

    [Theory]
    [InlineData("/privacy")]
    [InlineData("/signin")]
    public async Task A_page_without_feature_modules_carries_only_the_small_core(string url)
    {
        using var f = FactoryWith(new FakeMightPulseClient());
        var html = await PageAsync(f, url);

        var modules = Regex.Matches(html, "<script type=\"module\" src=\"(/js/[^\"?]+)").Select(m => m.Groups[1].Value).ToList();

        // The v2 shell loads /js/k/core.js first, then only the layout hooks every page carries (aurora, theme studio, transitions, sheet,
        // spotlight): no feature module (players, gifts, scout...) belongs on a page without feature modules.
        // pwa.js is the one other script every page carries: a few hundred bytes that register the service worker. The install prompt
        // logic (pwa-install.js) is a dynamic import fetched only when the browser offers an install, so it is not part of any page's weight.
        string[] layoutHooks =
        [
            "/js/k/aurora.js",
            "/js/k/theme.js",
            "/js/k/transitions.js",
            "/js/k/spotlight.js",
            "/js/k/sheet.js",
            "/js/k/pwa.js",
            // The header strip's dismiss (S7-b): every page that shows the strip carries it, as it carries the other hooks.
            "/js/k/strip.js",
            // The strip's reset countdown (K/_Countdown names this module); every page that shows the strip carries it.
            "/js/k/countdown.js",
        ];
        Assert.Equal("/js/k/core.js", modules.FirstOrDefault());
        Assert.All(modules.Skip(1), m => Assert.Contains(m, layoutHooks));
        // Core and what it imports stay inside the small-core budget; the layout hooks every page carries get their own ceiling.
        var coreOnly = ScriptBytes("<script type=\"module\" src=\"/js/k/core.js\"></script>");
        Assert.True(
            coreOnly <= CoreOnlyScriptBytes,
            $"core.js and its imports: {coreOnly} bytes of script, the budget is {CoreOnlyScriptBytes}"
        );
        Assert.True(
            ScriptBytes(html) <= CoreWithHooksScriptBytes,
            $"{url}: {ScriptBytes(html)} bytes of script, the budget is {CoreWithHooksScriptBytes}"
        );
    }

    [Fact]
    public async Task Pages_that_use_features_load_those_modules_and_stay_inside_the_ceiling()
    {
        var fake = new FakeMightPulseClient();
        fake.Player.Returns(TestFixtures.Load<PlayerDto>("player_full.json"));
        using var f = FactoryWith(fake);

        foreach (var url in new[] { "/", "/intel", "/players/183828662", "/intel/compare" })
        {
            var html = await PageAsync(f, url);
            // Pages already moved to the v2 shell (Scout: /intel) load its core script instead of the old layout's.
            Assert.True(
                html.Contains("<script type=\"module\" src=\"/js/core.js?v=")
                    || html.Contains("<script type=\"module\" src=\"/js/k/core.js?v="),
                url
            );
            Assert.True(ScriptBytes(html) <= FeaturePageScriptBytes, $"{url}: {ScriptBytes(html)} bytes of script");
        }
    }

    [Fact]
    public async Task Pages_name_the_modules_their_markup_needs_and_no_others()
    {
        var fake = new FakeMightPulseClient();
        fake.Player.Returns(TestFixtures.Load<PlayerDto>("player_full.json"));
        using var f = FactoryWith(fake);

        Assert.Contains("/js/features/intel.js?v=", await PageAsync(f, "/intel"));
        Assert.DoesNotContain("/js/features/sort.js", await PageAsync(f, "/intel"));
        var home = await PageAsync(f, "/");
        Assert.DoesNotContain("/js/features/intel.js", home);
        Assert.DoesNotContain("/js/features/admin.js", home);

        var owner = await AdminSession.SignedInAsync(f);
        var crawler = await (await owner.GetAsync("/admin/crawler")).Content.ReadAsStringAsync();
        Assert.Contains("/js/features/admin.js?v=", crawler);
        Assert.DoesNotContain("/js/features/intel.js", crawler);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/intel")]
    [InlineData("/privacy")]
    public async Task A_page_preloads_at_most_three_fonts(string url)
    {
        using var f = FactoryWith(new FakeMightPulseClient());
        var html = await PageAsync(f, url);

        var preloads = Regex.Matches(html, "<link rel=\"preload\"[^>]*as=\"font\"").Count;

        Assert.InRange(preloads, 1, MaxFontPreloads);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/intel")]
    [InlineData("/privacy")]
    [InlineData("/signin")]
    public async Task Every_script_is_a_module_or_deferred_except_early_js(string url)
    {
        using var f = FactoryWith(new FakeMightPulseClient());
        var html = await PageAsync(f, url);

        var tags = Regex.Matches(html, "<script\\b[^>]*>").Select(m => m.Value).ToList();

        Assert.NotEmpty(tags);
        Assert.All(
            tags,
            tag =>
                Assert.True(
                    tag.Contains("type=\"module\"") || Regex.IsMatch(tag, "\\bdefer\\b") || tag.Contains("src=\"/js/early.js?v="),
                    $"A script that blocks the page: {tag}"
                )
        );
    }

    [Fact]
    public void Every_feature_module_has_a_name_in_PageModules_and_the_other_way_round()
    {
        var files = Directory
            .GetFiles(Path.Combine(Wwwroot, "js", "features"), "*.js")
            .Select(f => Path.GetFileNameWithoutExtension(f))
            .Order()
            .ToList();
        var names = typeof(PageModules)
            .GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
            .Where(x => x.IsLiteral)
            .Select(x => (string)x.GetRawConstantValue()!)
            .Where(name => !name.StartsWith("k/", StringComparison.Ordinal)) // v2 modules: Every_k_module_has_a_file_in_js_k
            .Order()
            .ToList();

        Assert.Equal(files, names);
    }

    [Fact]
    public void Every_k_module_has_a_file_in_js_k()
    {
        var kNames = typeof(PageModules)
            .GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
            .Where(x => x.IsLiteral && x.FieldType == typeof(string))
            .Select(x => (string)x.GetRawConstantValue()!)
            .Where(name => name.StartsWith("k/", StringComparison.Ordinal))
            .ToList();

        Assert.NotEmpty(kNames);
        foreach (var name in kNames)
        {
            var file = Path.Combine(Wwwroot, "js", name.Replace('/', Path.DirectorySeparatorChar) + ".js");
            Assert.True(File.Exists(file), $"PageModules name '{name}' has no file at {file}");
            Assert.Equal($"~/js/{name}.js", PageModules.Path(name));
        }
    }

    [Fact]
    public void Modules_import_files_that_exist_and_never_the_core()
    {
        // core.js is a script tag of its own: importing it from a module would run it twice (a ?v= address and a bare one differ).
        foreach (var file in Directory.GetFiles(Path.Combine(Wwwroot, "js"), "*.js", SearchOption.AllDirectories))
        foreach (var spec in Imports(file))
        {
            Assert.True(File.Exists(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, spec))), $"{file} imports {spec}");
            Assert.DoesNotContain("core.js", spec);
        }
    }
}

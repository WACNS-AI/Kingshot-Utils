using System.Text.RegularExpressions;

namespace Kingshot_Utils.Tests.V2;

/// <summary>
/// The v2 stylesheets: app.css / app.min.css come from wwwroot/css/v2/app and admin.css / admin.min.css from
/// wwwroot/css/v2/admin (built by Build/SiteCss.cs, committed). The tests keep the bundles in step with their sources, every
/// theme complete and readable, raw colours inside the token files, and the layout direction-neutral.
/// </summary>
public class AppCssTests
{
    private static string CssDir => Path.Combine(Features.SiteCssTests.RepoRoot(), "Kingshot-Utils", "wwwroot", "css");

    private static string Lf(string text) => text.Replace("\r\n", "\n");

    private static string Read(string file) => Lf(File.ReadAllText(Path.Combine(CssDir, file)));

    private static string StripComments(string css) => Regex.Replace(css, @"/\*.*?\*/", "", RegexOptions.Singleline);

    private static readonly string[] Themes = ["night", "day", "ember", "jade", "contrast"];

    // Every semantic token a component may use (Global Constraints), plus the colour-scheme declaration.
    private static readonly string[] Semantic =
    [
        "color-scheme", "--k-bg", "--k-surface", "--k-surface-glass", "--k-line", "--k-line-strong", "--k-text", "--k-text-2",
        "--k-accent", "--k-accent-2", "--k-on-accent", "--k-focus", "--k-aurora-1", "--k-aurora-2", "--k-aurora-3",
        "--k-win", "--k-loss", "--k-warn", "--k-info",
        "--k-series-1", "--k-series-2", "--k-series-3", "--k-series-4", "--k-series-5", "--k-series-6",
        "--k-tier-1", "--k-tier-2", "--k-tier-3", "--k-tier-4", "--k-tier-5",
    ];

    // The declarations of the first rule whose selector is exactly [data-theme="x"] (top level only).
    private static Dictionary<string, string> Theme(string css, string id) => Declarations(Block(StripComments(css), "[data-theme=\"" + id + "\"]"));

    // The auto theme's light override: the same selector inside @media (prefers-color-scheme: light).
    private static Dictionary<string, string> AutoLight(string css)
    {
        var media = Block(StripComments(css), "@media (prefers-color-scheme: light)");
        return Declarations(Block(media, "[data-theme=\"auto\"]"));
    }

    // The body of the rule whose selector (or selector list) contains the given selector, searched at any nesting depth.
    private static string Block(string css, string selector)
    {
        var at = -1;
        for (var from = 0; ; )
        {
            at = css.IndexOf(selector, from, StringComparison.Ordinal);
            Assert.True(at >= 0, "no rule for " + selector);
            var before = css[..at].TrimEnd();
            var open0 = css.IndexOf('{', at);
            // The selector may share its rule with others in a list ("night" and "auto" do), but nothing else may sit between it and the brace.
            var between = open0 < 0 ? "x" : css[(at + selector.Length)..open0];
            if ((before.Length == 0 || before[^1] is '}' or '{' or ';' or ',') && Regex.IsMatch(between, @"^[\s,\[\]=""a-z-]*$"))
                break;
            from = at + selector.Length;
        }
        var open = css.IndexOf('{', at);
        var depth = 0;
        for (var i = open; i < css.Length; i++)
        {
            if (css[i] == '{')
                depth++;
            else if (css[i] == '}' && --depth == 0)
                return css[(open + 1)..i];
        }
        throw new InvalidOperationException("unclosed block for " + selector);
    }

    private static Dictionary<string, string> Declarations(string body) =>
        body.Split(';').Select(d => d.Split(':', 2)).Where(p => p.Length == 2 && p[0].Trim().Length > 0)
            .ToDictionary(p => p[0].Trim(), p => p[1].Trim());

    private static IEnumerable<string> V2Files() =>
        Directory.GetFiles(Path.Combine(CssDir, "v2"), "*.css", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal);

    [Fact]
    public void App_bundle_matches_its_sources()
    {
        foreach (var bundle in new[] { "app", "admin" })
        {
            var readable = Read(bundle + ".css");
            Assert.True(readable.StartsWith("/* GENERATED FILE", StringComparison.Ordinal), bundle + ".css lost its generated-file header");
            Assert.True(
                readable == global::SiteCss.ConcatFolder(Path.Combine(CssDir, "v2", bundle)),
                bundle + ".css does not match wwwroot/css/v2/" + bundle + ": edit the sources, then build (dotnet build runs the step) and commit"
            );
            var served = Read(bundle + ".min.css");
            Assert.True(served == global::SiteCss.Minify(readable), bundle + ".min.css does not match " + bundle + ".css: build and commit");
            Assert.DoesNotContain("/*", served);
        }
    }

    [Fact]
    public void ConcatFolder_joins_every_css_file_in_ordinal_name_order_with_lf()
    {
        var dir = Directory.CreateTempSubdirectory("k-css").FullName;
        try
        {
            File.WriteAllText(Path.Combine(dir, "10-b.css"), "b{}\r\n");
            File.WriteAllText(Path.Combine(dir, "02-a.css"), "a{}\r\n");
            File.WriteAllText(Path.Combine(dir, "notes.txt"), "ignored");
            Assert.Equal(global::SiteCss.Header + "a{}\nb{}\n", global::SiteCss.ConcatFolder(dir));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Every_theme_defines_every_semantic_token()
    {
        var css = Read("app.css");
        foreach (var id in Themes)
        {
            var theme = Theme(css, id);
            foreach (var token in Semantic)
                Assert.True(theme.ContainsKey(token), $"theme '{id}' does not define {token}");
        }
        var auto = Theme(css, "auto");
        foreach (var token in Semantic)
            Assert.True(auto.ContainsKey(token), $"theme 'auto' does not define {token}");
    }

    [Fact]
    public void Auto_is_night_until_the_device_prefers_light_then_day()
    {
        var css = Read("app.css");
        Assert.Equal(Theme(css, "night"), Theme(css, "auto"));
        Assert.Equal(Theme(css, "day"), AutoLight(css));
    }

    [Fact]
    public void Night_uses_the_spec_values()
    {
        var night = Theme(Read("app.css"), "night");
        Assert.Equal("dark", night["color-scheme"]);
        Assert.Equal("#000000", night["--k-bg"], true);
        Assert.Equal("#111116", night["--k-surface"], true);
        Assert.Equal("rgba(20,20,26,.78)", night["--k-surface-glass"].Replace(" ", "").Replace("0.78", ".78"));
        Assert.Equal("rgba(255,255,255,.08)", night["--k-line"].Replace(" ", "").Replace("0.08", ".08"));
        Assert.Equal("#F5F5F7", night["--k-text"], true);
        Assert.Equal("#8E8E96", night["--k-text-2"], true);
        Assert.Equal("#7B5BFF", night["--k-accent"], true);
        Assert.Equal("#00D4FF", night["--k-accent-2"], true);
        Assert.Equal("#5B2BFF", night["--k-aurora-1"], true);
        Assert.Equal("#00C6FF", night["--k-aurora-2"], true);
        Assert.Equal("#B04BFF", night["--k-aurora-3"], true);
        Assert.Equal("#30D158", night["--k-win"], true);
        Assert.Equal("#FF453A", night["--k-loss"], true);
        Assert.Equal("#FF9F0A", night["--k-warn"], true);
        Assert.Equal("#64D2FF", night["--k-info"], true);
    }

    [Fact]
    public void Every_theme_meets_contrast()
    {
        var css = Read("app.css");
        foreach (var id in Themes)
        {
            var t = Theme(css, id);
            var bg = t["--k-bg"];
            var surface = t["--k-surface"];
            string Fail(string what, string a, string b) => $"{id}: {what} ({a} on {b}) is {ContrastMath.Ratio(a, b, bg):0.00}";

            foreach (var ground in new[] { bg, surface })
            {
                Assert.True(ContrastMath.Ratio(t["--k-text"], ground, bg) >= 4.5, Fail("text", t["--k-text"], ground));
                Assert.True(ContrastMath.Ratio(t["--k-text-2"], ground, bg) >= 4.5, Fail("text-2", t["--k-text-2"], ground));
                Assert.True(ContrastMath.Ratio(t["--k-line-strong"], ground, bg) >= 3, Fail("control edge", t["--k-line-strong"], ground));
                Assert.True(ContrastMath.Ratio(t["--k-focus"], ground, bg) >= 3, Fail("focus ring", t["--k-focus"], ground));
                foreach (var state in new[] { "win", "loss", "warn", "info" })
                    Assert.True(ContrastMath.Ratio(t["--k-" + state], ground, bg) >= 4.5, Fail(state, t["--k-" + state], ground));
                for (var n = 1; n <= 6; n++)
                    Assert.True(ContrastMath.Ratio(t["--k-series-" + n], ground, bg) >= 3, Fail("series-" + n, t["--k-series-" + n], ground));
            }
            Assert.True(ContrastMath.Ratio(t["--k-on-accent"], t["--k-accent"], bg) >= 4.5, Fail("on-accent", t["--k-on-accent"], t["--k-accent"]));
            Assert.True(ContrastMath.Ratio(t["--k-on-accent"], t["--k-accent-2"], bg) >= 4.5, Fail("on-accent", t["--k-on-accent"], t["--k-accent-2"]));
            Assert.True(ContrastMath.Ratio(t["--k-accent"], bg, bg) >= 3, Fail("accent", t["--k-accent"], bg));
            Assert.True(ContrastMath.Ratio(t["--k-accent-2"], bg, bg) >= 3, Fail("accent-2", t["--k-accent-2"], bg));
        }
    }

    [Fact]
    public void No_raw_colour_outside_token_files()
    {
        var raw = new Regex(@"#[0-9a-fA-F]{3,8}\b|\b(rgba?|hsla?|oklch|oklab|lab|lch|hwb)\s*\(", RegexOptions.IgnoreCase);
        var allowed = new[] { "01-primitives.css", "02-themes.css" };
        foreach (var file in V2Files().Where(f => !allowed.Contains(Path.GetFileName(f))))
        {
            var m = raw.Match(StripComments(File.ReadAllText(file)));
            Assert.False(m.Success, $"{Path.GetRelativePath(CssDir, file)} has a raw colour ({m.Value}); use a --k- token");
        }
    }

    [Fact]
    public void No_physical_direction_properties()
    {
        var physical = new Regex(
            @"\b(margin|padding|border)-(left|right)\b|(^|[;{\s])(left|right)\s*:|text-align\s*:\s*(left|right)\b|\bfloat\s*:\s*(left|right)\b",
            RegexOptions.Multiline
        );
        // The one allowed case: a safe-area inset is a physical edge of the device (the notch is on the left or right whichever way
        // the text runs), so its env(safe-area-inset-left|right) declarations are physical on purpose.
        var safeArea = new Regex(@"[^;{}]*:[^;{}]*safe-area-inset-(left|right)[^;{}]*;");
        // The other: a down caret is drawn with its right and bottom borders turned 45 degrees; it has no reading direction and must
        // not mirror in right-to-left (ArabicCssRulesTests checks that caret rules use no logical side).
        var caret = new Regex(@"[^{};]*caret[^{};]*\{[^{}]*\}");
        foreach (var file in V2Files())
        {
            var m = physical.Match(caret.Replace(safeArea.Replace(StripComments(File.ReadAllText(file)), ""), ""));
            Assert.False(m.Success, $"{Path.GetRelativePath(CssDir, file)} uses a physical direction ({m.Value.Trim()}); use the logical property");
        }
    }

    [Fact]
    public void Reduced_motion_rule_present()
    {
        var css = StripComments(Read("app.css"));
        var rule = Block(css, "@media (prefers-reduced-motion: reduce)");
        Assert.Contains("animation-duration", rule);
        Assert.Contains("transition-duration", rule);
        Assert.Contains("scroll-behavior", rule);
    }

    [Fact]
    public void Layer_order_is_declared_first()
    {
        var css = StripComments(Read("app.css")).TrimStart();
        Assert.StartsWith("@layer k-reset, k-base, k-components, k-pages, k-utilities;", css);
    }

    [Fact]
    public void Admin_placeholder_uses_a_token() => Assert.Contains("var(--k-", Read("admin.css"));
}

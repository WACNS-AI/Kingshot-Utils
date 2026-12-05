using System.Text.RegularExpressions;

namespace Kingshot_Utils.Tests.Features;

/// <summary>
/// The v2 stylesheet (<c>wwwroot/css/app.css</c>, built from <c>wwwroot/css/v2/app</c>): every token a rule uses is defined, every
/// animation is used, the pager keeps its 44px targets and focus ring, and nothing of the old site.css build is left. The tests
/// that read a source file or the built file go through the helpers here.
/// </summary>
public class SiteCssTests
{
    internal static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Kingshot-Utils.slnx")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }

    internal static string CssDir => Path.Combine(RepoRoot(), "Kingshot-Utils", "wwwroot", "css");

    /// <summary>The readable built stylesheet every page loads (the minified copy is what is served), with LF line ends.</summary>
    internal static string SiteCss => File.ReadAllText(Path.Combine(CssDir, "app.css")).Replace("\r\n", "\n");

    /// <summary>One file under wwwroot/css/v2/app: the rules of one component or page area, as the build concatenates them into app.css.</summary>
    internal static string Source(string name) => File.ReadAllText(Path.Combine(CssDir, "v2", "app", name)).Replace("\r\n", "\n");

    /// <summary>The source files in the order the build concatenates them (ordinal file-name order; later files win at equal specificity).</summary>
    internal static string[] SourceOrder() =>
        Directory
            .GetFiles(Path.Combine(CssDir, "v2", "app"), "*.css")
            .Select(f => Path.GetFileName(f))
            .Order(StringComparer.Ordinal)
            .ToArray();

    private static readonly Regex RuleRegex = new(@"([^{}]+)\{([^{}]*)\}", RegexOptions.Compiled);

    /// <summary>Every innermost rule of every source file: its file, its selector (comments dropped, spaces collapsed) and its body.</summary>
    internal static IEnumerable<(string File, string Selector, string Body)> Rules()
    {
        foreach (var file in SourceOrder())
        foreach (Match m in RuleRegex.Matches(Source(file)))
        {
            var selector = Regex.Replace(m.Groups[1].Value, @"/\*.*?\*/", "", RegexOptions.Singleline).Trim();
            yield return (file, Regex.Replace(selector, @"\s+", " "), m.Groups[2].Value);
        }
    }

    [Fact]
    public void Every_custom_property_used_without_a_fallback_is_defined()
    {
        var css = SiteCss;
        var used = Regex.Matches(css, @"var\((--k-[\w-]+)\)").Select(m => m.Groups[1].Value).ToHashSet();
        var defined = Regex.Matches(css, @"(--k-[\w-]+)\s*:").Select(m => m.Groups[1].Value).ToHashSet();
        Assert.NotEmpty(used);
        var missing = used.Where(name => !defined.Contains(name)).Order().ToList();
        Assert.True(missing.Count == 0, "undefined: " + string.Join(", ", missing));
    }

    [Fact]
    public void Every_keyframe_is_used_and_prefixed()
    {
        var css = SiteCss;
        var keyframes = Regex.Matches(css, @"@keyframes ([\w-]+)").Select(m => m.Groups[1].Value).Distinct().ToList();
        Assert.NotEmpty(keyframes);
        foreach (var name in keyframes)
        {
            Assert.StartsWith("k-", name);
            Assert.Matches($@"animation(-name)?:[^;}}]*\b{Regex.Escape(name)}\b", css);
        }
    }

    [Fact]
    public void Pager_links_are_44_pixels_and_show_a_focus_ring()
    {
        var css = Source("41-pager.css");
        var link = Regex.Match(css, @"\.k-pager-link\s*\{([^}]*)\}").Groups[1].Value;
        Assert.Matches(@"min-block-size:\s*var\(--k-tap\)\s*;", link);
        Assert.Matches(@"\.k-pager-link:focus-visible\s*\{[^}]*outline", css);
    }

    [Fact]
    public void Reduced_motion_stops_all_animation_and_transition_site_wide()
    {
        // v2 shortens every animation and transition to one frame (so end states and animationend still fire) instead of removing them.
        var reset = Source("03-reset.css");
        var block = Regex
            .Match(reset, @"@media \(prefers-reduced-motion: reduce\) \{(.*?)\n  \}\n", RegexOptions.Singleline)
            .Groups[1]
            .Value;
        Assert.Matches(@"\*,\s*\*::before,\s*\*::after\s*\{", block);
        Assert.Contains("animation-duration: 0.001ms !important;", block);
        Assert.Contains("animation-iteration-count: 1 !important;", block);
        Assert.Contains("transition-duration: 0.001ms !important;", block);
        Assert.Contains("scroll-behavior: auto", block);
        // One site-wide block: the built stylesheet carries the global switch once.
        Assert.Equal(1, Regex.Matches(SiteCss, @"\*,\s*\*::before,\s*\*::after\s*\{\s*animation-duration: 0\.001ms !important").Count);
    }

    [Fact]
    public void Admin_menu_is_a_sheet_on_phones_and_a_sidebar_from_64rem()
    {
        // admin.css has no rail: the owner menu is a sheet (opened by .k-adm-menu-btn) below 64rem and a sticky sidebar (.k-adm-side) from it.
        var css = File.ReadAllText(Path.Combine(CssDir, "admin.css")).Replace("\r\n", "\n");
        var query = css.IndexOf("@media (min-width: 64rem)", StringComparison.Ordinal);
        Assert.True(query > 0, "no 64rem query");
        var before = css[..query];
        var wide = css[query..];
        Assert.Matches(@"\.k-adm-side\s*\{\s*display:\s*none", before);
        Assert.Matches(@"\.k-adm-frame\s*\{[^}]*grid-template-columns:\s*minmax\(0, 1fr\)", before);
        Assert.Matches(@"\.k-adm-menu-btn,\s*#admin-menu\s*\{\s*display:\s*none", wide);
        Assert.Matches(@"\.k-adm-frame\s*\{[^}]*grid-template-columns:\s*var\(--k-adm-side-w\) minmax\(0, 1fr\)", wide);
        Assert.Matches(@"\.k-adm-side\s*\{[^}]*position:\s*sticky[^}]*display:\s*block", wide);
    }

    [Fact]
    public void Tap_size_is_44_pixels()
    {
        Assert.Matches(@"--k-tap:\s*2\.75rem\s*;", Source("01-primitives.css")); // 44px at the 16px root
    }

    [Fact]
    public void The_old_build_inputs_and_outputs_are_gone()
    {
        Assert.False(Directory.Exists(Path.Combine(CssDir, "src")), "wwwroot/css/src is back");
        Assert.False(File.Exists(Path.Combine(CssDir, "site.css")), "site.css is back");
        Assert.False(File.Exists(Path.Combine(CssDir, "site.min.css")), "site.min.css is back");
        Assert.False(Directory.Exists(Path.Combine(RepoRoot(), "Kingshot-Utils", "wwwroot", "img", "brand")), "wwwroot/img/brand is back");
        var fonts = Directory.GetFiles(Path.Combine(RepoRoot(), "Kingshot-Utils", "wwwroot", "fonts")).Select(Path.GetFileName).ToList();
        Assert.DoesNotContain(fonts, f => Regex.IsMatch(f!, "Readex|Cinzel|ReemKufi"));
    }

    [Fact]
    public void The_stylesheet_is_built_from_the_v2_folders_only()
    {
        var csproj = File.ReadAllText(Path.Combine(RepoRoot(), "Kingshot-Utils", "Kingshot-Utils.csproj"));
        Assert.DoesNotContain("css/src", csproj);
        Assert.DoesNotContain("site.css", csproj);
        Assert.Contains("wwwroot/css/v2/app", csproj);
        Assert.Contains("wwwroot/css/v2/admin", csproj);
    }
}

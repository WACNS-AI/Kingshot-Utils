using System.Text.RegularExpressions;
using Kingshot_Utils.Tests.Features;

namespace Kingshot_Utils.Tests.V2;

/// <summary>
/// Every class app.css styles has a user: a view, C# that writes markup (tag helpers, view models) or a script under wwwroot/js. The
/// scan is the one <see cref="SiteCssClassUsageTests"/> runs on site.css. A rule for a class nothing writes is dead weight every visitor
/// downloads, so it is deleted from its source in wwwroot/css/v2/app rather than kept "just in case". A class built from a stem and a
/// value is listed in <see cref="BuiltAtRunTime"/> with the code that builds it.
/// </summary>
public class AppCssClassUsageTests
{
    private static readonly (string Pattern, string Stem, string Why)[] BuiltAtRunTime =
    [
        // KButtonTagHelper: "k-btn--" + kind (filled, glass, plain).
        (@"k-btn--(?:filled|glass|plain)", "\"k-btn--\"", "KButtonTagHelper"),
        // SortHeaderRules.Icon(prefix): $"{prefix}-sort-icon", "-sort-up" and "-sort-down", with prefix "k".
        (@"k-sort-(?:icon|up|down)", "{prefix}-sort-icon", "SortHeaderRules.Icon"),
        // K/_Notice.cshtml: k-notice--@kind (info, warn, error, success).
        (@"k-notice--(?:info|warn|error|success)", "k-notice--@kind", "the K/_Notice kind"),
        // Kvk/_Matchup.cshtml: k-kvk-day--@outcome, a KvkDayOutcome in lower case.
        (@"k-kvk-day--\w+", "k-kvk-day--@outcome", "KvkDayOutcome"),
        // Kvk/_Matchup.cshtml: k-kvk-verdict-lead--@(ahead, behind or level).
        (@"k-kvk-verdict-lead--\w+", "k-kvk-verdict-lead--@", "the matchup lead sign"),
        // Kvk/_Matchup.cshtml: k-kvk-part--@SeverityClass(...) (good, warn, bad or neutral).
        (@"k-kvk-part--(?:good|warn|bad|neutral)", "k-kvk-part--@", "the verdict severity"),
        // K/_ShieldBadge.cshtml: the size (row or board) and the state (won, lost, tied, live or soon).
        (@"k-shield--(?:row|board)", "k-shield--@(Model.Board", "the shield badge size"),
        (@"k-shield--(?:won|lost|tied|live|soon)", "k-shield--@state", "the shield badge state"),
    ];

    private static readonly Regex ClassInSelector = new(@"\.(-?[A-Za-z_][\w-]*)", RegexOptions.Compiled);

    private static string AppCss =>
        File.ReadAllText(Path.Combine(SiteCssTests.RepoRoot(), "Kingshot-Utils", "wwwroot", "css", "app.css"));

    /// <summary>Every class named in a selector of app.css (not in declarations, strings, url() or attribute values).</summary>
    private static SortedSet<string> StylesheetClasses()
    {
        var css = Regex.Replace(AppCss, @"/\*.*?\*/", " ", RegexOptions.Singleline);
        css = Regex.Replace(css, "\"[^\"]*\"|'[^']*'", "\"\"");
        var classes = new SortedSet<string>(StringComparer.Ordinal);
        foreach (Match prelude in Regex.Matches(css, @"(?<=^|[{};])[^{};]*(?=\{)"))
        {
            var text = prelude.Value.Trim();
            if (text.StartsWith('@'))
                continue;
            text = Regex.Replace(text, @"\[[^\]]*\]", "");
            foreach (Match m in ClassInSelector.Matches(text))
                classes.Add(m.Groups[1].Value);
        }
        return classes;
    }

    [Fact]
    public void Every_app_css_class_is_used()
    {
        var evidence = SiteCssClassUsageTests.Evidence();
        var runTime = BuiltAtRunTime.Select(b => new Regex("^(?:" + b.Pattern + ")$")).ToList();

        var unused = StylesheetClasses()
            .Where(c => !runTime.Any(r => r.IsMatch(c)))
            .Where(c => !evidence.Any(f => Regex.IsMatch(f, @"(?<![\w-])" + Regex.Escape(c) + @"(?![\w-])")))
            .ToList();

        Assert.True(
            unused.Count == 0,
            $"{unused.Count} class(es) in app.css have no user in a view, C# or wwwroot/js: {string.Join(", ", unused)}. Delete their rules from wwwroot/css/v2/app, or, if the name is built at run time, add it to BuiltAtRunTime."
        );
    }

    [Fact]
    public void Every_run_time_entry_still_has_its_builder_and_a_class_to_cover()
    {
        var all = string.Concat(SiteCssClassUsageTests.UserFiles().Select(f => f.Text));
        var classes = StylesheetClasses();
        foreach (var (pattern, stem, why) in BuiltAtRunTime)
        {
            Assert.True(all.Contains(stem, StringComparison.Ordinal), $"'{stem}' ({why}) is no longer in the code: remove the {pattern} entry");
            Assert.True(classes.Any(c => Regex.IsMatch(c, "^(?:" + pattern + ")$")), $"no class in app.css matches {pattern}: remove the entry");
        }
    }

    [Fact]
    public void The_class_scan_reads_selectors_not_declarations()
    {
        var classes = StylesheetClasses();
        Assert.Contains("k-card", classes);
        Assert.Contains("k-fold-title", classes);
        Assert.DoesNotContain("woff2", classes);
        Assert.DoesNotContain(classes, c => char.IsDigit(c[0]));
    }
}

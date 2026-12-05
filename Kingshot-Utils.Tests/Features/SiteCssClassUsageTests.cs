using System.Text.RegularExpressions;
using Kingshot_Utils.Tests.Infrastructure;

namespace Kingshot_Utils.Tests.Features;

/// <summary>
/// Every class the stylesheet styles is used somewhere: in a view or partial (Views/ and Features/*/Views), in C# that writes
/// markup (tag helpers, HTML helpers, view components), or in a script under wwwroot/js. A rule for a class nothing writes is dead
/// weight every visitor downloads, so it is deleted rather than kept "just in case". Classes whose name is put together at run time
/// (a stem plus an enum value or a number) cannot be found by name; they are listed in <see cref="BuiltAtRunTime"/> with the code
/// that builds them.
/// </summary>
public class SiteCssClassUsageTests
{
    /// <summary>
    /// Classes built from a stem and a value, so the full name is never written out. Each entry names the stem that must still
    /// appear in the code (so an entry goes stale, and fails, when its builder is deleted) and where the value comes from.
    /// </summary>
    private static readonly (string Pattern, string Stem, string Why)[] BuiltAtRunTime =
    [
        // AllianceColour.CssClass(index): $"ally-c{n}", n in 1..AllianceColour.Count.
        (@"ally-c\d+", "ally-c{", "AllianceColour.CssClass"),
        // _OverviewTile.cshtml: admin-item--@level, an AttentionLevel (Bad, Warn, Ok, Off, Unknown).
        (@"admin-item--\w+", "admin-item--@", "AttentionLevel"),
        // _AdminNav.cshtml: admin-status-chip--@status.Tone ("ok", "warn", "bad", "info" from the admin pages).
        (@"admin-status-chip--\w+", "admin-status-chip--@", "AdminHeadStatus.Tone"),
        // _Avatar.cshtml: avatar--@Model.Size ("sm" or "lg").
        (@"avatar--\w+", "avatar--@", "the _Avatar size"),
        // _Chronicle.cshtml: $"chip chip--{kind}", a ChronicleKind in lower case.
        (@"chip--\w+", "chip--{kind}", "ChronicleKind"),
        // _WarRoomKvk.cshtml: kc-day--@status and kc-day--@outcome (KvkDayStatus, KvkDayOutcome in lower case).
        (@"kc-day--\w+", "kc-day--@", "KvkDayStatus and KvkDayOutcome"),
        // _JobsPanel.cshtml: kc-job-state--@state, a JobDisplay.
        (@"kc-job-state--\w+", "kc-job-state--@", "JobDisplay"),
        // _AllianceTools.cshtml: kc-tile--@tile.Tone (gold, ember, sage, crimson, violet, teal).
        (@"kc-tile--\w+", "kc-tile--@", "the home tool tiles"),
        // _Matchup.cshtml: kvk-verdict-lead--@(ahead | behind | level).
        (@"kvk-verdict-lead--\w+", "kvk-verdict-lead--@", "the KvK lead"),
        // _Matchup.cshtml: prep-day--@outcome and prep-result--@outcome, a KvkDayOutcome in lower case.
        (@"prep-day--\w+", "prep-day--@", "KvkDayOutcome"),
        (@"prep-result--\w+", "prep-result--@", "KvkDayOutcome"),
        // _IntelFeed.cshtml: kc-feed-icon--@tone, a feed tone in lower case.
        (@"kc-feed-icon--\w+", "kc-feed-icon--@", "the home feed tone"),
        // SortHeaderRules.Icon(prefix): $"{prefix}-sort-icon", "-sort-up" and "-sort-down", prefix "kc" for the old kc-sort headers.
        (@"kc-sort-(?:icon|up|down)", "{prefix}-sort-icon", "SortHeaderRules.Icon"),
        // Google's reCAPTCHA script adds its own badge element; no file of ours writes it.
        (@"grecaptcha-badge", "www.google.com/recaptcha/", "the reCAPTCHA script"),
    ];

    private static readonly Regex ClassInSelector = new(@"\.(-?[A-Za-z_][\w-]*)", RegexOptions.Compiled);

    /// <summary>Every class named in a selector of site.css (not in declarations, strings, url() or attribute values).</summary>
    internal static SortedSet<string> StylesheetClasses()
    {
        var css = Regex.Replace(SiteCssTests.SiteCss, @"/\*.*?\*/", " ", RegexOptions.Singleline);
        css = Regex.Replace(css, "\"[^\"]*\"|'[^']*'", "\"\"");
        var classes = new SortedSet<string>(StringComparer.Ordinal);
        // A selector is the text before a "{" back to the previous "{", "}" or ";"; declarations never hold a "{".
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

    /// <summary>The text of every file that can write a class into a page, with comments removed (a comment is not a user).</summary>
    internal static IReadOnlyList<(string Path, string Text)> UserFiles()
    {
        var app = RepoPaths.AppRoot();
        var files = Directory
            .EnumerateFiles(app, "*.*", SearchOption.AllDirectories)
            .Where(f => !IsBuildOutput(f, app))
            .Where(f =>
                f.EndsWith(".cshtml", StringComparison.Ordinal)
                || f.EndsWith(".cs", StringComparison.Ordinal)
                || (
                    f.EndsWith(".js", StringComparison.Ordinal)
                    && f.StartsWith(Path.Combine(app, "wwwroot", "js"), StringComparison.Ordinal)
                )
            );
        return files.Select(f => (f, WithoutComments(f, File.ReadAllText(f)))).ToList();
    }

    private static bool IsBuildOutput(string file, string app)
    {
        var relative = Path.GetRelativePath(app, file).Replace('\\', '/');
        return relative.StartsWith("bin/", StringComparison.Ordinal) || relative.StartsWith("obj/", StringComparison.Ordinal);
    }

    private static string WithoutComments(string path, string text)
    {
        if (path.EndsWith(".cshtml", StringComparison.Ordinal))
        {
            text = Regex.Replace(text, @"@\*.*?\*@", " ", RegexOptions.Singleline);
            text = Regex.Replace(text, "<!--.*?-->", " ", RegexOptions.Singleline);
        }
        text = Regex.Replace(text, @"/\*.*?\*/", " ", RegexOptions.Singleline);
        // A line comment starts at a line start or after a space or punctuation, so "https://" inside a string survives.
        return Regex.Replace(text, @"(?m)(^|[ \t;{}(),])//[^\n]*", "$1");
    }

    private static readonly Regex Tag = new(@"</?[A-Za-z][\w:.-]*", RegexOptions.Compiled);

    // Attributes whose values are ids, names, addresses or roles, never classes (an id often repeats a class name), and static
    // data-* values (the style guide's data-sg="panel" names a section, not a class).
    private static readonly Regex NotClassAttribute = new(
        @"(?<![\w-])(?:id|for|name|href|role|type|headers|list|form|popovertarget|aria-[\w-]+)\s*=\s*""[^""]*""|(?<![\w-])data-[\w-]+=""[^""@]*""",
        RegexOptions.Compiled
    );

    private static readonly Regex StringLiteral = new(
        @"""""""[\s\S]*?""""""|@""(?:[^""]|"""")*""|""(?:[^""\\\n]|\\.)*""|'(?:[^'\\\n]|\\.)*'|`(?:[^`\\]|\\.)*`",
        RegexOptions.Compiled
    );

    private static readonly Regex ClassList = new(@"^\s*-?[A-Za-z_][\w-]*(?:\s+-?[A-Za-z_][\w-]*)*\s*$", RegexOptions.Compiled);

    /// <summary>
    /// Where a class can be written. In a view: anywhere but a tag name, an id-like attribute or a static data-* value (Razor
    /// builds classes in code as often as in class="..."). In C# and script: a string that is a class list once its {holes} are
    /// left out ("kc-btn--sm", "chip chip--{kind}"), or a string of markup holding class=. So SQL, routes and messages that
    /// happen to contain a word like "table" are not users.
    /// </summary>
    internal static IReadOnlyList<string> Evidence() =>
        UserFiles()
            .Select(file =>
                file.Path.EndsWith(".cshtml", StringComparison.Ordinal)
                    ? NotClassAttribute.Replace(Tag.Replace(file.Text, " "), " ")
                    : string.Join(
                        "\n",
                        StringLiteral
                            .Matches(file.Text)
                            .Select(m => m.Value.Replace("\\\"", "\""))
                            .Where(s =>
                                s.Contains("class=", StringComparison.Ordinal)
                                || ClassList.IsMatch(Regex.Replace(s.Trim('"', '\'', '`', '@', '$'), @"\{[^{}]*\}", ""))
                            )
                    )
            )
            .ToList();

    private static bool IsUsed(string cls, IReadOnlyList<string> files)
    {
        var word = new Regex(@"(?<![\w-])" + Regex.Escape(cls) + @"(?![\w-])");
        return files.Any(f => word.IsMatch(f));
    }

    [Fact]
    public void Every_class_in_the_stylesheet_has_a_user()
    {
        var files = Evidence();
        var runTime = BuiltAtRunTime.Select(b => new Regex("^(?:" + b.Pattern + ")$")).ToList();

        var unused = StylesheetClasses().Where(c => !runTime.Any(r => r.IsMatch(c)) && !IsUsed(c, files)).ToList();

        Assert.True(
            unused.Count == 0,
            $"{unused.Count} class(es) in site.css have no user in a view, C# or wwwroot/js: {string.Join(", ", unused)}. Delete their rules from wwwroot/css/src, or, if the name is built at run time, add it to BuiltAtRunTime with the code that builds it."
        );
    }

    [Fact]
    public void Every_run_time_entry_still_has_its_builder_and_a_class_to_cover()
    {
        var all = string.Concat(UserFiles().Select(f => f.Text));
        var classes = StylesheetClasses();
        foreach (var (pattern, stem, why) in BuiltAtRunTime)
        {
            Assert.True(
                all.Contains(stem, StringComparison.Ordinal),
                $"'{stem}' ({why}) is no longer in the code: remove the {pattern} entry"
            );
            Assert.True(
                classes.Any(c => Regex.IsMatch(c, "^(?:" + pattern + ")$")),
                $"no class in site.css matches {pattern}: remove the entry"
            );
        }
    }

    [Fact]
    public void The_class_scan_reads_selectors_not_declarations()
    {
        // The scan must see classes in compound, descendant and :not()/:is() selectors, and ignore url("x.woff2") and numbers.
        var classes = StylesheetClasses();
        Assert.Contains("kc-btn", classes);
        Assert.Contains("kc-fold-title", classes);
        Assert.DoesNotContain("woff2", classes);
        Assert.DoesNotContain(classes, c => char.IsDigit(c[0]));
    }
}

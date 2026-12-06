using System.Text;
using System.Text.RegularExpressions;
using Kingshot_Utils.Tests.Features;

namespace Kingshot_Utils.Tests.V2;

/// <summary>
/// The Arabic rule set as a source scan of wwwroot/css/v2/app/*.css (design critique fix plan, section 4.4 A): no tracking and no
/// mono face on text that may be Arabic (R3, R4), no case transforms without an Arabic reset (R5), down carets drawn with physical
/// sides (R7), no mid-word breaking in labels (R8), and no bare class styled by rules in two files (the class of bug that made the
/// gift card inherit the inline chip's mono font and tracking). A declaration that only ever holds Latin text carries a
/// <c>/* Latin ... */</c> marker on its line (or the line above); a shared class may be listed in ArabicCssAllow.txt.
/// </summary>
public class ArabicCssRulesTests
{
    internal sealed record Decl(string File, string Selector, string Prop, string Value, bool Latin, int Line, int Layer);

    // The cascade layers in the order 00-layers.css declares them: a later layer wins whatever the selector weight, so an Arabic
    // reset only works from the same layer as the rule it resets or a later one.
    private static readonly string[] Layers = ["k-reset", "k-base", "k-components", "k-pages", "k-utilities"];

    private static int LayerOf(IEnumerable<string> headers)
    {
        var name = headers.FirstOrDefault(h => h.StartsWith("@layer ", StringComparison.Ordinal))?[7..].Trim();
        var at = name is null ? -1 : Array.IndexOf(Layers, name);
        return at < 0 ? Layers.Length : at;
    }

    private static readonly string AppDir = Path.Combine(SiteCssTests.RepoRoot(), "Kingshot-Utils", "wwwroot", "css", "v2", "app");

    private static string Squash(string s) => Regex.Replace(s.Trim(), @"\s+", " ");

    /// <summary>Every declaration of every style rule (nested at-rules are looked through, keyframes skipped), one per selector of a selector list.</summary>
    internal static List<Decl> Parse(string file, string css)
    {
        css = css.Replace("\r\n", "\n");
        var lines = css.Split('\n');
        var result = new List<Decl>();
        var stack = new List<(string Header, bool At, bool Keyframes)>();
        var text = new StringBuilder();
        var line = 0;
        for (var i = 0; i < css.Length; i++)
        {
            var c = css[i];
            if (c == '/' && i + 1 < css.Length && css[i + 1] == '*')
            {
                var end = css.IndexOf("*/", i + 2, StringComparison.Ordinal);
                end = end < 0 ? css.Length - 2 : end;
                line += css.AsSpan(i, end + 2 - i).Count('\n');
                i = end + 1;
                continue;
            }

            if (c == '\n')
                line++;
            if (c == '{')
            {
                var header = Squash(text.ToString());
                stack.Add((header, header.StartsWith('@'), header.StartsWith("@keyframes", StringComparison.Ordinal)));
                text.Clear();
            }
            else if (c == '}')
            {
                stack.RemoveAt(stack.Count - 1);
                text.Clear();
            }
            else if (c == ';')
            {
                var decl = Squash(text.ToString());
                text.Clear();
                var colon = decl.IndexOf(':');
                if (colon < 0 || stack.Count == 0 || stack[^1].At || stack.Any(s => s.Keyframes))
                    continue;
                var latin = (line < lines.Length && lines[line].Contains("/* Latin", StringComparison.Ordinal))
                    || (line > 0 && lines[line - 1].TrimStart().StartsWith("/* Latin", StringComparison.Ordinal));
                foreach (var sel in SplitSelectors(stack[^1].Header).SelectMany(ExpandIs))
                    result.Add(new Decl(file, sel, decl[..colon].Trim(), decl[(colon + 1)..].Trim(), latin, line + 1, LayerOf(stack.Select(s => s.Header))));
            }
            else
            {
                text.Append(c);
            }
        }

        return result;
    }

    /// <summary>":lang(ar) :is(h1, h2)" is read as ":lang(ar) h1" and ":lang(ar) h2" (one level, which is all the sources use).</summary>
    private static IEnumerable<string> ExpandIs(string selector)
    {
        var m = Regex.Match(selector, @":is\(([^()]*)\)");
        if (!m.Success)
            return [selector];
        return m.Groups[1].Value.Split(',').Select(a => Squash(selector[..m.Index] + a.Trim() + selector[(m.Index + m.Length)..]));
    }

    private static IEnumerable<string> SplitSelectors(string list)
    {
        var depth = 0;
        var start = 0;
        for (var i = 0; i <= list.Length; i++)
        {
            if (i == list.Length || (list[i] == ',' && depth == 0))
            {
                var s = Squash(list[start..i]);
                if (s.Length > 0)
                    yield return s;
                start = i + 1;
            }
            else if (list[i] == '(')
                depth++;
            else if (list[i] == ')')
                depth--;
        }
    }

    private static List<Decl> All() =>
        Directory.GetFiles(AppDir, "*.css").OrderBy(f => f, StringComparer.Ordinal)
            .SelectMany(f => Parse(Path.GetFileName(f), File.ReadAllText(f))).ToList();

    private static string Plain(string selector) => Squash(selector.Replace(":lang(ar)", "", StringComparison.Ordinal));

    private static bool IsArabicRule(string selector) => selector.Contains(":lang(ar)", StringComparison.Ordinal);

    private static bool Zero(string v) => v is "0" or "0px" or "0em" or "normal" or "inherit";

    /// <summary>True when some :lang(ar) rule for the same selector, in the same cascade layer or a later one, sets <paramref name="prop"/> to a value passing <paramref name="ok"/>.</summary>
    private static bool HasArabicReset(List<Decl> all, Decl rule, string prop, Func<string, bool> ok) =>
        all.Any(d => IsArabicRule(d.Selector) && Plain(d.Selector) == rule.Selector && d.Prop == prop && ok(d.Value) && d.Layer >= rule.Layer);

    [Fact]
    public void Text_that_may_be_Arabic_has_no_tracking_and_no_mono_face()
    {
        var all = All();
        var bad = new List<string>();
        foreach (var d in all.Where(d => !IsArabicRule(d.Selector) && !d.Latin))
        {
            if (d.Prop == "letter-spacing" && !Zero(d.Value) && !HasArabicReset(all, d, "letter-spacing", Zero))
                bad.Add($"{d.File}:{d.Line} {d.Selector} {{ letter-spacing: {d.Value} }} (R3: mark it /* Latin ... */ or add a :lang(ar) reset)");
            if ((d.Prop is "font-family" or "font") && d.Value.Contains("--k-font-mono", StringComparison.Ordinal)
                && !HasArabicReset(all, d, "font-family", v => !v.Contains("--k-font-mono", StringComparison.Ordinal)))
                bad.Add($"{d.File}:{d.Line} {d.Selector} {{ {d.Prop}: mono }} (R4: mark it /* Latin ... */ on Latin-only content)");
        }

        Assert.True(bad.Count == 0, string.Join("\n", bad));
    }

    [Fact]
    public void Uppercase_text_has_an_Arabic_reset()
    {
        var all = All();
        var bad = all.Where(d => !IsArabicRule(d.Selector) && d.Prop == "text-transform" && d.Value == "uppercase" && !d.Latin
                && !HasArabicReset(all, d, "text-transform", v => v == "none"))
            .Select(d => $"{d.File}:{d.Line} {d.Selector} (R5: add a :lang(ar) rule with text-transform: none)").ToList();

        Assert.True(bad.Count == 0, string.Join("\n", bad));
    }

    [Fact]
    public void Carets_are_drawn_with_physical_sides()
    {
        var bad = All().Where(d => d.Selector.Contains("caret", StringComparison.Ordinal)
                && (d.Prop.StartsWith("border-inline", StringComparison.Ordinal) || d.Prop.StartsWith("inset-inline", StringComparison.Ordinal)))
            .Select(d => $"{d.File}:{d.Line} {d.Selector} {{ {d.Prop} }} (R7: a down caret has no reading direction)").ToList();

        Assert.True(bad.Count == 0, string.Join("\n", bad));
    }

    [Fact]
    public void Labels_never_break_inside_a_word()
    {
        var bad = All().Where(d => d.Prop == "overflow-wrap" && d.Value == "anywhere"
                && Regex.IsMatch(d.Selector, "label|unit|tab|chip|badge"))
            .Select(d => $"{d.File}:{d.Line} {d.Selector} (R8: overflow-wrap: anywhere is for user content, not labels)").ToList();

        Assert.True(bad.Count == 0, string.Join("\n", bad));
    }

    [Fact]
    public void A_bare_class_is_styled_in_one_file_only()
    {
        // Only top-level rules count: the same class inside a media query or container query is a variant of the rule beside it.
        var allowFile = Path.Combine(SiteCssTests.RepoRoot(), "Kingshot-Utils.Tests", "V2", "ArabicCssAllow.txt");
        var allowed = File.ReadAllLines(allowFile).Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith('#')).ToHashSet();
        var bare = new Regex(@"^\.[A-Za-z0-9_-]+$");
        var byClass = Directory.GetFiles(AppDir, "*.css").OrderBy(f => f, StringComparer.Ordinal)
            .SelectMany(f => TopLevelSelectors(Path.GetFileName(f), File.ReadAllText(f)))
            .Where(x => bare.IsMatch(x.Selector))
            .GroupBy(x => x.Selector, x => x.File).ToList();
        var bad = byClass.Where(g => g.Distinct().Count() > 1 && !allowed.Contains(g.Key))
            .Select(g => $"{g.Key} is styled in {string.Join(", ", g.Distinct())}: rename one (see .k-code and .k-code-chip) or list it in ArabicCssAllow.txt").ToList();

        Assert.True(bad.Count == 0, string.Join("\n", bad));
    }

    /// <summary>The selectors of the style rules that sit directly in the file or inside @layer only.</summary>
    private static IEnumerable<(string File, string Selector)> TopLevelSelectors(string file, string css)
    {
        css = Regex.Replace(css, @"/\*.*?\*/", "", RegexOptions.Singleline);
        var stack = new List<string>();
        var text = new StringBuilder();
        foreach (var c in css)
        {
            if (c == '{')
            {
                var header = Squash(text.ToString());
                text.Clear();
                if (!header.StartsWith('@') && stack.All(h => h.StartsWith("@layer", StringComparison.Ordinal)))
                {
                    foreach (var s in SplitSelectors(header))
                        yield return (file, s);
                }

                stack.Add(header);
            }
            else if (c == '}')
            {
                stack.RemoveAt(stack.Count - 1);
                text.Clear();
            }
            else if (c == ';')
                text.Clear();
            else
                text.Append(c);
        }
    }

    [Fact]
    public void The_scan_sees_the_known_bad_shapes()
    {
        // The scanner itself: a marked declaration is Latin, an unmarked one is not, and a :lang(ar) rule is recognised.
        var d = Parse("t.css", "@layer k-components {\n  .x {\n    letter-spacing: 0.1em; /* Latin code */\n    font-family: var(--k-font-mono);\n  }\n  :lang(ar) .x { letter-spacing: 0; }\n}\n");
        Assert.True(d.Single(x => x.Prop == "letter-spacing" && x.Value == "0.1em").Latin);
        Assert.False(d.Single(x => x.Prop == "font-family").Latin);
        Assert.Contains(d, x => x.Selector == ":lang(ar) .x" && x.Prop == "letter-spacing");
        Assert.Equal(".x", Plain(":lang(ar) .x"));
        Assert.All(d, x => Assert.Equal(2, x.Layer));
    }
}

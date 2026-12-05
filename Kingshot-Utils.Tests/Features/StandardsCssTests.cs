using System.Text.RegularExpressions;

namespace Kingshot_Utils.Tests.Features;

/// <summary>
/// The standards of the shell redesign, pinned on the v2 CSS sources: the Arabic Joining Rule wherever tracking is set, the
/// 13px Arabic floor, no mono face under Arabic, and control edges that hold 3:1. Codes (gift codes, claim codes) are Latin in
/// every language: a line marked <c>/* Latin code */</c> keeps its tracking, size and mono face under Arabic.
/// </summary>
public class StandardsCssTests
{
    private const string LatinCode = "/* Latin code */";

    /// <summary>Splits a selector list at its top-level commas (a comma inside :is(...) stays).</summary>
    private static IEnumerable<string> TopLevel(string selector)
    {
        var depth = 0;
        var start = 0;
        for (var i = 0; i < selector.Length; i++)
        {
            if (selector[i] == '(')
                depth++;
            else if (selector[i] == ')')
                depth--;
            else if (selector[i] == ',' && depth == 0)
            {
                yield return selector[start..i].Trim();
                start = i + 1;
            }
        }
        yield return selector[start..].Trim();
    }

    /// <summary>The selectors that a <c>:lang(ar)</c> rule sets by the given declaration pattern (a <c>:lang(ar) :is(a, b)</c> counts for a and b).</summary>
    private static HashSet<string> ArabicRules(string declaration)
    {
        var resets = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (_, selector, body) in SiteCssTests.Rules())
        {
            if (!Regex.IsMatch(body, declaration))
                continue;
            foreach (var part in TopLevel(selector))
            {
                var inner = Regex.Match(part, @"^:lang\(ar\)\s+:is\((.+)\)$");
                if (inner.Success)
                {
                    foreach (var name in TopLevel(inner.Groups[1].Value))
                        resets.Add(name);
                    continue;
                }
                var m = Regex.Match(part, @"^:lang\(ar\)\s+(.+)$");
                if (m.Success)
                    resets.Add(m.Groups[1].Value.Trim());
            }
        }
        return resets;
    }

    // Tightened tracking on numerals (Western digits in every language), not on words.
    private static readonly string[] NumeralSelectors =
        [".k-stat__value", ".k-cd__val", ".k-status__code", ".k-home-gift-count", ".k-plan-price"];

    [Fact]
    public void Every_rule_that_tracks_letters_is_reset_under_Arabic()
    {
        var resets = ArabicRules(@"letter-spacing:\s*0\s*;");
        var missing = new List<string>();
        foreach (var (file, selector, body) in SiteCssTests.Rules())
        {
            if (selector.Contains(":lang(ar)", StringComparison.Ordinal))
                continue;
            var tracking = Regex.Matches(body, @"letter-spacing:\s*([^;]+);[^
]*");
            if (
                tracking.Count == 0
                || tracking.All(t =>
                    t.Value.Contains(LatinCode, StringComparison.Ordinal)
                    || Regex.IsMatch(t.Groups[1].Value.Trim(), @"^(0|normal|inherit)$")
                )
            )
                continue;
            foreach (var part in TopLevel(selector))
                if (!resets.Contains(part) && !NumeralSelectors.Contains(part))
                    missing.Add($"{part} ({file})");
        }

        Assert.True(missing.Count == 0, "letter-spacing with no :lang(ar) reset: " + string.Join(", ", missing));
    }

    [Fact]
    public void Headings_and_display_titles_drop_their_tight_tracking_in_Arabic()
    {
        var resets = ArabicRules(@"letter-spacing:\s*0\s*;");
        foreach (var name in new[] { "h1", "h2", "h3", "h4", "body", ".k-page-title", ".k-home-hero-title" })
            Assert.Contains(name, resets);
    }

    [Fact]
    public void Arabic_keeps_the_type_scale_floor()
    {
        // v2 has one type scale for both scripts: its smallest step is 0.75rem (12px) and no :lang(ar) rule lowers any step.
        // (The old site had a 13px Arabic step; v2 does not, so the 12px caption in Arabic is a design decision, noted in the PR.)
        Assert.Matches(@"--k-text-xs:\s*0\.75rem\s*;", SiteCssTests.Source("01-primitives.css"));
        var lowered = SiteCssTests
            .Rules()
            .Where(r => r.Selector.Contains(":lang(ar)", StringComparison.Ordinal) && Regex.IsMatch(r.Body, @"--k-text-(xs|sm)\s*:"))
            .ToList();
        Assert.Empty(lowered);
    }

    [Fact]
    public void Fixed_font_sizes_under_13px_are_only_the_two_known_ones()
    {
        // Known gaps, not resized (the owner decides): selector AND value are pinned, so any other size on them, or any new small size, fails.
        (string Selector, string Value)[] known = [(".k-tabbar .k-tab", "0.6875rem"), (".k-home-count .k-cd__unit", "0.625rem")];
        var small = new List<string>();
        foreach (var (file, selector, body) in SiteCssTests.Rules())
        {
            if (file == "01-primitives.css")
                continue;
            foreach (Match size in Regex.Matches(body, @"font-size:\s*([^;]+);[^
]*"))
            {
                if (size.Value.Contains(LatinCode, StringComparison.Ordinal))
                    continue;
                var value = size.Groups[1].Value.Trim();
                foreach (Match v in Regex.Matches(value, @"(?<![\w.-])(\d*\.?\d+)(px|rem)"))
                {
                    var px =
                        double.Parse(v.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)
                        * (v.Groups[2].Value == "rem" ? 16 : 1);
                    if (px < 13 && !known.Contains((selector, value)))
                        small.Add($"{selector} {value} ({file})");
                }
            }
        }
        Assert.True(small.Count == 0, "font sizes under 13px: " + string.Join(", ", small));
        foreach (var (selector, value) in known)
            Assert.Contains(SiteCssTests.Rules(), r => r.Selector == selector && r.Body.Contains("font-size: " + value + ";"));
    }

    [Fact]
    public void Arabic_text_never_sits_in_the_mono_face()
    {
        // JetBrains Mono has no Arabic: a mono element that can hold an Arabic word must switch to the text face under lang=ar.
        var arabicBody = ArabicRules(@"font-family:\s*var\(--k-font-(?:text|sans)\)\s*;");

        var missing = new List<string>();
        foreach (var (file, selector, body) in SiteCssTests.Rules())
        {
            if (file == "01-primitives.css" || selector.Contains(":lang(ar)", StringComparison.Ordinal))
                continue;
            var mono = Regex.Matches(body, @"font-family:\s*var\(--k-font-mono\)\s*;[^\n]*");
            if (mono.Count == 0 || mono.All(m => m.Value.Contains(LatinCode, StringComparison.Ordinal)))
                continue;
            foreach (var part in selector.Split(',').Select(p => p.Trim()))
                if (!arabicBody.Contains(part))
                    missing.Add($"{part} ({file})");
        }

        Assert.True(missing.Count == 0, "mono elements with no Arabic text-face rule: " + string.Join(", ", missing));
    }

    [Theory]
    [InlineData("21-forms.css", ".k-input, .k-select")]
    public void Control_edges_use_the_three_to_one_line(string file, string selector)
    {
        var body = SiteCssTests.Rules().First(r => r.File == file && r.Selector == selector).Body;
        Assert.Matches(@"border:\s*1px solid var\(--k-line-strong\)", body);
    }
}

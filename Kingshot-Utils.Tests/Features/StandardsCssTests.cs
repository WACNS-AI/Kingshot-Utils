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
        // The smallest step is 0.75rem (12px) in Latin and 0.8125rem (13px) under :lang(ar); no other :lang(ar) rule lowers a text step.
        var primitives = SiteCssTests.Source("01-primitives.css");
        Assert.Matches(@":root\s*\{[^}]*--k-text-xs:\s*0\.75rem\s*;", primitives);
        Assert.Matches(@":lang\(ar\)\s*\{\s*--k-text-xs:\s*0\.8125rem\s*;\s*\}", primitives);
        var lowered = SiteCssTests
            .Rules()
            .Where(r => r.Selector.Contains(":lang(ar)", StringComparison.Ordinal))
            .SelectMany(r => Regex.Matches(r.Body, @"--k-text-\w+:\s*([\d.]+)rem").Select(m => (r.File, Size: double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture))))
            .Where(x => x.Size < 0.8125)
            .ToList();
        Assert.Empty(lowered);
    }

    [Fact]
    public void No_fixed_font_size_is_under_13px()
    {
        // Sizes come from the type scale (whose smallest step is 13px in Arabic); a fixed size under 13px fails, unless it is a Latin code.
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
                    if (px < 13)
                        small.Add($"{selector} {value} ({file})");
                }
            }
        }
        Assert.True(small.Count == 0, "font sizes under 13px: " + string.Join(", ", small));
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

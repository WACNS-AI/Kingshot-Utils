using System.Text.RegularExpressions;

namespace Kingshot_Utils.Tests.Features;

/// <summary>
/// The standards fixes of the shell redesign, pinned on the CSS sources: the Arabic Joining Rule wherever tracking is set, the
/// 13px Arabic floor, and control edges that hold 3:1. Codes (gift codes, claim codes) are Latin in every language: a line
/// marked <c>/* Latin code */</c> keeps its tracking and size under Arabic.
/// </summary>
public class StandardsCssTests
{
    private const string LatinCode = "/* Latin code */";

    private static readonly Regex Rule = new(@"([^{}]+)\{([^{}]*)\}", RegexOptions.Compiled);

    private static IEnumerable<(string File, string Selector, string Body)> Rules()
    {
        foreach (var file in SiteCssTests.SourceOrder())
        {
            var css = SiteCssTests.Source(file);
            foreach (Match m in Rule.Matches(css))
            {
                var selector = Regex.Replace(m.Groups[1].Value, @"/\*.*?\*/", "", RegexOptions.Singleline).Trim();
                yield return (file, Regex.Replace(selector, @"\s+", " "), m.Groups[2].Value);
            }
        }
    }

    /// <summary>The selectors that the overrides layer resets under <c>:lang(ar)</c> (letter-spacing: 0).</summary>
    private static HashSet<string> ArabicResets()
    {
        var resets = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (_, selector, body) in Rules())
        {
            if (!Regex.IsMatch(body, @"letter-spacing:\s*0\s*;"))
                continue;
            foreach (var part in selector.Split(','))
            {
                var m = Regex.Match(part.Trim(), @"^:lang\(ar\)\s+(.+)$");
                if (m.Success)
                    resets.Add(m.Groups[1].Value.Trim());
            }
        }
        return resets;
    }

    [Fact]
    public void Every_rule_that_tracks_letters_is_reset_under_Arabic()
    {
        var resets = ArabicResets();
        var missing = new List<string>();
        foreach (var (file, selector, body) in Rules())
        {
            if (selector.Contains(":lang(ar)", StringComparison.Ordinal))
                continue;
            var tracking = Regex.Matches(body, @"letter-spacing:\s*([^;]+);[^\n]*");
            if (
                tracking.Count == 0
                || tracking.All(t => t.Value.Contains(LatinCode, StringComparison.Ordinal) || t.Groups[1].Value.Trim() is "0" or "normal")
            )
                continue;
            foreach (var part in selector.Split(',').Select(p => p.Trim()))
                if (!resets.Contains(part))
                    missing.Add($"{part} ({file})");
        }

        Assert.True(missing.Count == 0, "letter-spacing with no :lang(ar) reset: " + string.Join(", ", missing));
    }

    [Fact]
    public void Arabic_captions_never_drop_below_13px()
    {
        // One caption size: the old 12px-in-Arabic step is folded into the caption token, which is 13px under lang=ar.
        Assert.All(SiteCssTests.SourceOrder(), file => Assert.DoesNotContain("--ks-text-sm", SiteCssTests.Source(file)));
        Assert.DoesNotContain("--ks-text-sm", SiteCssTests.SiteCss);
        Assert.Matches(@":lang\(ar\)\s*\{[^}]*--ks-text-xs:\s*0\.8125rem;", SiteCssTests.Source("10-legacy-misc.css"));

        // No fixed size under 13px outside the tokens, unless it is a Latin code.
        var small = new List<string>();
        foreach (var (file, selector, body) in Rules())
        {
            if (file == "01-tokens.css")
                continue;
            foreach (Match size in Regex.Matches(body, @"font-size:\s*([^;]+);[^\n]*"))
            {
                if (size.Value.Contains(LatinCode, StringComparison.Ordinal))
                    continue;
                foreach (Match v in Regex.Matches(size.Groups[1].Value, @"(?<![\w.-])(\d*\.?\d+)(px|rem)\b"))
                {
                    var px =
                        double.Parse(v.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)
                        * (v.Groups[2].Value == "rem" ? 16 : 1);
                    if (px < 13)
                        small.Add($"{selector} {size.Groups[1].Value.Trim()} ({file})");
                }
            }
        }
        Assert.True(small.Count == 0, "font sizes under 13px: " + string.Join(", ", small));

        // Sizes that are a fraction of their parent are held at 13px in Arabic.
        var floor = SiteCssTests.Source("90-overrides.css");
        Assert.Matches(
            @":lang\(ar\) small,\s*:lang\(ar\) \.form-text,\s*:lang\(ar\) \.kc-chip\s*\{\s*font-size:\s*max\(0\.8125rem, 0\.875em\);",
            floor
        );
    }

    [Fact]
    public void Arabic_text_never_sits_in_the_mono_face()
    {
        // JetBrains Mono has no Arabic: a mono element that can hold an Arabic word must switch to the body face under lang=ar.
        var arabicBody = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (_, selector, body) in Rules())
        {
            if (!Regex.IsMatch(body, @"font-family:\s*var\(--ks-font\)\s*;"))
                continue;
            foreach (var part in selector.Split(','))
            {
                var m = Regex.Match(part.Trim(), @"^:lang\(ar\)\s+(.+)$");
                if (m.Success)
                    arabicBody.Add(m.Groups[1].Value.Trim());
            }
        }

        var missing = new List<string>();
        foreach (var (file, selector, body) in Rules())
        {
            if (file == "01-tokens.css" || selector.Contains(":lang(ar)", StringComparison.Ordinal))
                continue;
            var mono = Regex.Matches(body, @"font-family:\s*var\(--ks-font-mono\)\s*;[^
]*");
            if (mono.Count == 0 || mono.All(m => m.Value.Contains(LatinCode, StringComparison.Ordinal)))
                continue;
            foreach (var part in selector.Split(',').Select(p => p.Trim()))
                if (!arabicBody.Contains(part))
                    missing.Add($"{part} ({file})");
        }

        Assert.True(missing.Count == 0, "mono elements with no Arabic body-face rule: " + string.Join(", ", missing));
    }

    [Theory]
    [InlineData("02-controls.css", ".form-control")]
    [InlineData("02-controls.css", ".form-select")]
    [InlineData("02-controls.css", ".form-check-input")]
    [InlineData("03-shell.css", ".lang-select")]
    [InlineData("03-shell.css", ".lang-go")]
    public void Control_edges_use_the_three_to_one_line(string file, string selector)
    {
        var body = Rules().First(r => r.File == file && r.Selector == selector).Body;
        Assert.Matches(@"border:\s*1px solid var\(--ks-line-input\)", body);
    }
}

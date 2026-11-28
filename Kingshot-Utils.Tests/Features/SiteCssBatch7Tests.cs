using System.Text.RegularExpressions;

namespace Kingshot_Utils.Tests.Features;

/// <summary>Checks the batch 7 (account and system pages) block of site.css.</summary>
public class SiteCssBatch7Tests
{
    private const string Open = "/* ==== kc batch 7: account and system ==== */";
    private const string Close = "/* ==== end kc batch 7 ==== */";

    private static readonly Regex OtherBatchMarker = new(@"/\* ==== (end )?kc batch (?!7\b)[^*]*==== \*/", RegexOptions.Compiled);

    private static string Block()
    {
        var css = SiteCssTests.SiteCss;
        var start = css.IndexOf(Open, StringComparison.Ordinal);
        var end = css.IndexOf(Close, StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start, "batch 7 block markers missing or out of order");
        return css[(start + Open.Length)..end];
    }

    [Fact]
    public void Batch7_block_exists_once_and_is_last()
    {
        var css = SiteCssTests.SiteCss;
        Assert.Equal(1, Regex.Matches(css, Regex.Escape(Open)).Count);
        Assert.Equal(1, Regex.Matches(css, Regex.Escape(Close)).Count);
        Assert.True(css.IndexOf(Open, StringComparison.Ordinal) < css.IndexOf(Close, StringComparison.Ordinal));
        // No other batch's block opens or closes inside ours.
        Assert.False(OtherBatchMarker.IsMatch(Block()), "another batch's marker sits inside the batch 7 block");
        // Whatever follows the end marker is whitespace or other batches' own marked blocks.
        var after = css[(css.IndexOf(Close, StringComparison.Ordinal) + Close.Length)..];
        var unmarked = Regex.Replace(after, @"/\* ==== kc batch [^*]*==== \*/.*?/\* ==== end kc batch [^*]*==== \*/", "", RegexOptions.Singleline);
        Assert.Empty(unmarked.Trim());
    }

    [Fact]
    public void Batch7_block_uses_tokens_only()
    {
        var stripped = Regex.Replace(Block(), @"var\([^)]*\)", "");
        stripped = Regex.Replace(stripped, @"color-mix\([^;]*\)", m => Regex.Replace(m.Value, @"#[0-9A-Fa-f]{3,8}\b|\brgba?\(", "RAW"));
        Assert.DoesNotMatch(@"#[0-9A-Fa-f]{3,8}\b|\brgba?\(", stripped);
    }

    [Fact]
    public void Batch7_classes_are_used()
    {
        var root = SiteCssTests.RepoRoot();
        var app = Path.Combine(root, "Kingshot-Utils");
        var sources = Directory.EnumerateFiles(Path.Combine(app, "Views"), "*.cshtml", SearchOption.AllDirectories)
            .Append(Path.Combine(app, "Access", "BlockedPage.cs"))
            .Select(File.ReadAllText)
            .ToList();
        var text = string.Join("\n", sources);

        var withoutComments = Regex.Replace(Block(), @"/\*.*?\*/", "", RegexOptions.Singleline);
        var classes = Regex.Matches(withoutComments, @"\.(kc7-[a-z0-9_-]+)").Select(m => m.Groups[1].Value).Distinct().ToList();
        Assert.NotEmpty(classes);
        var unused = classes.Where(c => !Regex.IsMatch(text, @"(?<![\w-])" + Regex.Escape(c) + @"(?![\w-])")).ToList();
        Assert.True(unused.Count == 0, "unused kc7 classes: " + string.Join(", ", unused));
    }

    [Fact]
    public void Old_account_rules_are_gone()
    {
        // Rules whose views were redesigned and have no remaining user. The admin pages still use
        // .signin, .acct-danger, .acct-delete-btn, .acct-claim-code and .claim-steps, so those stay.
        var css = SiteCssTests.SiteCss;
        Assert.DoesNotContain(".signin .btn", css);
        Assert.DoesNotContain(".acct-email", css);
    }

    [Fact]
    public void Danger_text_meets_AA()
    {
        var tokens = SiteCssTests.RootTokens(SiteCssTests.SiteCss);
        var ratio = SiteCssTests.Contrast(SiteCssTests.Hex(tokens, "--ks-enemy-text"), SiteCssTests.Hex(tokens, "--ks-panel"));
        Assert.True(ratio >= 4.5, $"--ks-enemy-text on --ks-panel is {ratio:F2}:1");
    }
}

using System.Text.RegularExpressions;

namespace Kingshot_Utils.Tests.Features;

/// <summary>Checks the account and system pages source (wwwroot/css/src/20-kc-account-system.css).</summary>
public class SiteCssBatch7Tests
{
    private const string File7 = "20-kc-account-system.css";

    private static string Block() => SiteCssTests.Source(File7);

    [Fact]
    public void Account_system_source_is_listed_once_and_holds_no_other_areas_marker()
    {
        Assert.Equal(1, SiteCssTests.SourceOrder().Count(n => n == File7));
        // No batch marker of any area sits in the source (they were folded into per-area files).
        Assert.DoesNotContain("kc batch", Block());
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

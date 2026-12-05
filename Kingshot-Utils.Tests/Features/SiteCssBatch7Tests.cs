using System.Text.RegularExpressions;

namespace Kingshot_Utils.Tests.Features;

/// <summary>Checks the account and sign-in pages source (wwwroot/css/v2/app/60-accounts.css) and that the old account rules did not survive.</summary>
public class SiteCssBatch7Tests
{
    private const string AccountsFile = "60-accounts.css";

    private static string Block() => SiteCssTests.Source(AccountsFile);

    [Fact]
    public void Accounts_source_exists_once_and_holds_no_batch_marker()
    {
        Assert.Equal(1, SiteCssTests.SourceOrder().Count(n => n == AccountsFile));
        Assert.DoesNotContain("batch", Block(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Accounts_block_uses_tokens_only()
    {
        var stripped = Regex.Replace(Block(), @"var\([^)]*\)", "");
        stripped = Regex.Replace(
            stripped,
            @"color-mix\([^;]*\)",
            m => Regex.Replace(m.Value, @"#[0-9A-Fa-f]{3,8}\b|\brgba?\(|\boklch\(", "RAW")
        );
        Assert.DoesNotMatch(@"#[0-9A-Fa-f]{3,8}\b|\brgba?\(|\bhsla?\(|\boklch\(", stripped);
    }

    [Fact]
    public void Account_classes_are_used()
    {
        var evidence = SiteCssClassUsageTests.Evidence();
        var withoutComments = Regex.Replace(Block(), @"/\*.*?\*/", "", RegexOptions.Singleline);
        var classes = Regex
            .Matches(withoutComments, @"\.(k-(?:account|auth)[a-z0-9_-]*)")
            .Select(m => m.Groups[1].Value)
            .Distinct()
            .ToList();
        Assert.NotEmpty(classes);
        var unused = classes.Where(c => !evidence.Any(f => Regex.IsMatch(f, @"(?<![\w-])" + Regex.Escape(c) + @"(?![\w-])"))).ToList();
        Assert.True(unused.Count == 0, "unused account classes: " + string.Join(", ", unused));
    }

    [Fact]
    public void Old_account_rules_are_gone()
    {
        var css = SiteCssTests.SiteCss;
        Assert.DoesNotContain(".signin .btn", css);
        Assert.DoesNotContain(".acct-email", css);
        Assert.DoesNotContain(".acct-danger", css);
        Assert.DoesNotContain(".acct-delete-btn", css);
        Assert.DoesNotContain(".acct-claim-code", css);
        Assert.DoesNotContain(".claim-steps", css);
    }

    [Fact]
    public void Danger_text_is_a_state_token_not_a_literal_colour()
    {
        // The danger zone takes the theme's loss colour, which Every_theme_meets_contrast holds to 4.5:1 on every ground in every theme.
        var danger = Regex.Match(Block(), @"\.k-account-danger\s*\{([^}]*)\}").Groups[1].Value;
        Assert.NotEmpty(danger);
        Assert.Contains("var(--k-loss", danger);
    }
}

using System.Text.RegularExpressions;
using Kingshot_Utils.Tests.Features;

namespace Kingshot_Utils.Tests.V2;

/// <summary>Layout bugs found on the style guide, kept fixed: the right-to-left tick, the narrow row and the tab bar's own classes.</summary>
public class ComponentCssRegressionTests
{
    private static string Css(string file) =>
        File.ReadAllText(Path.Combine(SiteCssTests.RepoRoot(), "Kingshot-Utils", "wwwroot", "css", "v2", "app", file));

    [Fact]
    public void The_check_tick_is_drawn_from_the_left_border_in_rtl_too()
    {
        // LTR: bottom + inline-start border, turned -45deg. In rtl inline-start is the right edge, which would mirror the tick,
        // so there the end (left) border is used instead.
        var css = Css("21-forms.css");
        Assert.Matches(@"\.k-check-input::before\s*\{[^}]*border-inline-start:\s*2px solid", css);
        Assert.Matches(@"\[dir=""rtl""\] \.k-check-input::before\s*\{[^}]*border-inline-start:\s*0;[^}]*border-inline-end:\s*2px solid", css);
    }

    [Fact]
    public void A_row_lets_its_value_drop_below_the_title_instead_of_squeezing_it()
    {
        var css = Css("32-rows.css");
        Assert.Matches(@"\.k-row\s*\{[^}]*flex-wrap:\s*wrap", css);
        Assert.Matches(@"\.k-row__text\s*\{[^}]*flex:\s*1 1 [\d.]+rem", css);
    }

    [Fact]
    public void The_shell_tab_bar_styles_only_its_own_tabs()
    {
        // The in-page .k-tabs .k-tab (42-tabs.css) must not inherit the phone bar: every .k-tab* class in 10-shell.css sits under .k-tabbar.
        var shell = Regex.Replace(Css("10-shell.css"), @"/\*.*?\*/", "", RegexOptions.Singleline);
        foreach (Match rule in Regex.Matches(shell, @"(?<=^|[{};])[^{};]*(?=\{)"))
            foreach (var selector in rule.Value.Split(','))
                if (Regex.IsMatch(selector, @"(?<![\w-])\.k-tab(?:-ico|-label)?(?![\w-])"))
                    Assert.True(selector.Contains(".k-tabbar"), $"'{selector.Trim()}' in 10-shell.css is not scoped to .k-tabbar");
    }
}

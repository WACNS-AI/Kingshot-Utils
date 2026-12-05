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
        Assert.Matches(@"\.k-check-input:dir\(rtl\)::before\s*\{[^}]*border-inline-start:\s*0;[^}]*border-inline-end:\s*2px solid", css);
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

    private static string Built(string file) =>
        File.ReadAllText(Path.Combine(SiteCssTests.RepoRoot(), "Kingshot-Utils", "wwwroot", "css", file)).Replace("\r\n", "\n");

    [Fact]
    public void The_inline_code_chip_stays_on_one_line_and_is_not_a_size_contained_card()
    {
        // .k-code is also the gift card (an li with container-type: inline-size); on the home page's inline chip that containment
        // squeezed KINGDOM2026 to one character per line. The card rule is scoped to li, the chip is nowrap.
        var gifts = Css("60-gifts.css");
        Assert.DoesNotMatch(@"(?<![\w.-])\.k-code\s*\{[^}]*container-type", gifts);
        Assert.Matches(@"li\.k-code\s*\{[^}]*container-type:\s*inline-size", gifts);
        Assert.Matches(@"span\.k-code,\s*code\.k-code\s*\{[^}]*white-space:\s*nowrap", Css("60-accounts.css"));

        var built = Built("app.css");
        Assert.Matches(@"li\.k-code\s*\{[^}]*container-type:\s*inline-size", built);
        Assert.Matches(@"span\.k-code,\s*code\.k-code\s*\{[^}]*white-space:\s*nowrap", built);
    }

    [Fact]
    public void A_fold_title_keeps_its_longest_word_whole_and_the_count_badge_yields()
    {
        var css = Css("42-tabs.css");
        Assert.Matches(@"\.k-fold-title\s*\{[^}]*min-inline-size:\s*min-content", css);
        Assert.DoesNotMatch(@"\.k-fold-title\s*\{[^}]*overflow-wrap:\s*anywhere", css);
        Assert.Matches(@"\.k-fold-count\s*\{[^}]*flex:\s*0 1 auto[^}]*text-overflow:\s*ellipsis", css);
        Assert.Matches(@"\.k-fold-title\s*\{[^}]*min-inline-size:\s*min-content", Built("app.css"));
    }

    [Fact]
    public void The_admin_language_select_has_room_for_its_label_on_a_phone()
    {
        var css = File.ReadAllText(
            Path.Combine(SiteCssTests.RepoRoot(), "Kingshot-Utils", "wwwroot", "css", "v2", "admin", "10-shell.css")
        );
        var m = System.Text.RegularExpressions.Regex.Match(css, @"\.k-adm-top \.k-lang-select\s*\{[^}]*max-inline-size:\s*([\d.]+)rem");
        Assert.True(m.Success);
        Assert.True(double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) >= 7, "'English' needs about 7rem");
    }
}

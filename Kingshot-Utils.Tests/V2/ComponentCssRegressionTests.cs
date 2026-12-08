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
        Assert.Matches(
            @"\[dir=""rtl""\] \.k-check-input::before\s*\{[^}]*border-inline-start:\s*0;[^}]*border-inline-end:\s*2px solid",
            css
        );
    }

    [Fact]
    public void Only_html_paints_the_ground_so_the_aurora_shows_through_the_body()
    {
        // The aurora is a fixed layer at z-index -1. With <html> painting the ground, an opaque body background paints over
        // that layer, and every visitor sees flat black with no glow or site mood (found in the 2026-12-06 critique).
        var reset = Css("03-reset.css");
        Assert.Matches(@"\bhtml\s*\{[^}]*background:\s*var\(--k-bg\)", reset);
        var body = Regex.Match(reset, @"\bbody\s*\{([^}]*)\}").Groups[1].Value;
        Assert.Matches(@"background:\s*transparent", body);
        Assert.Matches(@"\.k-aurora\s*\{[^}]*position:\s*fixed;[^}]*z-index:\s*-1", Css("05-aurora.css"));

        // No other v2 file may give body an opaque background again.
        var dir = Path.Combine(SiteCssTests.RepoRoot(), "Kingshot-Utils", "wwwroot", "css", "v2", "app");
        foreach (var file in Directory.GetFiles(dir, "*.css"))
        foreach (Match m in Regex.Matches(File.ReadAllText(file), @"(?<![\w.#-])body\s*\{([^}]*)\}"))
            Assert.DoesNotMatch(@"background(?:-color)?:(?!\s*(?:transparent|none)\b)", m.Groups[1].Value);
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
        // .k-giftcode is the gift card only (an li with container-type: inline-size); the inline chip is .k-code-chip (it used to share the
        // class, and that containment on the home page's chip squeezed KINGDOM2026 to one character per line. The card rule is scoped to li, the chip is nowrap.
        var gifts = Css("60-gifts.css");
        Assert.DoesNotMatch(@"(?<![\w.-])\.k-code\s*\{[^}]*container-type", gifts);
        Assert.Matches(@"li\.k-giftcode\s*\{[^}]*container-type:\s*inline-size", gifts);
        Assert.Matches(@"span\.k-code-chip,\s*code\.k-code-chip\s*\{[^}]*white-space:\s*nowrap", Css("60-accounts.css"));

        var built = Built("app.css");
        Assert.Matches(@"li\.k-giftcode\s*\{[^}]*container-type:\s*inline-size", built);
        Assert.Matches(@"span\.k-code-chip,\s*code\.k-code-chip\s*\{[^}]*white-space:\s*nowrap", built);
    }

    [Fact]
    public void A_fold_title_keeps_its_longest_word_whole_and_the_count_badge_wraps_below()
    {
        var css = Css("42-tabs.css");
        Assert.Matches(@"\.k-fold-title\s*\{[^}]*min-inline-size:\s*min-content", css);
        Assert.DoesNotMatch(@"\.k-fold-title\s*\{[^}]*overflow-wrap:\s*anywhere", css);
        // The head wraps, so the badge drops below the title on a phone: the fold's minimum width is its widest item, not their sum.
        Assert.Matches(@"\.k-fold-head\s*\{[^}]*flex-wrap:\s*wrap", css);
        Assert.Matches(@"\.k-fold-count\s*\{[^}]*flex:\s*0 1 auto[^}]*max-inline-size:\s*100%", css);
        Assert.DoesNotMatch(@"\.k-fold-count\s*\{[^}]*white-space:\s*nowrap", css);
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

    private static string Admin(string file) =>
        File.ReadAllText(Path.Combine(SiteCssTests.RepoRoot(), "Kingshot-Utils", "wwwroot", "css", "v2", "admin", file));

    [Fact]
    public void Admin_user_facts_stack_label_over_value_on_a_phone_and_emails_break_only_when_they_must()
    {
        var css = Admin("20-members.css");
        Assert.Matches(@"\.k-mem-facts dd\s*\{[^}]*overflow-wrap:\s*break-word", css);
        Assert.DoesNotMatch(@"\.k-mem-facts dd\s*\{[^}]*overflow-wrap:\s*anywhere", css);
        Assert.Matches(@"@media \(max-width: 40rem\)\s*\{\s*\.k-mem-facts\s*\{[^}]*grid-template-columns:\s*minmax\(0, 1fr\)", css);
    }

    [Fact]
    public void A_table_in_a_fold_fits_and_a_scrolling_table_shows_a_cue_and_a_stacked_caption_keeps_its_width()
    {
        Assert.Matches(@"\.k-fold-body \.k-table thead th\s*\{[^}]*white-space:\s*normal", Admin("40-gifts-events.css"));
        var table = Css("40-table.css");
        Assert.Matches(@"\.k-table-wrap\s*\{[^}]*local", table);
        // A visible caption keeps its width when stacked; a screen-reader-only caption (k-table-caption--sr) stays hidden.
        Assert.Matches(
            @"\.k-table--stack > \.k-table-caption:not\(\.k-table-caption--sr\)\s*\{[^}]*display:\s*block[^}]*inline-size:\s*100%",
            table
        );
    }

    [Fact]
    public void Segmented_option_badges_have_a_gap_to_their_label()
    {
        Assert.Matches(@"\.k-seg-text\s*\{[^}]*gap:\s*var\(--k-space-2\)", Css("21-forms.css"));
    }

    [Fact]
    public void The_player_hero_centres_the_stats_beside_the_pass_and_avatar_placeholders_are_tinted()
    {
        Assert.Matches(@"\.k-player-hero\s*\{[^}]*grid-template-columns:[^}]*align-items:\s*center", Css("60-players.css"));
        Assert.Matches(@"\.k-avatar\s*\{[^}]*background-color:\s*color-mix\(in srgb, var\(--k-accent\) 30%", Css("23-avatar.css"));
    }

    [Fact]
    public void Tab_bar_labels_stay_on_one_line_and_are_cut_with_an_ellipsis()
    {
        var css = Css("10-shell.css");
        var m = Regex.Match(css, @"\.k-tabbar \.k-tab-label\s*\{[^}]*\}");
        Assert.True(m.Success);
        // R8: a label in a small box breaks only between words; KvK stays Latin so none needs two lines (DC-2).
        Assert.Contains("white-space: nowrap", m.Value);
        Assert.Contains("text-overflow: ellipsis", m.Value);
        Assert.DoesNotContain("anywhere", m.Value);
    }

    [Fact]
    public void The_contrast_theme_has_no_glow_and_solid_visible_borders_and_muted_text_at_7_to_1()
    {
        var themes = Css("02-themes.css");
        var block = Regex.Match(themes, @"\[data-theme=""contrast""\]\s*\{[^}]*\}").Value;
        Assert.DoesNotContain("--k-line: rgba", block);
        Assert.Matches(@"--k-line:\s*#[0-9a-fA-F]{6};", block);
        Assert.Matches(@"--k-text-2:\s*#f[0-9a-f]f[0-9a-f]f[0-9a-f];", block);
        var tokens = Regex
            .Matches(block, @"--(k-[\w-]+):\s*(#[0-9a-fA-F]{6})")
            .ToDictionary(x => x.Groups[1].Value, x => x.Groups[2].Value);
        Assert.True(ContrastMath.Ratio(tokens["k-text-2"], tokens["k-surface"], tokens["k-bg"]) >= 7);
        Assert.True(ContrastMath.Ratio(tokens["k-line"], tokens["k-surface"], tokens["k-bg"]) >= 3);
        var aurora = Css("05-aurora.css");
        Assert.Matches(@"\[data-theme=""contrast""\] \.k-aurora\s*\{[^}]*display:\s*none", aurora);
        Assert.Matches(@"\[data-theme=""contrast""\] \.k-card--hero\s*\{[^}]*box-shadow:\s*none", aurora);
        Assert.Matches(@"\[data-theme=""contrast""\] \.k-pass::before\s*\{[^}]*display:\s*none", aurora);
        Assert.Matches(@"\[data-theme=""contrast""\] \.k-home-hero::before\s*\{[^}]*display:\s*none", Css("60-home.css"));
    }
}

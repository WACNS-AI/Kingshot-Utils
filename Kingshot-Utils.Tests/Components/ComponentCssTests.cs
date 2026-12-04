using System.Text.RegularExpressions;
using Kingshot_Utils.Tests.Features;

namespace Kingshot_Utils.Tests.Components;

/// <summary>
/// The shared component rules (<c>wwwroot/css/src/04-components.css</c> and the button, chip and panel rules in
/// <c>11-kc-components.css</c>): tokens only, logical properties, 44px targets, a visible focus ring, the Arabic joining rule,
/// the stacked table on phones, and the contrast of the control edge.
/// </summary>
public class ComponentCssTests
{
    private static string Components => SiteCssTests.Source("04-components.css");

    private static string Kc => SiteCssTests.Source("11-kc-components.css");

    private static string Rule(string css, string selector) =>
        Regex.Match(css, $@"(?:^|\}}|\n)\s*{Regex.Escape(selector)}\s*\{{([^}}]*)\}}").Groups[1].Value;

    [Fact]
    public void Components_source_is_listed_once_in_the_components_layer()
    {
        Assert.Single(SiteCssTests.SourceOrder(), f => f == "04-components.css");
        Assert.StartsWith("@layer components {", Components.TrimStart());
        Assert.Contains("@layer tokens, base, components, pages, overrides;", SiteCssTests.SiteCss);
    }

    [Fact]
    public void Components_use_tokens_only()
    {
        var withoutVars = Regex.Replace(Components, @"var\([^)]*\)", "");
        Assert.DoesNotMatch(@"#[0-9A-Fa-f]{3,8}\b|\brgba?\(|\bhsla?\(", withoutVars);
    }

    [Fact]
    public void Components_write_edges_in_logical_properties()
    {
        // Background positions have no logical form: the select's chevron is the one place with a :dir(rtl) twin.
        var css = Regex.Replace(Components, @"/\*.*?\*/", "", RegexOptions.Singleline);
        Assert.DoesNotMatch(@"\b(margin|padding|border)-(left|right|top|bottom)\b", css);
        Assert.DoesNotMatch(@"(?<![\w-])(left|right|top|bottom)\s*:", css);
        // A cell with its own dir attribute flips start/end, so the stacked-card value is aligned by the page's direction:
        // physical text-align is allowed only in rules scoped to html[dir="rtl"] or html[dir="ltr"].
        var unscoped = Regex.Replace(css, @"html\[dir=""(rtl|ltr)""\][^{]*\{[^}]*\}", "");
        Assert.DoesNotMatch(@"text-align:\s*(left|right)", unscoped);
        Assert.DoesNotMatch(@"(?<![\w-])(width|height)\s*:", css);
        Assert.Contains(".kc-select:dir(rtl)", css);
    }

    [Theory]
    [InlineData(".kc-input,\n.kc-select")]
    [InlineData(".kc-check")]
    [InlineData(".kc-check-label")]
    [InlineData(".kc-seg-text")]
    [InlineData(".kc-sort")]
    public void Controls_are_at_least_44_pixels_tall(string selector)
    {
        Assert.Matches(@"min-block-size:\s*44px\s*;", Rule(Components, selector));
    }

    [Fact]
    public void Small_button_is_drawn_smaller_but_keeps_a_44_pixel_target()
    {
        Assert.Matches(@"min-block-size:\s*36px", Rule(Kc, ".kc-btn--sm"));
        var reach = Rule(Kc, ".kc-btn--sm::before");
        Assert.Matches(@"inset-block:\s*-4px", reach);
        Assert.Contains("position: absolute", reach);
    }

    [Theory]
    [InlineData(".kc-input:focus-visible")]
    [InlineData(".kc-check-input:focus-visible")]
    [InlineData(".kc-seg-input:focus-visible + .kc-seg-text")]
    [InlineData(".kc-sort:focus-visible")]
    [InlineData(".kc-table-wrap:focus-visible")]
    public void Every_control_shows_a_gold_focus_ring(string selector)
    {
        Assert.Matches(@"(?:^|\n|,)\s*" + Regex.Escape(selector) + @"[\s,{]", Components);
        var block = Regex.Match(Components, Regex.Escape(selector) + @"[^{]*\{([^}]*)\}").Groups[1].Value;
        Assert.Matches(@"outline:\s*2px solid var\(--ks-focus\)", block);
    }

    [Theory]
    [InlineData(".btn:focus-visible")]
    public void Legacy_buttons_use_the_site_focus_ring(string selector)
    {
        var controls = SiteCssTests.Source("02-controls.css");
        var block = Regex.Match(controls, Regex.Escape(selector) + @"\s*\{([^}]*)\}").Groups[1].Value;
        Assert.Matches(@"outline:\s*2px solid var\(--ks-focus\)", block);
        Assert.Matches(@"outline-offset:\s*2px", block);
        Assert.DoesNotContain("--btn-focus-box-shadow", block); // not the framework's translucent ring
    }

    [Fact]
    public void Control_edge_holds_three_to_one_on_the_ground_and_both_panels()
    {
        var tokens = SiteCssTests.RootTokens(SiteCssTests.SiteCss);
        var mix = Regex.Match(tokens["--ks-line-input"], @"^color-mix\(in srgb, var\((--ks-[\w-]+)\) (\d+)%, var\((--ks-[\w-]+)\)\)$");
        Assert.True(mix.Success, "--ks-line-input is a mix of two tokens");
        var edge = MixSrgb(
            SiteCssTests.Hex(tokens, mix.Groups[1].Value),
            SiteCssTests.Hex(tokens, mix.Groups[3].Value),
            int.Parse(mix.Groups[2].Value) / 100.0
        );
        foreach (var ground in new[] { "--ks-bg", "--ks-panel", "--ks-panel-raised" })
        {
            var ratio = SiteCssTests.Contrast(edge, SiteCssTests.Hex(tokens, ground));
            Assert.True(ratio >= 3, $"control edge on {ground} is {ratio:F2}:1, below 3:1");
        }
        Assert.Contains("var(--ks-line-input)", Rule(Components, ".kc-input,\n.kc-select"));
        Assert.Contains("var(--ks-line-input)", Rule(Components, ".kc-check-input"));
    }

    [Fact]
    public void Disabled_text_stays_readable_on_the_raised_panel()
    {
        var tokens = SiteCssTests.RootTokens(SiteCssTests.SiteCss);
        Assert.True(
            SiteCssTests.Contrast(SiteCssTests.Hex(tokens, "--ks-text-mute"), SiteCssTests.Hex(tokens, "--ks-panel-raised")) >= 4.5
        );
        var disabled = Regex.Match(Kc, @"\.kc-btn:disabled,\s*\.kc-btn\[aria-disabled=""true""\]\s*\{([^}]*)\}").Groups[1].Value;
        Assert.Contains("color: var(--ks-text-mute)", disabled);
        Assert.Contains("background: var(--ks-panel-raised)", disabled);
        Assert.DoesNotContain("opacity", disabled);
    }

    [Fact]
    public void Gold_panel_takes_no_shadow()
    {
        Assert.DoesNotContain("box-shadow", Rule(Kc, ".kc-panel--gold"));
        Assert.DoesNotContain("box-shadow", Rule(Kc, ".kc-panel"));
    }

    [Fact]
    public void Table_numbers_end_align_in_tabular_figures_and_the_head_sticks()
    {
        var num = Rule(Components, ".kc-table .kc-num");
        Assert.Contains("text-align: end", num);
        Assert.Contains("font-variant-numeric: tabular-nums", num);
        var head = Rule(Components, ".kc-table thead th");
        Assert.Contains("position: sticky", head);
        Assert.Contains("inset-block-start: 0", head);
    }

    [Fact]
    public void Below_640_pixels_each_row_is_a_card_labelled_from_data_label()
    {
        var phone = Regex.Match(Components, @"@media \(max-width: 639\.98px\) \{(.*?)\n\}\n", RegexOptions.Singleline).Groups[1].Value;
        Assert.NotEmpty(phone);
        Assert.Contains("content: attr(data-label);", phone);
        Assert.Contains("float: inline-start;", phone);
        Assert.Matches(@"\.kc-table tbody tr,\s*\.kc-table tfoot tr\s*\{[^}]*border-radius", phone);
        // A sortable head stays, as a row of sort buttons; a head nobody can sort is kept for screen readers only.
        Assert.Contains(".kc-table[data-sortable] thead tr", phone);
        Assert.Contains(".kc-table:not([data-sortable]) thead", phone);
    }

    [Fact]
    public void Skeleton_sweeps_by_transform_and_mirrors_right_to_left()
    {
        var keyframes = Regex.Match(Components, @"@keyframes kc-shimmer\s*\{(.*?)\n\}", RegexOptions.Singleline).Groups[1].Value;
        Assert.Contains("transform", keyframes);
        Assert.DoesNotMatch(@"inset|background-position|inline-size", keyframes);
        Assert.Contains("--kc-sweep-dir: -1", Rule(Components, ".kc-skeleton-line:dir(rtl)"));
    }

    [Fact]
    public void Switch_knob_mirrors_right_to_left()
    {
        Assert.Contains("--kc-knob-dir: -1", Rule(Components, ".kc-check--switch .kc-check-input:dir(rtl)"));
        Assert.Contains("var(--kc-knob-dir)", Rule(Components, ".kc-check--switch .kc-check-input:checked::before"));
    }

    [Fact]
    public void Tracked_labels_drop_their_tracking_in_arabic()
    {
        Assert.Contains("letter-spacing: var(--ks-tracking-label)", Rule(Components, ".kc-page-eyebrow"));
        var arabic = Rule(Components, ":lang(ar) .kc-page-eyebrow");
        Assert.Contains("letter-spacing: 0", arabic);
        Assert.Contains("text-transform: none", arabic);
    }

    /// <summary><c>color-mix(in srgb, a share%, b)</c>: a straight per-channel blend of the gamma-encoded values.</summary>
    private static string MixSrgb(string a, string b, double share) =>
        "#"
        + string.Concat(
            new[] { 1, 3, 5 }.Select(o =>
                (
                    (int)Math.Round(share * Convert.ToInt32(a.Substring(o, 2), 16) + (1 - share) * Convert.ToInt32(b.Substring(o, 2), 16))
                ).ToString("X2")
            )
        );
}

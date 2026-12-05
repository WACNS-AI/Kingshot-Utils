using System.Text.RegularExpressions;
using Kingshot_Utils.Tests.Features;

namespace Kingshot_Utils.Tests.Components;

/// <summary>
/// The shared component rules (<c>wwwroot/css/v2/app/20-*</c> to <c>44-*</c>, built into app.css): tokens only, logical properties,
/// 44px targets, a visible focus ring, the Arabic joining rule, the stacked table on phones, and the mirrored switch and select.
/// </summary>
public class ComponentCssTests
{
    private static IEnumerable<string> ComponentFiles() =>
        SiteCssTests.SourceOrder().Where(f => string.CompareOrdinal(f, "20-") >= 0 && string.CompareOrdinal(f, "45-") < 0);

    private static string Components => string.Join("\n", ComponentFiles().Select(SiteCssTests.Source));

    private static string Rule(string css, string selector) =>
        Regex.Match(css, $@"(?:^|\}}|\n)\s*{Regex.Escape(selector)}\s*\{{([^}}]*)\}}").Groups[1].Value;

    [Fact]
    public void Component_sources_exist_and_sit_in_the_components_layer()
    {
        Assert.NotEmpty(ComponentFiles());
        foreach (var file in ComponentFiles())
            Assert.Contains("@layer k-components {", SiteCssTests.Source(file));
        Assert.Contains("@layer", SiteCssTests.Source("00-layers.css"));
        Assert.Contains("k-components", SiteCssTests.Source("00-layers.css"));
    }

    [Fact]
    public void Components_use_tokens_only()
    {
        var css = Regex.Replace(Components, @"/\*.*?\*/", "", RegexOptions.Singleline);
        var withoutVars = Regex.Replace(css, @"var\([^)]*\)", "");
        // A mix of two tokens may name a keyword colour (transparent), never a literal.
        Assert.DoesNotMatch(@"#[0-9A-Fa-f]{3,8}\b|\brgba?\(|\bhsla?\(|\boklch\(", withoutVars);
    }

    [Fact]
    public void Components_write_edges_in_logical_properties()
    {
        var css = Regex.Replace(Components, @"/\*.*?\*/", "", RegexOptions.Singleline);
        Assert.DoesNotMatch(@"\b(margin|padding|border)-(left|right|top|bottom)\b", css);
        Assert.DoesNotMatch(@"(?<![\w-])(left|right|top|bottom)\s*:", css);
        Assert.DoesNotMatch(@"text-align:\s*(left|right)", css);
        // The select's chevron has no logical form: it has a :dir(rtl) twin.
        Assert.Contains(".k-select:dir(rtl)", css);
    }

    [Theory]
    [InlineData("20-buttons.css", ".k-btn")]
    [InlineData("21-forms.css", ".k-input,\n  .k-select")]
    [InlineData("41-pager.css", ".k-pager-link")]
    [InlineData("22-chips.css", "a.k-chip")]
    public void Controls_are_at_least_44_pixels_tall(string file, string selector)
    {
        var css = SiteCssTests.Source(file);
        var rule = Rule(css, selector);
        if (rule.Length == 0)
            rule = Regex.Match(css, Regex.Escape(selector.Split(',')[0].Trim()) + @"[^{]*\{([^}]*)\}").Groups[1].Value;
        Assert.Matches(@"min-block-size:\s*var\(--k-tap\)\s*;", rule);
    }

    [Theory]
    [InlineData("20-buttons.css", ".k-btn:focus-visible")]
    [InlineData("40-table.css", ".k-sort:focus-visible")]
    [InlineData("41-pager.css", ".k-pager-link:focus-visible")]
    public void Every_control_shows_a_focus_ring(string file, string selector)
    {
        var css = SiteCssTests.Source(file);
        var block = Regex.Match(css, Regex.Escape(selector) + @"[^{]*\{([^}]*)\}").Groups[1].Value;
        Assert.Matches(@"outline:\s*var\(--k-focus-width\) solid var\(--k-focus\)", block);
    }

    [Fact]
    public void Field_edges_use_the_three_to_one_line()
    {
        var forms = SiteCssTests.Source("21-forms.css");
        Assert.Contains("var(--k-line-strong)", Regex.Match(forms, @"\.k-input,\s*\.k-select\s*\{([^}]*)\}").Groups[1].Value);
    }

    [Fact]
    public void A_disabled_button_looks_off_and_does_not_react()
    {
        var css = SiteCssTests.Source("20-buttons.css");
        var disabled = Regex.Match(css, @"\.k-btn:disabled,\s*\.k-btn\[aria-disabled=""true""\]\s*\{([^}]*)\}").Groups[1].Value;
        Assert.Contains("cursor: not-allowed", disabled);
        Assert.Contains("box-shadow: none", disabled);
        Assert.Matches(@"\}\s*\.k-btn\[aria-disabled=""true""\]\s*\{[^}]*pointer-events: none", css);
        // Forced colours drop opacity and name the disabled colour instead.
        Assert.Contains("GrayText", css);
    }

    [Fact]
    public void Table_numbers_end_align_and_the_sticky_head_sticks()
    {
        var css = SiteCssTests.Source("40-table.css");
        Assert.Contains("text-align: end", Rule(css, ".k-table :is(th, td).k-num"));
        var head = Rule(css, ".k-table--sticky thead th");
        Assert.Contains("position: sticky", head);
        Assert.Contains("inset-block-start", head);
    }

    [Fact]
    public void Below_640_pixels_each_row_is_a_card_labelled_from_data_label()
    {
        var css = SiteCssTests.Source("40-table.css");
        var phone = Regex.Match(css, @"@media \(max-width: 639\.98px\) \{(.*?)\n  \}\n", RegexOptions.Singleline).Groups[1].Value;
        Assert.NotEmpty(phone);
        Assert.Contains("content: attr(data-label);", phone);
        // The head stays as a row of sort buttons; a column nobody can sort is hidden from the bar (its cells carry the label).
        Assert.Contains(".k-table--stack thead th:not([aria-sort])", phone);
    }

    [Fact]
    public void Skeleton_motion_stops_under_reduced_motion_and_survives_forced_colours()
    {
        var css = SiteCssTests.Source("35-skeleton.css");
        var reduced = Regex
            .Match(css, @"@media \(prefers-reduced-motion: reduce\) \{(.*?)\n  \}\n", RegexOptions.Singleline)
            .Groups[1]
            .Value;
        Assert.Contains("animation: none", reduced);
        Assert.Contains("@media (forced-colors: active)", css);
    }

    [Fact]
    public void Switch_knob_mirrors_right_to_left()
    {
        var css = SiteCssTests.Source("21-forms.css");
        Assert.Contains(".k-switch .k-check-input:dir(rtl)::before", css);
        Assert.Contains(".k-switch .k-check-input:dir(rtl):checked::before", css);
    }

    [Fact]
    public void Tracked_labels_drop_their_tracking_in_arabic()
    {
        var css = SiteCssTests.Source("40-table.css");
        Assert.Matches(@"letter-spacing:\s*0\.\d+em", Rule(css, ".k-table thead th"));
        var arabic = Rule(css, ":lang(ar) .k-table thead th");
        Assert.Contains("letter-spacing: 0", arabic);
        Assert.Contains("text-transform: none", arabic);
    }

    [Fact]
    public void A_card_is_a_solid_surface_with_the_token_shadow()
    {
        var card = Rule(SiteCssTests.Source("30-cards.css"), ".k-card");
        Assert.Contains("background: var(--k-surface)", card);
        Assert.Contains("box-shadow: var(--k-shadow-1)", card);
    }
}

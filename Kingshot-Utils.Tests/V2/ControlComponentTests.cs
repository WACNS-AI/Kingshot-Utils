using System.Text.Encodings.Web;
using System.Text.RegularExpressions;
using Kingshot_Utils.TagHelpers;
using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Razor.TagHelpers;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Localization;

namespace Kingshot_Utils.Tests.V2;

/// <summary>
/// The v2 control components (k-button, k-field, k-check, k-segmented): the markup each tag helper writes, run directly with no
/// site, and the stylesheet rules that make every control reachable by thumb and keyboard.
/// </summary>
public class ControlComponentTests
{
    private static string CssDir => Path.Combine(Features.SiteCssTests.RepoRoot(), "Kingshot-Utils", "wwwroot", "css", "v2", "app");

    private static string ReadCss(string file) =>
        Regex.Replace(File.ReadAllText(Path.Combine(CssDir, file)).Replace("\r\n", "\n"), @"/\*.*?\*/", "", RegexOptions.Singleline);

    private static string AllControlCss() => string.Concat(new[] { "20-buttons.css", "21-forms.css", "22-chips.css", "23-avatar.css" }.Select(ReadCss));

    /// <summary>The declarations of the rule whose selector list contains exactly <paramref name="selector"/> (rule bodies hold no nested braces).</summary>
    private static string Rule(string css, string selector)
    {
        foreach (Match m in Regex.Matches(css, @"([^{}]+)\{([^{}]*)\}"))
        {
            var selectors = m.Groups[1].Value.Split(',').Select(s => Regex.Replace(s.Trim(), @"\s+", " "));
            if (selectors.Contains(selector))
                return m.Groups[2].Value;
        }
        throw new Xunit.Sdk.XunitException("no rule for " + selector);
    }

    /// <summary>The declarations of every rule whose selector list contains exactly <paramref name="selector"/>, joined.</summary>
    private static string Rules(string css, string selector)
    {
        return string.Concat(
            Regex.Matches(css, @"([^{}]+)\{([^{}]*)\}")
                .Where(m => m.Groups[1].Value.Split(',').Select(x => Regex.Replace(x.Trim(), @"\s+", " ")).Contains(selector))
                .Select(m => m.Groups[2].Value)
        );
    }

    // ---- k-button ----

    [Fact]
    public void Button_defaults_to_type_button()
    {
        var output = Output("k-button", new TagHelperAttributeList(), "Save");
        output.Content.SetHtmlContent("Save");
        new KButtonTagHelper().Process(Context(), output);
        var html = Html(output);

        Assert.StartsWith("<button", html);
        Assert.Contains("type=\"button\"", html); // a button in a form must not submit by accident
        Assert.Contains("class=\"k-btn k-btn--filled\"", html);
        Assert.Contains(">Save</button>", html);
    }

    [Fact]
    public void Link_button_keeps_target_and_rel()
    {
        var output = Output("k-button", new TagHelperAttributeList { { "target", "_blank" }, { "rel", "noopener noreferrer" } }, "Open");
        new KButtonTagHelper { Href = "/img/a.png" }.Process(Context(), output);
        var html = Html(output);

        Assert.StartsWith("<a", html);
        Assert.Contains("target=\"_blank\"", html);
        Assert.Contains("rel=\"noopener noreferrer\"", html);
    }

    [Fact]
    public void Button_keeps_a_type_the_page_gives_it()
    {
        var output = Output("k-button", new TagHelperAttributeList { { "type", "submit" }, { "data-x", "1" } }, "Go");
        new KButtonTagHelper { Kind = "glass", Size = "sm" }.Process(Context(), output);
        var html = Html(output);

        Assert.Contains("type=\"submit\"", html);
        Assert.DoesNotContain("type=\"button\"", html);
        Assert.Contains("data-x=\"1\"", html);
        Assert.Contains("class=\"k-btn k-btn--glass k-btn--sm\"", html);
    }

    [Fact]
    public void Button_with_href_is_a_link()
    {
        var output = Output("k-button", new TagHelperAttributeList(), "Open");
        output.Content.SetHtmlContent("Open");
        new KButtonTagHelper { Kind = "plain", Href = "/players" }.Process(Context(), output);
        var html = Html(output);

        Assert.StartsWith("<a", html);
        Assert.Contains("href=\"/players\"", html);
        Assert.DoesNotContain("type=", html);
        Assert.Contains("class=\"k-btn k-btn--plain\"", html);
        Assert.EndsWith(">Open</a>", html);
    }

    [Fact]
    public void Disabled_button_and_link()
    {
        var button = Output("k-button", new TagHelperAttributeList(), "Save");
        new KButtonTagHelper { Disabled = true }.Process(Context(), button);
        Assert.Contains("disabled=\"disabled\"", Html(button));

        var link = Output("k-button", new TagHelperAttributeList(), "Open");
        new KButtonTagHelper { Href = "/x", Disabled = true }.Process(Context(), link);
        var html = Html(link);
        Assert.DoesNotContain("href", html); // a link has no disabled state: it loses its target instead
        Assert.Contains("aria-disabled=\"true\"", html);
        Assert.Contains("role=\"link\"", html);
    }

    [Fact]
    public void Button_href_expands_app_relative_paths()
    {
        var plain = Output("k-button", new TagHelperAttributeList(), "Privacy");
        new KButtonTagHelper { Href = "~/privacy", ViewContext = ViewContextWith() }.Process(Context(), plain);
        Assert.Contains("href=\"/privacy\"", Html(plain));

        var viewContext = ViewContextWith();
        viewContext.HttpContext.Request.PathBase = "/app";
        var based = Output("k-button", new TagHelperAttributeList(), "Privacy");
        new KButtonTagHelper { Href = "~/privacy", ViewContext = viewContext }.Process(Context(), based);
        Assert.Contains("href=\"/app/privacy\"", Html(based));

        var absolute = Output("k-button", new TagHelperAttributeList(), "Players");
        new KButtonTagHelper { Href = "/players", ViewContext = viewContext }.Process(Context(), absolute);
        Assert.Contains("href=\"/players\"", Html(absolute));
    }

    [Theory]
    [InlineData("outline", "md")]
    [InlineData("filled", "lg")]
    public void Unknown_button_kind_or_size_throws(string kind, string size)
    {
        Assert.Throws<InvalidOperationException>(() =>
            new KButtonTagHelper { Kind = kind, Size = size }.Process(Context(), Output("k-button", new TagHelperAttributeList()))
        );
    }

    // ---- k-field ----

    [Fact]
    public async Task Field_wires_hint_and_error_with_aria_describedby()
    {
        var html = await RenderFieldAsync(
            new KFieldTagHelper(new KeyLocalizer()) { Label = "Kingdom", Hint = "1 to 9999.", Error = "Enter a whole number." },
            "input",
            new TagHelperAttributeList { { "id", "kid" }, { "name", "Kid" }, { "type", "number" }, new TagHelperAttribute("required") }
        );

        Assert.StartsWith("<div class=\"k-field is-invalid\">", html);
        Assert.Contains("<label class=\"k-field-label\" for=\"kid\"><span class=\"k-field-name\">Kingdom</span>", html);
        Assert.Contains("class=\"k-input\"", html);
        Assert.Contains("aria-invalid=\"true\"", html);
        Assert.Contains("aria-describedby=\"kid-error kid-hint\"", html);
        Assert.Contains("<p class=\"k-field-error\" id=\"kid-error\">Enter a whole number.</p>", html);
        Assert.Contains("<p class=\"k-field-hint\" id=\"kid-hint\">1 to 9999.</p>", html);
        Assert.True(html.IndexOf("kid-error\">", StringComparison.Ordinal) < html.IndexOf("kid-hint\">", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Field_without_an_error_is_valid_and_a_select_gets_the_select_class()
    {
        var html = await RenderFieldAsync(
            new KFieldTagHelper(new KeyLocalizer()) { Label = "Zone", Hint = "Shown on the clock." },
            "select",
            new TagHelperAttributeList { { "name", "Zone" }, { "aria-describedby", "other" } }
        );

        Assert.StartsWith("<div class=\"k-field\">", html);
        Assert.DoesNotContain("aria-invalid", html);
        Assert.Contains("class=\"k-select\"", html);
        Assert.Contains("for=\"f-Zone\"", html);
        Assert.Contains("aria-describedby=\"other f-Zone-hint\"", html);
    }

    [Fact]
    public async Task Field_shows_the_model_state_error_for_its_control()
    {
        var html = await RenderFieldAsync(
            new KFieldTagHelper(new KeyLocalizer()) { Label = "Reserve" },
            "input",
            new TagHelperAttributeList { { "id", "res" }, { "name", "Reserve" } },
            ViewContextWith(("Reserve", "The reserve must be a whole number."))
        );
        Assert.Contains("aria-describedby=\"res-error\"", html);
        Assert.Contains("<p class=\"k-field-error\" id=\"res-error\">The reserve must be a whole number.</p>", html);
    }

    [Fact]
    public async Task Two_k_fields_with_one_name_on_one_page_never_share_an_id()
    {
        var viewContext = ViewContextWith();
        var attributes = () => new TagHelperAttributeList { { "name", "Note" } };
        var first = await RenderFieldAsync(new KFieldTagHelper(new KeyLocalizer()) { Label = "Note" }, "input", attributes(), viewContext);
        var second = await RenderFieldAsync(new KFieldTagHelper(new KeyLocalizer()) { Label = "Note" }, "input", attributes(), viewContext);
        Assert.Contains("id=\"f-Note\"", first);
        Assert.Contains("id=\"f-Note-2\"", second);
    }

    [Fact]
    public async Task Given_ids_are_kept_as_written()
    {
        var html = await RenderFieldAsync(
            new KFieldTagHelper(new KeyLocalizer()) { Label = "Note" },
            "input",
            new TagHelperAttributeList { { "id", "note" }, { "name", "Note" } },
            ViewContextWith()
        );
        Assert.Contains("for=\"note\"", html);
        Assert.Contains("id=\"note\"", html);
    }

    [Fact]
    public async Task A_model_state_entry_without_a_message_leaves_the_field_valid()
    {
        var html = await RenderFieldAsync(
            new KFieldTagHelper(new KeyLocalizer()) { Label = "Reserve" },
            "input",
            new TagHelperAttributeList { { "id", "res" }, { "name", "Reserve" } },
            ViewContextWith(("Reserve", ""))
        );
        Assert.StartsWith("<div class=\"k-field\">", html);
        Assert.DoesNotContain("aria-invalid", html);
        Assert.DoesNotContain("k-field-error", html);
    }

    [Fact]
    public async Task Field_throws_without_a_control()
    {
        var field = new KFieldTagHelper(new KeyLocalizer()) { Label = "Empty" };
        var context = new TagHelperContext(new TagHelperAttributeList(), new Dictionary<object, object>(), "f");
        var output = new TagHelperOutput("k-field", new TagHelperAttributeList(), (_, _) => Task.FromResult<TagHelperContent>(new DefaultTagHelperContent()));
        await Assert.ThrowsAsync<InvalidOperationException>(() => field.ProcessAsync(context, output));
    }

    [Fact]
    public void Check_without_a_hint_has_no_describedby_and_can_be_disabled()
    {
        var output = Output("k-check", new TagHelperAttributeList());
        new KCheckTagHelper { Id = "utc", Name = "zone", Value = "utc", Label = "UTC", Disabled = true }.Process(Context(), output);
        var html = Html(output);
        Assert.Contains("type=\"checkbox\"", html);
        Assert.Contains("disabled=\"disabled\"", html);
        Assert.DoesNotContain("aria-describedby", html);
    }

    [Fact]
    public async Task Required_mark_uses_the_k_resource_key()
    {
        var html = await RenderFieldAsync(
            new KFieldTagHelper(new KeyLocalizer()) { Label = "Name" },
            "input",
            new TagHelperAttributeList { { "name", "Name" }, new TagHelperAttribute("required") }
        );
        Assert.Contains("<span aria-hidden=\"true\" class=\"k-field-req\">K.Field.Required</span>", html);
    }

    // ---- k-check ----

    [Fact]
    public void Switch_is_a_checkbox_with_the_switch_role_and_its_hint_described()
    {
        var output = Output("k-check", new TagHelperAttributeList { { "data-x", "1" } });
        new KCheckTagHelper { Type = "switch", Id = "pub", Name = "Public", Value = "true", Label = "Public roster", Hint = "Anyone with the link.", Checked = true }
            .Process(Context(), output);
        var html = Html(output);

        Assert.StartsWith("<div class=\"k-check k-switch\">", html);
        Assert.Contains("type=\"checkbox\"", html);
        Assert.Contains("role=\"switch\"", html);
        Assert.Contains("checked=\"checked\"", html);
        Assert.Contains("data-x=\"1\"", html);
        Assert.Contains("aria-describedby=\"pub-hint\"", html);
        Assert.Contains("<label class=\"k-check-label\" for=\"pub\">Public roster</label>", html);
    }

    [Fact]
    public void Checkbox_with_an_error_is_invalid_and_an_unknown_type_throws()
    {
        var output = Output("k-check", new TagHelperAttributeList());
        new KCheckTagHelper { Id = "rules", Label = "I agree", Error = "Tick this box." }.Process(Context(), output);
        var html = Html(output);
        Assert.StartsWith("<div class=\"k-check\">", html);
        Assert.Contains("aria-invalid=\"true\"", html);
        Assert.Contains("aria-describedby=\"rules-error\"", html);

        Assert.Throws<InvalidOperationException>(() =>
            new KCheckTagHelper { Type = "toggle", Id = "t" }.Process(Context(), Output("k-check", new TagHelperAttributeList()))
        );
    }

    // ---- k-segmented ----

    [Fact]
    public async Task Segmented_is_a_radiogroup()
    {
        var items = new Dictionary<object, object>();
        var parentContext = new TagHelperContext("k-segmented", new TagHelperAttributeList(), items, "seg");
        var parent = new KSegmentedTagHelper { Name = "range", Label = "Range" };
        var parentOutput = new TagHelperOutput(
            "k-segmented",
            new TagHelperAttributeList(),
            (_, _) =>
            {
                var content = new DefaultTagHelperContent();
                foreach (var (value, text, isChecked) in new[] { ("7", "7 days", false), ("30", "30 days", true) })
                {
                    var childContext = new TagHelperContext("k-option", new TagHelperAttributeList(), new Dictionary<object, object>(items), value);
                    var childOutput = Output("k-option", new TagHelperAttributeList(), text);
                    new KSegmentedOptionTagHelper { Value = value, Checked = isChecked }.ProcessAsync(childContext, childOutput).GetAwaiter().GetResult();
                    content.AppendHtml(Html(childOutput));
                }
                return Task.FromResult<TagHelperContent>(content);
            }
        );
        await parent.ProcessAsync(parentContext, parentOutput);
        var html = Html(parentOutput);

        Assert.StartsWith("<div role=\"radiogroup\" aria-label=\"Range\" class=\"k-seg\">", html);
        Assert.Equal(2, Regex.Matches(html, "type=\"radio\"").Count);
        Assert.Equal(2, Regex.Matches(html, "name=\"range\"").Count);
        Assert.Contains("<label class=\"k-seg-opt\"><input checked=\"checked\" class=\"k-seg-input\" name=\"range\" type=\"radio\" value=\"30\" /><span class=\"k-seg-text\">30 days</span></label>", html);
        Assert.Contains("value=\"7\" /><span class=\"k-seg-text\">7 days</span>", html);
    }

    [Fact]
    public async Task Segmented_without_a_name_or_label_throws()
    {
        var context = new TagHelperContext("k-segmented", new TagHelperAttributeList(), new Dictionary<object, object>(), "s");
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new KSegmentedTagHelper { Label = "Range" }.ProcessAsync(context, Output("k-segmented", new TagHelperAttributeList()))
        );
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new KSegmentedTagHelper { Name = "range" }.ProcessAsync(context, Output("k-segmented", new TagHelperAttributeList()))
        );
    }

    // ---- stylesheet ----

    [Theory]
    [InlineData("20-buttons.css", ".k-btn")]
    [InlineData("21-forms.css", ".k-input")]
    [InlineData("21-forms.css", ".k-select")]
    [InlineData("21-forms.css", ".k-check")]
    [InlineData("21-forms.css", ".k-check-label")]
    [InlineData("21-forms.css", ".k-seg-opt")]
    public void Every_control_is_at_least_44px(string file, string selector)
    {
        Assert.Matches(@"min-block-size:\s*var\(--k-tap\)", Rule(ReadCss(file), selector));
    }

    [Fact]
    public void The_tap_token_is_44px_and_the_small_button_never_shrinks_below_it()
    {
        Assert.Matches(@"--k-tap:\s*2\.75rem", ReadCss("01-primitives.css")); // 2.75rem is 44px at the default size
        var small = Rule(ReadCss("20-buttons.css"), ".k-btn--sm");
        Assert.DoesNotContain("block-size", small);
    }

    [Fact]
    public void Focus_ring_uses_the_focus_token()
    {
        var css = AllControlCss();
        var rings = Regex.Matches(css, @"([^{}]*:focus-visible[^{}]*)\{([^{}]*)\}").ToList();
        Assert.True(rings.Count >= 5, "buttons, inputs, selects, checks and segmented options each need a focus ring");
        foreach (var ring in rings)
        {
            var body = ring.Groups[2].Value.Trim();
            if (body == "outline-color: Highlight;") // forced-colors: the system colour replaces the token, the token's width stays
                continue;
            Assert.Contains("var(--k-focus)", body);
            Assert.Contains("var(--k-focus-width)", body);
        }
        Assert.DoesNotMatch(@"outline:\s*(none|0)\b", css);
        Assert.Contains(".k-btn:focus-visible", css);
        Assert.Contains(".k-seg-input:focus-visible", css);
    }

    [Theory]
    [InlineData("20-buttons.css", ".k-btn--glass")]
    [InlineData("21-forms.css", ".k-input")]
    [InlineData("21-forms.css", ".k-select")]
    [InlineData("21-forms.css", ".k-check-input")]
    [InlineData("21-forms.css", ".k-seg")]
    [InlineData("22-chips.css", "a.k-chip")]
    [InlineData("22-chips.css", "button.k-chip")]
    public void Interactive_control_edges_use_the_strong_line(string file, string selector)
    {
        Assert.Matches(@"border(-color)?:[^;]*var\(--k-line-strong\)", Rules(ReadCss(file), selector));
    }

    [Fact]
    public void Filled_buttons_are_edged_by_their_accent_fill_and_forced_colors_keep_selection_visible()
    {
        Assert.Matches(@"background-image:[^;]*var\(--k-accent\)", Rule(ReadCss("20-buttons.css"), ".k-btn--filled"));
        var forms = ReadCss("21-forms.css");
        Assert.Contains("@media (forced-colors: active)", forms);
        Assert.Contains("Highlight", Rule(forms.Substring(forms.IndexOf("forced-colors", StringComparison.Ordinal)), ".k-seg-input:checked + .k-seg-text"));
        Assert.Contains("@media (forced-colors: active)", ReadCss("20-buttons.css"));
    }

    [Fact]
    public void Disabled_state_styled()
    {
        var css = AllControlCss();
        foreach (var selector in new[] { ".k-btn:disabled", ".k-btn[aria-disabled=\"true\"]", ".k-input:disabled", ".k-select:disabled", ".k-check-input:disabled", ".k-seg-input:disabled" })
            Assert.Contains(selector, css);
        Assert.Matches(@"\.k-btn:disabled[^{]*\{[^}]*cursor:\s*not-allowed", css);
    }

    [Fact]
    public void Backdrop_blur_always_has_a_supports_fallback()
    {
        var css = AllControlCss();
        foreach (Match m in Regex.Matches(css, "backdrop-filter"))
        {
            var before = css[..m.Index];
            var supports = before.LastIndexOf("@supports", StringComparison.Ordinal);
            Assert.True(supports >= 0 && !before[supports..].Contains("\n}\n}"), "backdrop-filter outside @supports");
        }
    }

    [Fact]
    public void Component_rules_live_in_the_components_layer_and_use_the_k_prefix()
    {
        foreach (var file in new[] { "20-buttons.css", "21-forms.css", "22-chips.css", "23-avatar.css" })
        {
            var css = ReadCss(file).TrimStart();
            Assert.StartsWith("@layer k-components {", css);
            Assert.DoesNotMatch(@"\.kc-|--ks-", css);
        }
    }

    [Theory]
    [InlineData("k-num", "k-num k-input")]
    [InlineData("k-input", "k-input")]
    [InlineData("k-input k-num", "k-input k-num")]
    public async Task Only_the_component_class_stops_the_helper_adding_it(string given, string expected)
    {
        var html = await RenderFieldAsync(
            new KFieldTagHelper(new KeyLocalizer()) { Label = "Kingdom" },
            "input",
            new TagHelperAttributeList { { "id", "kid" }, { "name", "Kid" }, { "class", given } },
            ViewContextWith()
        );
        Assert.Contains($"class=\"{expected}\"", html);
    }

    [Fact]
    public async Task A_select_with_a_utility_class_still_gets_k_select()
    {
        var html = await RenderFieldAsync(
            new KFieldTagHelper(new KeyLocalizer()) { Label = "Zone" },
            "select",
            new TagHelperAttributeList { { "id", "zone" }, { "name", "Zone" }, { "class", "k-wide" } },
            ViewContextWith()
        );
        Assert.Contains("class=\"k-wide k-select\"", html);
    }

    // ---- helpers ----

    private static async Task<string> RenderFieldAsync(
        KFieldTagHelper field,
        string controlTag,
        TagHelperAttributeList controlAttributes,
        ViewContext? viewContext = null
    )
    {
        var items = new Dictionary<object, object>();
        var fieldContext = new TagHelperContext("k-field", new TagHelperAttributeList(), items, "field");
        var fieldOutput = new TagHelperOutput(
            "k-field",
            new TagHelperAttributeList(),
            (_, _) =>
            {
                var controlContext = new TagHelperContext(controlTag, controlAttributes, new Dictionary<object, object>(items), "control");
                var controlOutput = new TagHelperOutput(
                    controlTag,
                    controlAttributes,
                    (_, _) => Task.FromResult<TagHelperContent>(new DefaultTagHelperContent())
                )
                {
                    TagMode = TagMode.SelfClosing,
                };
                new KFieldControlTagHelper { ViewContext = viewContext ?? ViewContextWith() }.Process(controlContext, controlOutput);
                var content = new DefaultTagHelperContent();
                content.SetHtmlContent(Html(controlOutput));
                return Task.FromResult<TagHelperContent>(content);
            }
        );
        await field.ProcessAsync(fieldContext, fieldOutput);
        return Html(fieldOutput);
    }

    private static ViewContext ViewContextWith(params (string Key, string Message)[] errors)
    {
        var modelState = new ModelStateDictionary();
        foreach (var (key, message) in errors)
            modelState.AddModelError(key, message);
        var actionContext = new ActionContext(new DefaultHttpContext(), new RouteData(), new ActionDescriptor(), modelState);
        return new ViewContext
        {
            HttpContext = actionContext.HttpContext,
            RouteData = actionContext.RouteData,
            ActionDescriptor = actionContext.ActionDescriptor,
            ViewData = new ViewDataDictionary(new EmptyModelMetadataProvider(), modelState),
        };
    }

    private static TagHelperContext Context() => new(new TagHelperAttributeList(), new Dictionary<object, object>(), "id");

    private static TagHelperOutput Output(string tag, TagHelperAttributeList attributes, string childHtml = "") =>
        new(
            tag,
            attributes,
            (_, _) =>
            {
                var content = new DefaultTagHelperContent();
                content.SetHtmlContent(childHtml);
                return Task.FromResult<TagHelperContent>(content);
            }
        );

    private static string Html(IHtmlContent content)
    {
        using var writer = new StringWriter();
        content.WriteTo(writer, HtmlEncoder.Default);
        return writer.ToString();
    }

    private sealed class KeyLocalizer : IStringLocalizer<SharedResource>
    {
        public LocalizedString this[string name] => new(name, name);

        public LocalizedString this[string name, params object[] arguments] => new(name, name);

        public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) => [];
    }
}

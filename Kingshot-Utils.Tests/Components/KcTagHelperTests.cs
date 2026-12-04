using System.Text.Encodings.Web;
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

namespace Kingshot_Utils.Tests.Components;

/// <summary>
/// The component tag helpers, run directly (no site, no database): the markup each writes and how the field wires its control
/// to its hint and error, including an error that comes from model state.
/// </summary>
public class KcTagHelperTests
{
    [Fact]
    public async Task Field_names_its_hint_and_error_and_marks_the_control_invalid()
    {
        var html = await RenderFieldAsync(
            new KcFieldTagHelper(new KeyLocalizer())
            {
                Label = "Kingdom",
                Hint = "1 to 9999.",
                Error = "Enter a whole number.",
            },
            "input",
            new TagHelperAttributeList
            {
                { "id", "kid" },
                { "name", "Kid" },
                { "type", "number" },
                new TagHelperAttribute("required"),
            }
        );

        Assert.StartsWith("<div class=\"kc-field is-invalid\">", html);
        Assert.Contains("<label class=\"kc-field-label\" for=\"kid\"><span class=\"kc-field-name\">Kingdom</span>", html);
        Assert.Contains("<span aria-hidden=\"true\" class=\"kc-field-req\">Kc.Field.Required</span>", html);
        Assert.Contains("aria-invalid=\"true\"", html);
        Assert.Contains("aria-describedby=\"kid-error kid-hint\"", html);
        Assert.Contains("class=\"kc-input\"", html);
        Assert.Contains("<p class=\"kc-field-error\" id=\"kid-error\">Enter a whole number.</p>", html);
        Assert.Contains("<p class=\"kc-field-hint\" id=\"kid-hint\">1 to 9999.</p>", html);
        // The error comes before the hint, as the describedby order reads them.
        Assert.True(html.IndexOf("kid-error\">", StringComparison.Ordinal) < html.IndexOf("kid-hint\">", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Field_without_an_error_is_not_invalid_and_keeps_an_existing_describedby()
    {
        var html = await RenderFieldAsync(
            new KcFieldTagHelper(new KeyLocalizer()) { Label = "Name", Hint = "As in the game." },
            "input",
            new TagHelperAttributeList { { "name", "Name" }, { "aria-describedby", "other" } }
        );

        Assert.StartsWith("<div class=\"kc-field\">", html);
        Assert.DoesNotContain("aria-invalid", html);
        Assert.DoesNotContain("kc-field-error", html);
        Assert.DoesNotContain("kc-field-req", html);
        // No id: one is made from the name, and the label points at it.
        Assert.Contains("for=\"f-Name\"", html);
        Assert.Contains("id=\"f-Name\"", html);
        Assert.Contains("aria-describedby=\"other f-Name-hint\"", html);
    }

    [Fact]
    public async Task Field_shows_the_model_state_error_for_its_control()
    {
        var viewContext = ViewContextWith(("Reserve", "The reserve must be a whole number."));
        var html = await RenderFieldAsync(
            new KcFieldTagHelper(new KeyLocalizer()) { Label = "Reserve" },
            "select",
            new TagHelperAttributeList { { "id", "res" }, { "name", "Reserve" } },
            viewContext
        );

        Assert.Contains("class=\"kc-select\"", html);
        Assert.Contains("aria-invalid=\"true\"", html);
        Assert.Contains("aria-describedby=\"res-error\"", html);
        Assert.Contains("<p class=\"kc-field-error\" id=\"res-error\">The reserve must be a whole number.</p>", html);
    }

    [Fact]
    public async Task Two_fields_with_the_same_name_and_no_id_get_their_own_ids()
    {
        // Same request: the made-up ids are counted per request.
        var viewContext = ViewContextWith();
        var first = await RenderFieldAsync(
            new KcFieldTagHelper(new KeyLocalizer()) { Label = "Note", Hint = "One line.", Error = "Too long." },
            "input",
            new TagHelperAttributeList { { "name", "Note" } },
            viewContext
        );
        var second = await RenderFieldAsync(
            new KcFieldTagHelper(new KeyLocalizer()) { Label = "Note", Hint = "One line.", Error = "Too long." },
            "input",
            new TagHelperAttributeList { { "name", "Note" } },
            viewContext
        );

        AssertWired(first, "f-Note");
        AssertWired(second, "f-Note-2");
        var ids = System.Text.RegularExpressions.Regex.Matches(first + second, "\\sid=\"([^\"]+)\"").Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(6, ids.Count); // control, error and hint, twice
        Assert.Equal(ids.Count, ids.Distinct().Count());

        static void AssertWired(string html, string id)
        {
            Assert.Contains($"for=\"{id}\"", html);
            Assert.Contains($"id=\"{id}\"", html);
            Assert.Contains($"aria-describedby=\"{id}-error {id}-hint\"", html);
            Assert.Contains($"<p class=\"kc-field-error\" id=\"{id}-error\">", html);
            Assert.Contains($"<p class=\"kc-field-hint\" id=\"{id}-hint\">", html);
        }
    }

    [Fact]
    public async Task Given_ids_are_kept_as_written()
    {
        var viewContext = ViewContextWith();
        var html = await RenderFieldAsync(
            new KcFieldTagHelper(new KeyLocalizer()) { Label = "Note" },
            "input",
            new TagHelperAttributeList { { "id", "note" }, { "name", "Note" } },
            viewContext
        );
        Assert.Contains("for=\"note\"", html);
        Assert.Contains("id=\"note\"", html);
    }

    [Fact]
    public async Task A_model_state_entry_without_a_message_leaves_the_field_valid()
    {
        var html = await RenderFieldAsync(
            new KcFieldTagHelper(new KeyLocalizer()) { Label = "Reserve" },
            "input",
            new TagHelperAttributeList { { "id", "res" }, { "name", "Reserve" } },
            ViewContextWith(("Reserve", ""))
        );
        Assert.StartsWith("<div class=\"kc-field\">", html);
        Assert.DoesNotContain("aria-invalid", html);
        Assert.DoesNotContain("kc-field-error", html);
    }

    [Fact]
    public void A_disabled_summary_is_refused()
    {
        var output = Output("summary", new TagHelperAttributeList());
        Assert.Throws<InvalidOperationException>(() => new KcButtonTagHelper { Variant = "danger", Disabled = true }.Process(Context(), output));
    }

    [Fact]
    public void Check_box_with_an_error_is_invalid_and_names_the_error_before_the_hint()
    {
        var output = Output("kc-check", new TagHelperAttributeList());
        new KcCheckTagHelper
        {
            Kind = "checkbox",
            Id = "rules",
            Name = "Rules",
            Value = "true",
            Label = "I have read the rules",
            Hint = "They are short.",
            Error = "Tick this box to sign up.",
        }.Process(Context(), output);
        var html = Html(output);

        Assert.Contains("aria-invalid=\"true\"", html);
        Assert.Contains("aria-describedby=\"rules-error rules-hint\"", html);
        Assert.Contains("<p class=\"kc-check-error\" id=\"rules-error\">Tick this box to sign up.</p>", html);
        Assert.True(html.IndexOf("rules-error\">", StringComparison.Ordinal) < html.IndexOf("rules-hint\">", StringComparison.Ordinal));

        var valid = Output("kc-check", new TagHelperAttributeList());
        new KcCheckTagHelper { Kind = "checkbox", Id = "ok", Label = "Fine", Error = "" }.Process(Context(), valid);
        Assert.DoesNotContain("aria-invalid", Html(valid));
        Assert.DoesNotContain("kc-check-error", Html(valid));
    }

    [Fact]
    public async Task Kc_table_gets_table_roles_on_every_group_row_and_cell()
    {
        var output = Output(
            "table",
            new TagHelperAttributeList { { "class", "kc-table" }, { "data-sortable", "" } },
            "<caption>Roster</caption><thead><tr><th scope=\"col\">Player</th><th>Power</th></tr></thead>"
                + "<tbody><tr><th scope=\"row\">A</th><td data-label=\"Power\">1</td></tr><tr role=\"presentation\"><td>2</td></tr></tbody>"
                + "<tfoot><tr><th scope=\"row\">Total</th><td>3</td></tr></tfoot>"
        );
        await new KcTableTagHelper().ProcessAsync(Context(), output);
        var html = Html(output);

        Assert.Contains("role=\"table\"", html);
        Assert.Contains("<thead role=\"rowgroup\">", html);
        Assert.Contains("<tbody role=\"rowgroup\">", html);
        Assert.Contains("<tfoot role=\"rowgroup\">", html);
        Assert.Contains("<th role=\"columnheader\" scope=\"col\">Player</th><th role=\"columnheader\">Power</th>", html);
        Assert.Contains("<th role=\"rowheader\" scope=\"row\">A</th><td role=\"cell\" data-label=\"Power\">1</td>", html);
        Assert.Contains("<tr role=\"presentation\"><td role=\"cell\">2</td>", html); // a role the markup gives is kept
        Assert.Contains("<th role=\"rowheader\" scope=\"row\">Total</th>", html);
        Assert.Equal(3, System.Text.RegularExpressions.Regex.Matches(html, "<tr role=\"row\">").Count);
        Assert.Contains("<caption>Roster</caption>", html);
    }

    [Fact]
    public void Table_roles_leave_a_nested_table_and_other_tables_alone()
    {
        var html = KcTableTagHelper.AddRoles(
            "<tbody><tr><td><table><tr><td>inner</td></tr></table></td><td>after</td></tr></tbody>"
        );
        Assert.Contains("<table><tr><td>inner</td></tr></table>", html);
        Assert.Contains("<td role=\"cell\">after</td>", html);
        Assert.StartsWith("<tbody role=\"rowgroup\"><tr role=\"row\"><td role=\"cell\">", html);
    }

    [Fact]
    public async Task A_table_that_is_not_a_kc_table_gets_no_roles()
    {
        var output = Output("table", new TagHelperAttributeList { { "class", "data-table" } }, "<tbody><tr><td>1</td></tr></tbody>");
        await new KcTableTagHelper().ProcessAsync(Context(), output);
        Assert.DoesNotContain("role=", Html(output));
    }

    [Fact]
    public async Task Field_throws_without_a_control()
    {
        var field = new KcFieldTagHelper(new KeyLocalizer()) { Label = "Empty" };
        var context = new TagHelperContext(new TagHelperAttributeList(), new Dictionary<object, object>(), "f");
        var output = new TagHelperOutput(
            "kc-field",
            new TagHelperAttributeList(),
            (_, _) => Task.FromResult<TagHelperContent>(new DefaultTagHelperContent())
        );
        await Assert.ThrowsAsync<InvalidOperationException>(() => field.ProcessAsync(context, output));
    }

    [Theory]
    [InlineData("primary", null, "kc-btn")]
    [InlineData("secondary", null, "kc-btn kc-btn--secondary")]
    [InlineData("ghost", "sm", "kc-btn kc-btn--ghost kc-btn--sm")]
    [InlineData("danger", "sm", "kc-btn kc-btn--danger kc-btn--sm")]
    public void Button_variants_map_to_the_kc_btn_classes(string variant, string? size, string expected)
    {
        Assert.Equal(expected, string.Join(' ', KcButtonTagHelper.Classes(variant, size)));
    }

    [Theory]
    [InlineData("outline", null)]
    [InlineData("primary", "lg")]
    public void Unknown_button_variants_and_sizes_throw(string variant, string? size)
    {
        Assert.Throws<InvalidOperationException>(() => KcButtonTagHelper.Classes(variant, size).ToList());
    }

    [Fact]
    public void Disabled_link_loses_its_href_and_says_it_is_disabled()
    {
        var output = Output("a", new TagHelperAttributeList { { "href", "/x" } });
        new KcButtonTagHelper { Variant = "secondary", Disabled = true }.Process(Context(), output);
        var html = Html(output);

        Assert.DoesNotContain("href", html);
        Assert.Contains("aria-disabled=\"true\"", html);
        Assert.Contains("role=\"link\"", html);
        Assert.Contains("class=\"kc-btn kc-btn--secondary\"", html);
        Assert.DoesNotContain(" disabled=", html);
    }

    [Fact]
    public void Disabled_button_gets_the_disabled_attribute()
    {
        var output = Output("button", new TagHelperAttributeList { { "type", "submit" } });
        new KcButtonTagHelper { Variant = "danger", Disabled = true }.Process(Context(), output);
        Assert.Contains("disabled=\"disabled\"", Html(output));
    }

    [Fact]
    public void Switch_is_a_check_box_with_the_switch_role_and_its_hint_described()
    {
        var output = Output("kc-check", new TagHelperAttributeList { { "data-x", "1" } });
        new KcCheckTagHelper
        {
            Kind = "switch",
            Id = "pub",
            Name = "Public",
            Value = "true",
            Label = "Public roster",
            Hint = "Anyone with the link.",
            Checked = true,
        }.Process(Context(), output);
        var html = Html(output);

        Assert.StartsWith("<div class=\"kc-check kc-check--switch\">", html);
        Assert.Contains("type=\"checkbox\"", html);
        Assert.Contains("role=\"switch\"", html);
        Assert.Contains("checked=\"checked\"", html);
        Assert.Contains("data-x=\"1\"", html); // other attributes go to the input
        Assert.Contains("aria-describedby=\"pub-hint\"", html);
        Assert.Contains("<label class=\"kc-check-label\" for=\"pub\">Public roster</label>", html);
        Assert.Contains("<p class=\"kc-check-hint\" id=\"pub-hint\">Anyone with the link.</p>", html);
    }

    [Fact]
    public void Radio_without_a_hint_has_no_describedby_and_an_unknown_kind_throws()
    {
        var output = Output("kc-check", new TagHelperAttributeList());
        new KcCheckTagHelper
        {
            Kind = "radio",
            Id = "utc",
            Name = "zone",
            Value = "utc",
            Label = "UTC",
            Disabled = true,
        }.Process(Context(), output);
        var html = Html(output);
        Assert.StartsWith("<div class=\"kc-check\">", html);
        Assert.Contains("type=\"radio\"", html);
        Assert.Contains("disabled=\"disabled\"", html);
        Assert.DoesNotContain("aria-describedby", html);

        Assert.Throws<InvalidOperationException>(() =>
            new KcCheckTagHelper { Kind = "toggle", Id = "t" }.Process(Context(), Output("kc-check", new TagHelperAttributeList()))
        );
    }

    [Fact]
    public async Task Sort_head_writes_the_markup_the_sort_script_reads()
    {
        var output = Output("th", new TagHelperAttributeList { { "class", "kc-num" } }, "Power");
        await new KcSortHeaderTagHelper { Kind = "num", First = "ascending" }.ProcessAsync(Context(), output);
        var html = Html(output);

        Assert.Contains("data-sort=\"num\"", html);
        Assert.Contains("data-sort-first=\"ascending\"", html);
        Assert.Contains("aria-sort=\"none\"", html);
        Assert.Contains("scope=\"col\"", html);
        Assert.Contains("<button type=\"button\" class=\"kc-sort\"><span>Power</span><svg class=\"kc-sort-icon\"", html);
        Assert.Contains("class=\"kc-sort-up\"", html);
        Assert.Contains("class=\"kc-sort-down\"", html);
    }

    [Fact]
    public async Task Sort_head_asks_the_page_for_the_sort_module()
    {
        var http = new Microsoft.AspNetCore.Http.DefaultHttpContext();
        var view = new Microsoft.AspNetCore.Mvc.Rendering.ViewContext { HttpContext = http };
        var output = Output("th", new TagHelperAttributeList(), "Power");
        await new KcSortHeaderTagHelper { Kind = "num", ViewContext = view }.ProcessAsync(Context(), output);

        Assert.Equal([Kingshot_Utils.Features.PageModules.Sort], Kingshot_Utils.Features.PageModules.Used(http));
    }

    [Fact]
    public async Task Confirm_is_a_details_whose_summary_is_the_button()
    {
        var output = Output("kc-confirm", new TagHelperAttributeList { { "data-x", "1" } }, "<form>action</form>");
        await new KcConfirmTagHelper
        {
            Trigger = "Remove",
            Question = "Sure?",
            TriggerLabel = "Remove Sample",
        }.ProcessAsync(Context(), output);
        var html = Html(output);

        Assert.StartsWith("<details data-x=\"1\" class=\"kc-confirm kc-confirm--danger\">", html);
        Assert.Contains("<summary aria-label=\"Remove Sample\" class=\"kc-btn kc-btn--danger\">Remove</summary>", html);
        Assert.Contains("<div class=\"kc-confirm-body\"><p class=\"kc-confirm-question\">Sure?</p><form>action</form></div>", html);
    }

    [Fact]
    public async Task Confirm_can_start_open_for_a_page_that_sends_the_owner_back_to_the_question()
    {
        var output = Output("kc-confirm", new TagHelperAttributeList(), "<form>action</form>");
        await new KcConfirmTagHelper
        {
            Trigger = "Remove",
            Question = "Sure?",
            Open = true,
        }.ProcessAsync(Context(), output);
        Assert.Contains(" open=\"open\"", Html(output));

        var closed = Output("kc-confirm", new TagHelperAttributeList(), "<form>action</form>");
        await new KcConfirmTagHelper { Trigger = "Remove", Question = "Sure?" }.ProcessAsync(Context(), closed);
        Assert.DoesNotContain("open", Html(closed).Split('>')[0]);
    }

    /// <summary>Renders a kc-field around one control the way Razor does: the control runs while the field reads its child content.</summary>
    private static async Task<string> RenderFieldAsync(
        KcFieldTagHelper field,
        string controlTag,
        TagHelperAttributeList controlAttributes,
        ViewContext? viewContext = null
    )
    {
        var items = new Dictionary<object, object>();
        var fieldContext = new TagHelperContext("kc-field", new TagHelperAttributeList(), items, "field");
        var fieldOutput = new TagHelperOutput(
            "kc-field",
            new TagHelperAttributeList(),
            (_, _) =>
            {
                // A child's items start as a copy of its parent's, as Razor gives them.
                var controlContext = new TagHelperContext(controlTag, controlAttributes, new Dictionary<object, object>(items), "control");
                var controlOutput = new TagHelperOutput(
                    controlTag,
                    controlAttributes,
                    (_, _) => Task.FromResult<TagHelperContent>(new DefaultTagHelperContent())
                )
                {
                    TagMode = TagMode.SelfClosing,
                };
                new KcFieldControlTagHelper { ViewContext = viewContext ?? ViewContextWith() }.Process(controlContext, controlOutput);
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

    /// <summary>Returns each key as its own text, so the tests read which resource the markup asked for.</summary>
    private sealed class KeyLocalizer : IStringLocalizer<SharedResource>
    {
        public LocalizedString this[string name] => new(name, name);

        public LocalizedString this[string name, params object[] arguments] => new(name, name);

        public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) => [];
    }
}

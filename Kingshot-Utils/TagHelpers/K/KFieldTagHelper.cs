using Microsoft.AspNetCore.Mvc.TagHelpers;
using System.Text.Encodings.Web;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Razor.TagHelpers;
using Microsoft.Extensions.Localization;

namespace Kingshot_Utils.TagHelpers;

/// <summary>
/// The v2 field. Wrap one control:
/// <code>&lt;k-field label="@L["X"]" hint="@L["X.Help"]" error="@errorOrNull"&gt;&lt;input name="X" required /&gt;&lt;/k-field&gt;</code>
/// It renders <c>div.k-field</c> with the label, the control, the error and the hint. The control gets an id (from its name
/// when it has none), the <c>k-input</c> or <c>k-select</c> class, <c>aria-describedby</c> naming the error then the hint, and
/// <c>aria-invalid="true"</c> with an error. The error is the <c>error</c> attribute, or else the first model-state error for
/// the control's name. A control with <c>required</c> gets the visible "Required" mark beside its label.
/// </summary>
[HtmlTargetElement("k-field")]
public sealed class KFieldTagHelper(IStringLocalizer<SharedResource> l) : TagHelper
{
    [HtmlAttributeName("label")]
    public string Label { get; set; } = "";

    [HtmlAttributeName("hint")]
    public string? Hint { get; set; }

    [HtmlAttributeName("error")]
    public string? Error { get; set; }

    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        var state = new KFieldState(string.IsNullOrWhiteSpace(Hint) ? null : Hint, string.IsNullOrWhiteSpace(Error) ? null : Error);
        context.Items[typeof(KFieldState)] = state;
        var control = await output.GetChildContentAsync();
        if (state.ControlId is not { } id)
            throw new InvalidOperationException("k-field holds one input, select or textarea, directly inside it, with an id or a name.");

        output.TagName = "div";
        output.TagMode = TagMode.StartTagAndEndTag;
        output.AddClass("k-field", HtmlEncoder.Default);
        if (state.Error is not null)
            output.AddClass("is-invalid", HtmlEncoder.Default);

        var label = new TagBuilder("label");
        label.AddCssClass("k-field-label");
        label.Attributes["for"] = id;
        var name = new TagBuilder("span");
        name.AddCssClass("k-field-name");
        name.InnerHtml.Append(Label);
        label.InnerHtml.AppendHtml(name);
        if (state.Required)
        {
            var required = new TagBuilder("span");
            required.AddCssClass("k-field-req");
            required.Attributes["aria-hidden"] = "true";
            required.InnerHtml.Append(l["K.Field.Required"].Value);
            label.InnerHtml.AppendHtml(required);
        }

        output.Content.AppendHtml(label);
        output.Content.AppendHtml(control);
        if (state.Error is { } error)
        {
            var p = new TagBuilder("p");
            p.AddCssClass("k-field-error");
            p.Attributes["id"] = KFieldState.ErrorId(id);
            p.InnerHtml.Append(error);
            output.Content.AppendHtml(p);
        }
        if (state.Hint is { } hint)
        {
            var p = new TagBuilder("p");
            p.AddCssClass("k-field-hint");
            p.Attributes["id"] = KFieldState.HintId(id);
            p.InnerHtml.Append(hint);
            output.Content.AppendHtml(p);
        }
    }
}

/// <summary>The control inside a <c>k-field</c>: wires its id, class, <c>aria-describedby</c> and <c>aria-invalid</c>, and tells the field its id, whether it is required and the error to show.</summary>
[HtmlTargetElement("input", ParentTag = "k-field")]
[HtmlTargetElement("select", ParentTag = "k-field")]
[HtmlTargetElement("textarea", ParentTag = "k-field")]
public sealed class KFieldControlTagHelper : TagHelper
{
    public override int Order => 100;

    [ViewContext]
    [HtmlAttributeNotBound]
    public ViewContext? ViewContext { get; set; }

    public override void Process(TagHelperContext context, TagHelperOutput output)
    {
        if (!context.Items.TryGetValue(typeof(KFieldState), out var item) || item is not KFieldState state)
            return;
        if (state.ControlId is not null)
            throw new InvalidOperationException("k-field holds exactly one control.");

        var name = Value(output, "name");
        var id = Value(output, "id");
        if (string.IsNullOrWhiteSpace(id))
        {
            if (string.IsNullOrWhiteSpace(name))
                throw new InvalidOperationException("A k-field control needs an id or a name.");
            id = UniqueId("f-" + Regex.Replace(name, @"[^\w-]", "-"));
            output.Attributes.SetAttribute("id", id);
        }

        if (
            state.Error is null
            && !string.IsNullOrEmpty(name)
            && ViewContext?.ViewData.ModelState.TryGetValue(name, out var entry) == true
        )
            state.Error = entry.Errors.Select(e => e.ErrorMessage).FirstOrDefault(m => !string.IsNullOrWhiteSpace(m));

        state.ControlId = id;
        state.Required = output.Attributes.ContainsName("required");

        var describedBy = new List<string>();
        if (Value(output, "aria-describedby") is { Length: > 0 } existing)
            describedBy.AddRange(existing.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (state.Error is not null)
        {
            describedBy.Insert(0, KFieldState.ErrorId(id));
            output.Attributes.SetAttribute("aria-invalid", "true");
        }
        if (state.Hint is not null)
            describedBy.Add(KFieldState.HintId(id));
        if (describedBy.Count > 0)
            output.Attributes.SetAttribute("aria-describedby", string.Join(' ', describedBy.Distinct()));

        // Only a control that already carries the component class itself (k-input or k-select) is left alone; a utility class such as
        // k-num beside it must not cost the control its styling.
        if (!(Value(output, "class") ?? "").Split(' ').Any(c => c is "k-input" or "k-select"))
            output.AddClass(output.TagName == "select" ? "k-select" : "k-input", HtmlEncoder.Default);
    }

    private string UniqueId(string candidate) => FieldIds.Unique(ViewContext?.HttpContext, candidate);

    private static string? Value(TagHelperOutput output, string name) =>
        output.Attributes.TryGetAttribute(name, out var attribute) ? attribute.Value?.ToString() : null;
}

/// <summary>What a <c>k-field</c> and its control share while the field renders.</summary>
internal sealed class KFieldState(string? hint, string? error)
{
    public string? Hint { get; } = hint;
    public string? Error { get; set; } = error;
    public string? ControlId { get; set; }
    public bool Required { get; set; }

    public static string HintId(string controlId) => controlId + "-hint";

    public static string ErrorId(string controlId) => controlId + "-error";
}

/// <summary>
/// Made-up control ids, unique per request and so a page never writes the same id twice: the first <c>f-Name</c>, then <c>f-Name-2</c>, <c>f-Name-3</c>…
/// </summary>
internal static class FieldIds
{
    private static readonly object UsedIdsKey = new();

    public static string Unique(Microsoft.AspNetCore.Http.HttpContext? http, string candidate)
    {
        if (http is null)
            return candidate;
        var used = http.Items[UsedIdsKey] as Dictionary<string, int> ?? new Dictionary<string, int>(StringComparer.Ordinal);
        http.Items[UsedIdsKey] = used;
        var count = used.TryGetValue(candidate, out var n) ? n + 1 : 1;
        used[candidate] = count;
        return count == 1 ? candidate : candidate + "-" + count;
    }
}

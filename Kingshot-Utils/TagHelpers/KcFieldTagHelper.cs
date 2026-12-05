using System.Text.Encodings.Web;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.TagHelpers;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Razor.TagHelpers;
using Microsoft.Extensions.Localization;

namespace Kingshot_Utils.TagHelpers;

/// <summary>
/// The field component. Wrap one control:
/// <code>
/// &lt;kc-field label="@L["X"]" hint="@L["X.Help"]" error="@errorOrNull"&gt;
///     &lt;input name="X" type="number" required value="…" /&gt;
/// &lt;/kc-field&gt;
/// </code>
/// It renders <c>div.kc-field</c> with the label, the control, the error and the hint. The control gets an id (from its name
/// when it has none), the <c>kc-input</c> or <c>kc-select</c> class, <c>aria-describedby</c> naming the error and the hint, and
/// <c>aria-invalid="true"</c> when there is an error. The error is the <c>error</c> attribute (the admin forms' error codes,
/// looked up by the page) or else the first model-state error for the control's name. A control with <c>required</c> gets the
/// visible "Required" mark beside its label.
/// </summary>
[HtmlTargetElement("kc-field")]
public sealed class KcFieldTagHelper(IStringLocalizer<SharedResource> l) : TagHelper
{
    [HtmlAttributeName("label")]
    public string Label { get; set; } = "";

    [HtmlAttributeName("hint")]
    public string? Hint { get; set; }

    [HtmlAttributeName("error")]
    public string? Error { get; set; }

    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        var state = new KcFieldState(string.IsNullOrWhiteSpace(Hint) ? null : Hint, string.IsNullOrWhiteSpace(Error) ? null : Error);
        context.Items[typeof(KcFieldState)] = state;
        var control = await output.GetChildContentAsync();
        if (state.ControlId is not { } id)
            throw new InvalidOperationException("kc-field holds one input, select or textarea, directly inside it, with an id or a name.");

        output.TagName = "div";
        output.TagMode = TagMode.StartTagAndEndTag;
        output.AddClass("kc-field", HtmlEncoder.Default);
        if (state.Error is not null)
            output.AddClass("is-invalid", HtmlEncoder.Default);

        var label = new TagBuilder("label");
        label.AddCssClass("kc-field-label");
        label.Attributes["for"] = id;
        var name = new TagBuilder("span");
        name.AddCssClass("kc-field-name");
        name.InnerHtml.Append(Label);
        label.InnerHtml.AppendHtml(name);
        if (state.Required)
        {
            // The control's required attribute already tells a screen reader; the word is for the eye.
            var required = new TagBuilder("span");
            required.AddCssClass("kc-field-req");
            required.Attributes["aria-hidden"] = "true";
            required.InnerHtml.Append(l["Kc.Field.Required"].Value);
            label.InnerHtml.AppendHtml(required);
        }

        output.Content.AppendHtml(label);
        output.Content.AppendHtml(control);
        if (state.Error is { } error)
        {
            var p = new TagBuilder("p");
            p.AddCssClass("kc-field-error");
            p.Attributes["id"] = KcFieldState.ErrorId(id);
            p.InnerHtml.Append(error);
            output.Content.AppendHtml(p);
        }
        if (state.Hint is { } hint)
        {
            var p = new TagBuilder("p");
            p.AddCssClass("kc-field-hint");
            p.Attributes["id"] = KcFieldState.HintId(id);
            p.InnerHtml.Append(hint);
            output.Content.AppendHtml(p);
        }
    }
}

/// <summary>
/// The control inside a <c>kc-field</c>: wires its id, class, <c>aria-describedby</c> and <c>aria-invalid</c>, and tells the
/// field its id, whether it is required, and the error to show. Runs after the built-in tag helpers, so an <c>asp-for</c>
/// id and name are already written.
/// </summary>
[HtmlTargetElement("input", ParentTag = "kc-field")]
[HtmlTargetElement("select", ParentTag = "kc-field")]
[HtmlTargetElement("textarea", ParentTag = "kc-field")]
public sealed class KcFieldControlTagHelper : TagHelper
{
    public override int Order => 100;

    [ViewContext]
    [HtmlAttributeNotBound]
    public ViewContext? ViewContext { get; set; }

    public override void Process(TagHelperContext context, TagHelperOutput output)
    {
        if (!context.Items.TryGetValue(typeof(KcFieldState), out var item) || item is not KcFieldState state)
            return;
        if (state.ControlId is not null)
            throw new InvalidOperationException("kc-field holds exactly one control.");

        var name = Value(output, "name");
        var id = Value(output, "id");
        if (string.IsNullOrWhiteSpace(id))
        {
            if (string.IsNullOrWhiteSpace(name))
                throw new InvalidOperationException("A kc-field control needs an id or a name.");
            id = UniqueId("f-" + Regex.Replace(name, @"[^\w-]", "-"));
            output.Attributes.SetAttribute("id", id);
        }

        if (
            state.Error is null
            && !string.IsNullOrEmpty(name)
            && ViewContext?.ViewData.ModelState.TryGetValue(name, out var entry) == true
        )
            // An entry can hold only an exception (no message): that is no message to show, so the field stays valid.
            state.Error = entry.Errors.Select(e => e.ErrorMessage).FirstOrDefault(m => !string.IsNullOrWhiteSpace(m));

        state.ControlId = id;
        state.Required = output.Attributes.ContainsName("required");

        var describedBy = new List<string>();
        if (Value(output, "aria-describedby") is { Length: > 0 } existing)
            describedBy.AddRange(existing.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (state.Error is not null)
        {
            describedBy.Insert(0, KcFieldState.ErrorId(id));
            output.Attributes.SetAttribute("aria-invalid", "true");
        }
        if (state.Hint is not null)
            describedBy.Add(KcFieldState.HintId(id));
        if (describedBy.Count > 0)
            output.Attributes.SetAttribute("aria-describedby", string.Join(' ', describedBy.Distinct()));

        // A control that already carries a kc- class (a page's own variant) keeps it; any other gets the component class.
        if (!(Value(output, "class") ?? "").Split(' ').Any(c => c.StartsWith("kc-", StringComparison.Ordinal)))
            output.AddClass(output.TagName == "select" ? "kc-select" : "kc-input", HtmlEncoder.Default);
    }

    private string UniqueId(string candidate) => FieldIds.Unique(ViewContext?.HttpContext, candidate);

    private static string? Value(TagHelperOutput output, string name) =>
        output.Attributes.TryGetAttribute(name, out var attribute) ? attribute.Value?.ToString() : null;
}

/// <summary>What a <c>kc-field</c> and its control share while the field renders.</summary>
internal sealed class KcFieldState(string? hint, string? error)
{
    public string? Hint { get; } = hint;
    public string? Error { get; set; } = error;
    public string? ControlId { get; set; }
    public bool Required { get; set; }

    public static string HintId(string controlId) => controlId + "-hint";

    public static string ErrorId(string controlId) => controlId + "-error";
}

/// <summary>
/// Made-up control ids, unique per request and shared by the kc-field and k-field helpers, so a page that holds both never
/// writes the same id twice: the first <c>f-Name</c>, then <c>f-Name-2</c>, <c>f-Name-3</c>…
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

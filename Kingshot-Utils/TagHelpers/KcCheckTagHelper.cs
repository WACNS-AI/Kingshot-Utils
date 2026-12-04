using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Razor.TagHelpers;

namespace Kingshot_Utils.TagHelpers;

/// <summary>
/// The check box, radio and switch component:
/// <code>&lt;kc-check kind="switch" id="x" name="X" value="true" label="@L["X"]" hint="@L["X.Help"]" checked="@on" /&gt;</code>
/// renders <c>div.kc-check</c> (plus <c>kc-check--switch</c>) holding the input, its label, an optional error and an optional
/// hint. The input names the error, then the hint, in <c>aria-describedby</c>, and is <c>aria-invalid</c> with an error. A
/// switch is a check box with <c>role="switch"</c>, so it posts like one. Any other attribute (data-*, form, aria-*) is
/// passed on to the input.
/// </summary>
[HtmlTargetElement("kc-check", TagStructure = TagStructure.WithoutEndTag)]
public sealed class KcCheckTagHelper : TagHelper
{
    [HtmlAttributeName("kind")]
    public string Kind { get; set; } = "checkbox";

    [HtmlAttributeName("id")]
    public string Id { get; set; } = "";

    [HtmlAttributeName("name")]
    public string? Name { get; set; }

    [HtmlAttributeName("value")]
    public string? Value { get; set; }

    [HtmlAttributeName("label")]
    public string Label { get; set; } = "";

    [HtmlAttributeName("hint")]
    public string? Hint { get; set; }

    [HtmlAttributeName("checked")]
    public bool Checked { get; set; }

    [HtmlAttributeName("disabled")]
    public bool Disabled { get; set; }

    [HtmlAttributeName("required")]
    public bool Required { get; set; }

    /// <summary>The message for a bad choice (a box that must be ticked): shown under the label, named first by the input's
    /// <c>aria-describedby</c>, and the input is marked <c>aria-invalid</c>. Null or empty: no error.</summary>
    [HtmlAttributeName("error")]
    public string? Error { get; set; }

    public override void Process(TagHelperContext context, TagHelperOutput output)
    {
        if (string.IsNullOrWhiteSpace(Id))
            throw new InvalidOperationException("kc-check needs an id: its label points at it.");
        var (type, isSwitch) = Kind switch
        {
            "checkbox" => ("checkbox", false),
            "radio" => ("radio", false),
            "switch" => ("checkbox", true),
            _ => throw new InvalidOperationException($"kc-check kind=\"{Kind}\" is not checkbox, radio or switch."),
        };

        var input = new TagBuilder("input") { TagRenderMode = TagRenderMode.SelfClosing };
        // Unbound attributes (data-*, form, aria-*) belong to the input, not to the wrapper.
        foreach (var attribute in output.Attributes)
            input.MergeAttribute(attribute.Name, attribute.Value?.ToString() ?? attribute.Name);
        input.AddCssClass("kc-check-input");
        input.Attributes["type"] = type;
        input.Attributes["id"] = Id;
        if (!string.IsNullOrEmpty(Name))
            input.Attributes["name"] = Name;
        if (Value is not null)
            input.Attributes["value"] = Value;
        if (isSwitch)
            input.Attributes["role"] = "switch";
        if (Checked)
            input.Attributes["checked"] = "checked";
        if (Disabled)
            input.Attributes["disabled"] = "disabled";
        if (Required)
            input.Attributes["required"] = "required";
        var hasHint = !string.IsNullOrWhiteSpace(Hint);
        var hasError = !string.IsNullOrWhiteSpace(Error);
        var describedBy = new List<string>();
        if (hasError)
        {
            describedBy.Add(Id + "-error");
            input.Attributes["aria-invalid"] = "true";
        }
        if (input.Attributes.TryGetValue("aria-describedby", out var existing) && !string.IsNullOrWhiteSpace(existing))
            describedBy.AddRange(existing.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (hasHint)
            describedBy.Add(Id + "-hint");
        if (describedBy.Count > 0)
            input.Attributes["aria-describedby"] = string.Join(' ', describedBy.Distinct());

        var label = new TagBuilder("label");
        label.AddCssClass("kc-check-label");
        label.Attributes["for"] = Id;
        label.InnerHtml.Append(Label);

        output.TagName = "div";
        output.TagMode = TagMode.StartTagAndEndTag;
        output.Attributes.Clear();
        output.Attributes.SetAttribute("class", isSwitch ? "kc-check kc-check--switch" : "kc-check");
        output.Content.AppendHtml(input);
        output.Content.AppendHtml(label);
        if (hasError)
        {
            var error = new TagBuilder("p");
            error.AddCssClass("kc-check-error");
            error.Attributes["id"] = Id + "-error";
            error.InnerHtml.Append(Error!);
            output.Content.AppendHtml(error);
        }
        if (hasHint)
        {
            var hint = new TagBuilder("p");
            hint.AddCssClass("kc-check-hint");
            hint.Attributes["id"] = Id + "-hint";
            hint.InnerHtml.Append(Hint!);
            output.Content.AppendHtml(hint);
        }
    }
}

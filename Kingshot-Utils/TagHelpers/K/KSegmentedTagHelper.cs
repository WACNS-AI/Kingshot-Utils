using Microsoft.AspNetCore.Mvc.TagHelpers;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Razor.TagHelpers;

namespace Kingshot_Utils.TagHelpers;

/// <summary>
/// The v2 segmented control, a radio group drawn as one pill:
/// <code>&lt;k-segmented name="range" label="@L["X.Range"]"&gt;&lt;k-option value="7"&gt;7 days&lt;/k-option&gt;&lt;k-option value="30" checked&gt;30 days&lt;/k-option&gt;&lt;/k-segmented&gt;</code>
/// It is a <c>role="radiogroup"</c> named by <c>label</c>; the options are real radio inputs sharing <c>name</c>, so it posts
/// like any radio group and the arrow keys move between options without script.
/// </summary>
[HtmlTargetElement("k-segmented")]
public sealed class KSegmentedTagHelper : TagHelper
{
    internal const string NameKey = "k-segmented-name";

    [HtmlAttributeName("name")]
    public string Name { get; set; } = "";

    [HtmlAttributeName("label")]
    public string Label { get; set; } = "";

    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        if (string.IsNullOrWhiteSpace(Name))
            throw new InvalidOperationException("k-segmented needs a name: its options are radio buttons that share it.");
        if (string.IsNullOrWhiteSpace(Label))
            throw new InvalidOperationException("k-segmented needs a label: the group is named for screen readers.");
        context.Items[NameKey] = Name;
        var options = await output.GetChildContentAsync();

        output.TagName = "div";
        output.TagMode = TagMode.StartTagAndEndTag;
        output.Attributes.SetAttribute("role", "radiogroup");
        output.Attributes.SetAttribute("aria-label", Label);
        output.AddClass("k-seg", System.Text.Encodings.Web.HtmlEncoder.Default);
        output.Content.SetHtmlContent(options);
    }
}

/// <summary>One option of a <c>k-segmented</c>: <c>&lt;k-option value="30" checked&gt;30 days&lt;/k-option&gt;</c>.</summary>
[HtmlTargetElement("k-option", ParentTag = "k-segmented")]
public sealed class KSegmentedOptionTagHelper : TagHelper
{
    [HtmlAttributeName("value")]
    public string Value { get; set; } = "";

    [HtmlAttributeName("checked")]
    public bool Checked { get; set; }

    [HtmlAttributeName("disabled")]
    public bool Disabled { get; set; }

    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        if (!context.Items.TryGetValue(KSegmentedTagHelper.NameKey, out var name))
            throw new InvalidOperationException("k-option belongs inside a k-segmented.");

        var input = new TagBuilder("input") { TagRenderMode = TagRenderMode.SelfClosing };
        input.AddCssClass("k-seg-input");
        input.Attributes["type"] = "radio";
        input.Attributes["name"] = (string)name;
        input.Attributes["value"] = Value;
        if (Checked)
            input.Attributes["checked"] = "checked";
        if (Disabled)
            input.Attributes["disabled"] = "disabled";

        var text = new TagBuilder("span");
        text.AddCssClass("k-seg-text");
        text.InnerHtml.AppendHtml(await output.GetChildContentAsync());

        output.TagName = "label";
        output.TagMode = TagMode.StartTagAndEndTag;
        output.Attributes.Clear();
        output.Attributes.SetAttribute("class", "k-seg-opt");
        output.Content.SetHtmlContent(input);
        output.Content.AppendHtml(text);
    }
}

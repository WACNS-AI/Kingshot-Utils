using Microsoft.AspNetCore.Mvc.TagHelpers;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Razor.TagHelpers;

namespace Kingshot_Utils.TagHelpers;

/// <summary>
/// The v2 button: <c>&lt;k-button kind="filled|glass|plain" size="md|sm" href="/x" disabled="true"&gt;Label&lt;/k-button&gt;</c>.
/// Without <c>href</c> it is a <c>button</c> that defaults to <c>type="button"</c> (so a button in a form never submits by
/// accident; give <c>type="submit"</c> to submit). With <c>href</c> it is an <c>a</c>. Disabled: a button gets
/// <c>disabled</c>; a link has no such state, so it loses its <c>href</c> and says <c>aria-disabled</c>. Any other attribute is
/// kept. An unknown kind or size throws, so a typo shows the first time the page renders.
/// </summary>
[HtmlTargetElement("k-button")]
public sealed class KButtonTagHelper : TagHelper
{
    [HtmlAttributeName("kind")]
    public string Kind { get; set; } = "filled";

    [HtmlAttributeName("size")]
    public string Size { get; set; } = "md";

    [HtmlAttributeName("href")]
    public string? Href { get; set; }

    [HtmlAttributeName("disabled")]
    public bool Disabled { get; set; }

    public override void Process(TagHelperContext context, TagHelperOutput output)
    {
        var kind = string.IsNullOrWhiteSpace(Kind) ? "filled" : Kind.Trim();
        if (kind is not ("filled" or "glass" or "plain"))
            throw new InvalidOperationException($"k-button kind=\"{Kind}\" is not filled, glass or plain.");
        var size = string.IsNullOrWhiteSpace(Size) ? "md" : Size.Trim();
        if (size is not ("md" or "sm"))
            throw new InvalidOperationException($"k-button size=\"{Size}\" is not md or sm.");

        output.TagMode = TagMode.StartTagAndEndTag;
        output.AddClass("k-btn", HtmlEncoder.Default);
        output.AddClass("k-btn--" + kind, HtmlEncoder.Default);
        if (size == "sm")
            output.AddClass("k-btn--sm", HtmlEncoder.Default);

        if (string.IsNullOrWhiteSpace(Href))
        {
            output.TagName = "button";
            if (!output.Attributes.ContainsName("type"))
                output.Attributes.SetAttribute("type", "button");
            if (Disabled)
                output.Attributes.SetAttribute("disabled", "disabled");
            return;
        }

        output.TagName = "a";
        if (Disabled)
        {
            output.Attributes.SetAttribute("aria-disabled", "true");
            output.Attributes.SetAttribute("role", "link");
        }
        else
            output.Attributes.SetAttribute("href", Href);
    }
}

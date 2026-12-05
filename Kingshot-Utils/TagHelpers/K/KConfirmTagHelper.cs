using Microsoft.AspNetCore.Mvc.TagHelpers;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Razor.TagHelpers;

namespace Kingshot_Utils.TagHelpers;

/// <summary>
/// The v2 confirm, an "are you sure" without script:
/// <code>
/// &lt;k-confirm trigger="@L["Delete"]" question="@L["Delete.Confirm"]"&gt;
///     &lt;form method="post" action="…"&gt;… &lt;k-button type="submit" class="k-danger"&gt;…&lt;/k-button&gt;&lt;/form&gt;
/// &lt;/k-confirm&gt;
/// </code>
/// renders <c>details.k-confirm</c>: the summary is the button, and opening it shows the question above the real action, which is
/// the content. The default <c>variant</c> is danger (<c>k-confirm--danger</c>, the summary carries <c>k-danger</c>); any other
/// value is a neutral confirm. Pressing the button again closes it, and Escape does too (k/core.js).
/// <c>trigger-label</c> gives the summary a fuller accessible name ("Remove Discord"). <c>open</c> renders it already open.
/// </summary>
[HtmlTargetElement("k-confirm")]
public sealed class KConfirmTagHelper : TagHelper
{
    [HtmlAttributeName("trigger")]
    public string Trigger { get; set; } = "";

    [HtmlAttributeName("trigger-label")]
    public string? TriggerLabel { get; set; }

    [HtmlAttributeName("question")]
    public string Question { get; set; } = "";

    [HtmlAttributeName("variant")]
    public string Variant { get; set; } = "danger";

    [HtmlAttributeName("open")]
    public bool Open { get; set; }

    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        var action = await output.GetChildContentAsync();
        var danger = Variant == "danger";

        var summary = new TagBuilder("summary");
        summary.AddCssClass("k-btn");
        summary.AddCssClass("k-btn--glass");
        if (danger)
            summary.AddCssClass("k-danger");
        if (!string.IsNullOrWhiteSpace(TriggerLabel))
            summary.Attributes["aria-label"] = TriggerLabel;
        summary.InnerHtml.Append(Trigger);

        var question = new TagBuilder("p");
        question.AddCssClass("k-confirm-question");
        question.InnerHtml.Append(Question);

        var body = new TagBuilder("div");
        body.AddCssClass("k-confirm-body");
        body.InnerHtml.AppendHtml(question);
        body.InnerHtml.AppendHtml(action);

        output.TagName = "details";
        output.TagMode = TagMode.StartTagAndEndTag;
        output.AddClass("k-confirm", System.Text.Encodings.Web.HtmlEncoder.Default);
        if (danger)
            output.AddClass("k-confirm--danger", System.Text.Encodings.Web.HtmlEncoder.Default);
        if (Open)
            output.Attributes.SetAttribute("open", "open");
        output.Content.SetHtmlContent(summary);
        output.Content.AppendHtml(body);
    }
}

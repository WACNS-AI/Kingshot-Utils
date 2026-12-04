using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Razor.TagHelpers;

namespace Kingshot_Utils.TagHelpers;

/// <summary>
/// The confirm component, an "are you sure" without script:
/// <code>
/// &lt;kc-confirm trigger="@L["Delete"]" question="@L["Delete.Confirm"]"&gt;
///     &lt;form method="post" action="…"&gt;… &lt;button kc-button="danger" type="submit"&gt;…&lt;/button&gt;&lt;/form&gt;
/// &lt;/kc-confirm&gt;
/// </code>
/// renders <c>details.kc-confirm</c>: the summary is the button (<c>variant</c>: danger by default, or primary, secondary,
/// ghost), and opening it shows the question above the real action, which is the content. A danger confirm
/// (<c>kc-confirm--danger</c>) asks on the enemy tint. Pressing the button again closes it.
/// <c>trigger-label</c> gives the summary a fuller accessible name ("Delete Sample alliance"). <c>open</c> renders it already open. Other attributes stay on the details.
/// </summary>
[HtmlTargetElement("kc-confirm")]
public sealed class KcConfirmTagHelper : TagHelper
{
    [HtmlAttributeName("trigger")]
    public string Trigger { get; set; } = "";

    [HtmlAttributeName("trigger-label")]
    public string? TriggerLabel { get; set; }

    [HtmlAttributeName("question")]
    public string Question { get; set; } = "";

    [HtmlAttributeName("variant")]
    public string Variant { get; set; } = "danger";

    /// <summary>Render it already open: a page that sends the owner back to the question (a typed word that did not match).</summary>
    [HtmlAttributeName("open")]
    public bool Open { get; set; }

    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        var action = await output.GetChildContentAsync();

        var summary = new TagBuilder("summary");
        foreach (var name in KcButtonTagHelper.Classes(Variant, null))
            summary.AddCssClass(name);
        if (!string.IsNullOrWhiteSpace(TriggerLabel))
            summary.Attributes["aria-label"] = TriggerLabel;
        summary.InnerHtml.Append(Trigger);

        var question = new TagBuilder("p");
        question.AddCssClass("kc-confirm-question");
        question.InnerHtml.Append(Question);

        var body = new TagBuilder("div");
        body.AddCssClass("kc-confirm-body");
        body.InnerHtml.AppendHtml(question);
        body.InnerHtml.AppendHtml(action);

        output.TagName = "details";
        output.TagMode = TagMode.StartTagAndEndTag;
        output.Attributes.SetAttribute("class", Variant == "danger" ? "kc-confirm kc-confirm--danger" : "kc-confirm");
        if (Open)
            output.Attributes.SetAttribute("open", "open");
        output.Content.SetHtmlContent(summary);
        output.Content.AppendHtml(body);
    }
}

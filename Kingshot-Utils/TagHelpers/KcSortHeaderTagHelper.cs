using Kingshot_Utils.Features;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Razor.TagHelpers;

namespace Kingshot_Utils.TagHelpers;

/// <summary>
/// A sortable column head of a <c>kc-table</c>: <c>&lt;th kc-sort="num"&gt;Power&lt;/th&gt;</c> writes the markup the sort script
/// (js/features/sort.js, loaded by the page through <see cref="PageModules"/>) reads (<c>data-sort</c>, <c>aria-sort</c>, the head's text inside a <c>&lt;button&gt;</c> with the two-arrow icon).
/// <c>kc-sort</c> is <c>num</c> or <c>text</c>; numbers sort high to low first, text A to Z, unless <c>kc-sort-first</c> says
/// otherwise (ranks: <c>ascending</c>). The table itself carries <c>data-sortable</c>.
/// </summary>
[HtmlTargetElement("th", Attributes = KindAttribute)]
public sealed class KcSortHeaderTagHelper : TagHelper
{
    private const string KindAttribute = "kc-sort";

    private const string Icon =
        "<svg class=\"kc-sort-icon\" viewBox=\"0 0 10 14\" width=\"10\" height=\"14\" aria-hidden=\"true\" focusable=\"false\">"
        + "<path class=\"kc-sort-up\" d=\"M1.5 5.5 5 2l3.5 3.5\"/><path class=\"kc-sort-down\" d=\"M1.5 8.5 5 12l3.5-3.5\"/></svg>";

    [HtmlAttributeName(KindAttribute)]
    public string Kind { get; set; } = "text";

    [HtmlAttributeName("kc-sort-first")]
    public string? First { get; set; }

    [ViewContext]
    [HtmlAttributeNotBound]
    public ViewContext? ViewContext { get; set; } // set by MVC on a page; a bare unit test has none

    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        if (Kind is not ("num" or "text"))
            throw new InvalidOperationException($"kc-sort=\"{Kind}\" is not num or text.");
        if (First is not (null or "ascending" or "descending"))
            throw new InvalidOperationException($"kc-sort-first=\"{First}\" is not ascending or descending.");

        if (ViewContext?.HttpContext is { } http)
            PageModules.Use(http, PageModules.Sort);
        output.Attributes.SetAttribute("data-sort", Kind);
        if (First is not null)
            output.Attributes.SetAttribute("data-sort-first", First);
        if (!output.Attributes.ContainsName("aria-sort"))
            output.Attributes.SetAttribute("aria-sort", "none");
        if (!output.Attributes.ContainsName("scope"))
            output.Attributes.SetAttribute("scope", "col");

        var label = await output.GetChildContentAsync();
        output.Content.SetHtmlContent("<button type=\"button\" class=\"kc-sort\"><span>");
        output.Content.AppendHtml(label);
        output.Content.AppendHtml("</span>" + Icon + "</button>");
    }
}

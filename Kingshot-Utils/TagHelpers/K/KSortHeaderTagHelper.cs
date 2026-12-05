using System.Text.Encodings.Web;
using Kingshot_Utils.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Razor.TagHelpers;

namespace Kingshot_Utils.TagHelpers;

/// <summary>
/// A sortable column head of a <c>k-table</c>, in two modes that share the rules of <see cref="KcSortHeaderTagHelper"/>
/// (<c>kind</c> is <c>num</c> or <c>text</c>; numbers sort high to low first, text A to Z, unless <c>first</c> says otherwise):
/// <list type="bullet">
/// <item>Without <c>by</c>: <c>&lt;k-sort-header kind="num"&gt;Power&lt;/k-sort-header&gt;</c> writes the markup the page's sort
/// script reads (<c>data-sort</c>, <c>aria-sort</c>, a button), exactly as <c>kc-sort</c> does; the table carries <c>data-sortable</c>.</item>
/// <item>With <c>by</c>: <c>&lt;k-sort-header by="power" kind="num" default&gt;</c> sorts on the server. The head is a link to this
/// page with <c>?sort=power&amp;dir=desc</c> (clicking the sorted column flips the direction), every other query value kept and the
/// page number dropped; <c>aria-sort</c> reads the current <c>sort</c>/<c>dir</c>. <c>default</c> marks the column the page sorts by
/// when the query names none. The parameter names are <c>sort-param</c>, <c>dir-param</c> and <c>page-param</c>.</item>
/// </list>
/// </summary>
[HtmlTargetElement("k-sort-header")]
public sealed class KSortHeaderTagHelper : TagHelper
{
    [HtmlAttributeName("kind")]
    public string Kind { get; set; } = "text";

    [HtmlAttributeName("first")]
    public string? First { get; set; }

    [HtmlAttributeName("by")]
    public string? By { get; set; }

    [HtmlAttributeName("default")]
    public bool IsDefault { get; set; }

    [HtmlAttributeName("sort-param")]
    public string SortParam { get; set; } = "sort";

    [HtmlAttributeName("dir-param")]
    public string DirParam { get; set; } = "dir";

    [HtmlAttributeName("page-param")]
    public string PageParam { get; set; } = "page";

    [ViewContext]
    [HtmlAttributeNotBound]
    public ViewContext? ViewContext { get; set; } // set by MVC on a page; a bare unit test has none

    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        SortHeaderRules.Validate(Kind, First, "kind", "first");

        output.TagName = "th";
        output.TagMode = TagMode.StartTagAndEndTag;
        if (!output.Attributes.ContainsName("scope"))
            output.Attributes.SetAttribute("scope", "col");

        var label = await output.GetChildContentAsync();
        if (By is null)
        {
            if (ViewContext?.HttpContext is { } http)
                PageModules.Use(http, PageModules.Sort);
            output.Attributes.SetAttribute("data-sort", Kind);
            if (First is not null)
                output.Attributes.SetAttribute("data-sort-first", First);
            if (!output.Attributes.ContainsName("aria-sort"))
                output.Attributes.SetAttribute("aria-sort", "none");
            output.Content.SetHtmlContent("<button type=\"button\" class=\"k-sort\"><span>");
            output.Content.AppendHtml(label);
            output.Content.AppendHtml("</span>" + SortHeaderRules.Icon("k") + "</button>");
            return;
        }

        var request = ViewContext?.HttpContext.Request;
        var query = request?.Query ?? new QueryCollection();
        var firstDescending = First is null ? Kind == "num" : First == "descending";

        var named = query[SortParam].FirstOrDefault();
        if (string.IsNullOrWhiteSpace(named))
            named = null; // an empty ?sort= says nothing
        var active = named is null ? IsDefault : string.Equals(named, By, StringComparison.OrdinalIgnoreCase);
        var descending = firstDescending;
        if (active)
            descending = query[DirParam].FirstOrDefault()?.Trim().ToLowerInvariant() switch
            {
                "asc" => false,
                "desc" => true,
                _ => firstDescending,
            };
        // The first click on a column sorts it its natural way; a click on the sorted column reverses it.
        var nextDescending = active ? !descending : firstDescending;

        output.Attributes.SetAttribute("aria-sort", active ? (descending ? "descending" : "ascending") : "none");
        var path = request is null ? "/" : (request.PathBase + request.Path).ToUriComponent();
        if (path.Length == 0)
            path = "/";
        var href = Href(path, query, SortParam, DirParam, PageParam, By, nextDescending);

        output.Content.SetHtmlContent($"<a class=\"k-sort\" href=\"{HtmlEncoder.Default.Encode(href)}\"><span>");
        output.Content.AppendHtml(label);
        output.Content.AppendHtml("</span>" + SortHeaderRules.Icon("k") + "</a>");
    }

    /// <summary>The URL for sorting by <paramref name="by"/>: every query value except the sort, direction and page ones is kept; the page restarts at 1.</summary>
    internal static string Href(
        string path,
        IQueryCollection query,
        string sortParam,
        string dirParam,
        string pageParam,
        string by,
        bool descending
    )
    {
        var parts = new List<string>();
        foreach (var (key, values) in query)
        {
            if (
                string.Equals(key, sortParam, StringComparison.OrdinalIgnoreCase)
                || string.Equals(key, dirParam, StringComparison.OrdinalIgnoreCase)
                || string.Equals(key, pageParam, StringComparison.OrdinalIgnoreCase)
            )
                continue;
            foreach (var value in values)
                parts.Add($"{Uri.EscapeDataString(key)}={Uri.EscapeDataString(value ?? string.Empty)}");
        }
        parts.Add($"{Uri.EscapeDataString(sortParam)}={Uri.EscapeDataString(by)}");
        parts.Add($"{Uri.EscapeDataString(dirParam)}={(descending ? "desc" : "asc")}");
        return path + "?" + string.Join("&", parts);
    }
}

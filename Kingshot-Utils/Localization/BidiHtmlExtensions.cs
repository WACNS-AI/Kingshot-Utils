using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace Kingshot_Utils.Localization;

/// <summary>
/// Rules R1 and R6 of DESIGN.md "Arabic and wrapping rules": player and alliance names are isolates that keep their own direction,
/// tags are Latin and always left to right, inside either page direction. A view never prints a nickname or a tag bare; a source scan
/// (<c>BidiHelpersTests</c>) fails when one does.
/// </summary>
public static class BidiHtmlExtensions
{
    /// <summary>A player's name as <c>&lt;bdi dir="auto"&gt;</c>. Null or blank renders nothing.</summary>
    public static IHtmlContent PlayerName(this IHtmlHelper html, string? name, string? cssClass = null) => html.GameName(name, cssClass);

    /// <summary>An alliance tag as <c>&lt;bdi dir="ltr"&gt;[TAG]&lt;/bdi&gt;</c>. Null or blank renders nothing.</summary>
    public static IHtmlContent AllianceTag(this IHtmlHelper html, string? tag, string? cssClass = null) => Tag(tag, cssClass);

    internal static IHtmlContent Tag(string? tag, string? cssClass = null)
    {
        if (string.IsNullOrWhiteSpace(tag))
            return HtmlString.Empty;
        var bdi = new TagBuilder("bdi");
        bdi.Attributes["dir"] = "ltr";
        if (!string.IsNullOrEmpty(cssClass))
            bdi.AddCssClass(cssClass);
        bdi.InnerHtml.Append("[" + tag.Trim() + "]");
        return bdi;
    }
}

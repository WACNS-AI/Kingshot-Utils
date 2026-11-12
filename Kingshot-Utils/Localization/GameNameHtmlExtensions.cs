using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace Kingshot_Utils.Localization;

public static class GameNameHtmlExtensions
{
    /// <summary>
    /// Renders a player nickname or alliance name isolated with dir="auto", so Latin, Arabic, CJK and emoji
    /// names keep their own direction inside either page direction. Use for every game name in a view.
    /// </summary>
    public static IHtmlContent GameName(this IHtmlHelper html, string? name, string? cssClass = null)
    {
        var tag = new TagBuilder("bdi");
        tag.Attributes["dir"] = "auto";
        tag.AddCssClass("game-name");
        if (!string.IsNullOrEmpty(cssClass))
        {
            tag.AddCssClass(cssClass);
        }

        tag.InnerHtml.Append(name ?? string.Empty);
        return tag;
    }
}

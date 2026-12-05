using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewEngines;
using Microsoft.AspNetCore.Mvc.ViewFeatures;

namespace Kingshot_Utils.Features.Shell;

/// <summary>
/// Optional layout hooks: the shell renders a partial (<c>K/_LayoutHookSpotlight</c> and the like) only when the file exists, so
/// a feature adds its piece to every page by creating its own hook partial and the layout itself never changes.
/// </summary>
public static class HtmlHookExtensions
{
    /// <summary>Renders the partial <paramref name="name"/> with <paramref name="model"/>, or nothing when no such partial exists.</summary>
    public static async Task<IHtmlContent> PartialIfExistsAsync(this IHtmlHelper html, string name, object? model = null)
    {
        var engine = html.ViewContext.HttpContext.RequestServices.GetRequiredService<ICompositeViewEngine>();
        var found = engine.FindView(html.ViewContext, name, isMainPage: false);
        if (!found.Success)
            return HtmlString.Empty;
        return model is null ? await html.PartialAsync(name) : await html.PartialAsync(name, model);
    }
}

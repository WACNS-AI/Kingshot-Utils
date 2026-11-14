using Microsoft.AspNetCore.Mvc.ViewFeatures;

namespace Kingshot_Utils.Localization;

/// <summary>ViewData keys the layout reads for a page's link preview (og:description, og:image).</summary>
public static class PreviewKeys
{
    public const string Description = "PreviewDescription";
    public const string Image = "PreviewImage";
}

/// <summary>Sets a page's link preview: the summary parts joined by " · " (empty parts dropped) and an image.</summary>
public static class LinkPreview
{
    public static void Set(ViewDataDictionary viewData, IEnumerable<string?> parts, string? imageUrl = null)
    {
        var text = string.Join(" · ", parts.Where(p => !string.IsNullOrWhiteSpace(p)));
        if (text.Length > 0)
            viewData[PreviewKeys.Description] = text;
        if (!string.IsNullOrWhiteSpace(imageUrl))
            viewData[PreviewKeys.Image] = imageUrl;
    }
}

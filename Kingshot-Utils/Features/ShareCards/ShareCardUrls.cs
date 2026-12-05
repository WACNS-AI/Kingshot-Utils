namespace Kingshot_Utils.Features.ShareCards;

/// <summary>Application-relative URLs of the share-card images, for a page's og:image (LinkPreview.Set).</summary>
public static class ShareCardUrls
{
    public static string Player(string governorId) => $"/og/player/{Uri.EscapeDataString(governorId)}.png";

    public static string Alliance(int kid, string tag) =>
        $"/og/alliance/{kid.ToString(System.Globalization.CultureInfo.InvariantCulture)}/{Uri.EscapeDataString(tag)}.png";
}

using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Models;

public enum ChronicleKind
{
    Info,
    Loss,
    Win,
    Join,
    Milestone,
}

/// <summary>
/// One entry in the chronicle band under the header. A controller sets
/// <c>ViewData[ChronicleItem.ViewDataKey]</c> to an <see cref="IReadOnlyList{ChronicleItem}"/>; null or empty hides the band.
/// <paramref name="Text"/> is shown with dir="auto" because it usually carries game names.
/// </summary>
public sealed record ChronicleItem(
    string Text,
    ChronicleKind Kind = ChronicleKind.Info,
    string? Href = null,
    DateTime? WhenUtc = null,
    bool IsNew = false
)
{
    public const string ViewDataKey = "ChronicleItems";

    /// <summary>Set in <c>HttpContext.Items</c> once the strip is drawn, so the layout does not draw it a second time.</summary>
    public const string ShownItem = "ks-chronicle-shown";

    /// <summary>
    /// <see cref="Href"/> if it is a local URL or an absolute http(s) URL; otherwise null, and the chip renders without a link.
    /// </summary>
    public string? SafeHref(IUrlHelper url) =>
        Href is { } href
        && (
            url.IsLocalUrl(href)
            || (Uri.TryCreate(href, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
        )
            ? href
            : null;
}

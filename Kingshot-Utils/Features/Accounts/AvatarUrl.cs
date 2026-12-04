using System.Globalization;

namespace Kingshot_Utils.Features.Accounts;

/// <summary>Avatar URLs come from providers unvalidated; only an absolute https URL is ever rendered.</summary>
public static class AvatarUrl
{
    public const int MaxLength = 2048;

    public static string? Safe(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || url.Length > MaxLength)
            return null;
        // Our own stored game images (/img/<hash>, see Images.ImageStore).
        if (url.StartsWith(Kingshot_Utils.Features.Images.ImageStore.PathPrefix, StringComparison.Ordinal)
            && Kingshot_Utils.Features.Images.ImageStore.IsHash(url[Kingshot_Utils.Features.Images.ImageStore.PathPrefix.Length..]))
            return url;
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri))
            return null;
        return uri.Scheme == Uri.UriSchemeHttps && uri.UserInfo.Length == 0 ? uri.AbsoluteUri : null;
    }

    /// <summary>The first letter (a whole text element, so Arabic and emoji are not split) for the initials fallback.</summary>
    public static string Initial(string? name)
    {
        var trimmed = name?.Trim();
        if (string.IsNullOrEmpty(trimmed))
            return "?";
        return StringInfo.GetNextTextElement(trimmed).ToUpperInvariant();
    }
}

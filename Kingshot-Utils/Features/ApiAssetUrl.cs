using Kingshot_Utils.MightPulse;

namespace Kingshot_Utils.Features;

/// <summary>
/// Image URLs from MightPulse come either absolute (avatars on a CDN) or root-relative ("/assets/icons/…",
/// served by the API host). This makes them usable in an &lt;img src&gt;, and drops anything that is not http(s).
/// </summary>
public static class ApiAssetUrl
{
    public static Uri Origin(MightPulseOptions options) =>
        Uri.TryCreate(options.BaseUrl, UriKind.Absolute, out var b)
            ? new Uri(b.GetLeftPart(UriPartial.Authority) + "/")
            : new Uri("https://api.mightpulse.com/");

    public static string? Resolve(string? url, Uri origin)
    {
        if (string.IsNullOrWhiteSpace(url))
            return null;
        url = url.Trim();

        if (url.StartsWith('/') && !url.StartsWith("//", StringComparison.Ordinal))
        {
            return new Uri(origin, url).AbsoluteUri;
        }

        return Uri.TryCreate(url, UriKind.Absolute, out var abs) && (abs.Scheme == Uri.UriSchemeHttps || abs.Scheme == Uri.UriSchemeHttp)
            ? abs.AbsoluteUri
            : null;
    }
}

namespace Kingshot_Utils.Features.ShareCards;

/// <summary>The absolute address a share button and a QR code carry.</summary>
public static class ShareLinks
{
    /// <summary>
    /// Keeps <paramref name="pageUrl"/> when it is already an http or https address; otherwise joins it, as a site path, to
    /// the request's origin. The scheme check matters: on Linux, <c>Uri.TryCreate("/players/7", UriKind.Absolute)</c>
    /// succeeds as the file path <c>file:///players/7</c>, which is what the live site shared and put in QR codes.
    /// </summary>
    public static string Absolute(string pageUrl, string scheme, string host, string pathBase)
    {
        if (Uri.TryCreate(pageUrl, UriKind.Absolute, out var abs)
            && (abs.Scheme == Uri.UriSchemeHttps || abs.Scheme == Uri.UriSchemeHttp)
            && !string.IsNullOrEmpty(abs.Host))
            return abs.AbsoluteUri;

        return $"{scheme}://{host}{pathBase}{(pageUrl.StartsWith('/') ? "" : "/")}{pageUrl}";
    }
}

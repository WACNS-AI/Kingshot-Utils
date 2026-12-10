using System.Net;
using Kingshot_Utils.Diagnostics;

namespace Kingshot_Utils.Features.Notifications.Push;

/// <summary>
/// Which endpoints and keys a browser may hand us (spec 6.8). This is what stops the server being used to send requests to arbitrary
/// hosts: https on port 443, a name (never an address) under one of the owner's allowed push services, and keys of the right sizes.
/// </summary>
public static class PushEndpointRules
{
    /// <summary>The parsed endpoint when it is acceptable, else null.</summary>
    public static Uri? Accept(string? endpoint, IEnumerable<string> allowedHosts, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(endpoint) || endpoint.Length > maxLength)
            return null;
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri))
            return null;
        if (uri.Scheme != Uri.UriSchemeHttps || uri.Port != 443 || !string.IsNullOrEmpty(uri.UserInfo) || uri.HostNameType != UriHostNameType.Dns)
            return null;
        var host = uri.Host.TrimEnd('.').ToLowerInvariant();
        if (IPAddress.TryParse(host.Trim('[', ']'), out _))
            return null;
        foreach (var allowed in allowedHosts)
        {
            var a = allowed.Trim().TrimStart('.').ToLowerInvariant();
            if (a.Length > 0 && (host == a || host.EndsWith("." + a, StringComparison.Ordinal)))
                return uri;
        }

        return null;
    }

    /// <summary>The browser's public key (an uncompressed P-256 point) and auth secret (16 bytes), both base64url.</summary>
    public static bool KeysAreValid(string? p256dh, string? auth)
    {
        var key = WebPushCrypto.FromBase64Url(p256dh);
        var secret = WebPushCrypto.FromBase64Url(auth);
        return key is { Length: WebPushCrypto.PublicKeyLength } && key[0] == 4 && secret is { Length: WebPushCrypto.AuthSecretLength };
    }

    private static string _lastHosts = "";

    /// <summary>Tells the log redaction which hosts are push services, whenever the owner's list changes.</summary>
    public static void SyncRedaction(IReadOnlyList<string> hosts)
    {
        var joined = string.Join('|', hosts);
        if (joined == _lastHosts)
            return;
        _lastHosts = joined;
        SensitivePaths.SetPushHosts(hosts);
    }

    /// <summary>A short label such as "Chrome on Android" from the user agent. Never the raw text, never the address.</summary>
    public static string? Label(string? userAgent)
    {
        if (string.IsNullOrWhiteSpace(userAgent))
            return null;
        var ua = userAgent;
        var browser = ua.Contains("Edg/", StringComparison.Ordinal) ? "Edge"
            : ua.Contains("OPR/", StringComparison.Ordinal) ? "Opera"
            : ua.Contains("SamsungBrowser", StringComparison.Ordinal) ? "Samsung Internet"
            : ua.Contains("Firefox/", StringComparison.Ordinal) || ua.Contains("FxiOS", StringComparison.Ordinal) ? "Firefox"
            : ua.Contains("Chrome/", StringComparison.Ordinal) || ua.Contains("CriOS", StringComparison.Ordinal) ? "Chrome"
            : ua.Contains("Safari/", StringComparison.Ordinal) ? "Safari"
            : null;
        var os = ua.Contains("Android", StringComparison.Ordinal) ? "Android"
            : ua.Contains("iPhone", StringComparison.Ordinal) ? "iPhone"
            : ua.Contains("iPad", StringComparison.Ordinal) ? "iPad"
            : ua.Contains("Windows", StringComparison.Ordinal) ? "Windows"
            : ua.Contains("Mac OS X", StringComparison.Ordinal) ? "macOS"
            : ua.Contains("CrOS", StringComparison.Ordinal) ? "ChromeOS"
            : ua.Contains("Linux", StringComparison.Ordinal) ? "Linux"
            : null;
        return (browser, os) switch
        {
            (not null, not null) => browser + " on " + os,
            (not null, null) => browser,
            (null, not null) => os,
            _ => null,
        };
    }
}

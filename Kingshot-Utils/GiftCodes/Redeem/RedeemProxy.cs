using System.Globalization;
using System.Net;

namespace Kingshot_Utils.GiftCodes.Redeem;

/// <summary>
/// One proxy the owner listed for gift-code redemption. Accepted forms, one per line: <c>scheme://host:port</c>,
/// <c>scheme://user:pass@host:port</c>, <c>host:port</c> and <c>host:port:user:pass</c> (the last two are HTTP). Schemes:
/// http, https (TLS to the proxy), socks4, socks4a and socks5.
/// </summary>
public sealed record RedeemProxy(string Scheme, string Host, int Port, string? User, string? Password)
{
    public static readonly IReadOnlyList<string> Schemes = ["http", "https", "socks4", "socks4a", "socks5"];

    public const int MaxLineLength = 300;

    public Uri Address => new($"{Scheme}://{(Host.Contains(':') ? "[" + Host + "]" : Host)}:{Port.ToString(CultureInfo.InvariantCulture)}");

    /// <summary>Scheme, host and port: what the admin page shows. Never the credentials.</summary>
    public string Label => Address.GetLeftPart(UriPartial.Authority);

    public IWebProxy ToWebProxy() => new FixedWebProxy(Address, User is null ? null : new NetworkCredential(User, Password ?? ""));

    public static bool TryParse(string? line, out RedeemProxy proxy)
    {
        proxy = null!;
        var text = line?.Trim();
        if (string.IsNullOrEmpty(text) || text.Length > MaxLineLength || text.Any(char.IsWhiteSpace))
            return false;

        if (!text.Contains("://", StringComparison.Ordinal))
        {
            // host:port or host:port:user:pass, as proxy sellers usually hand them out.
            var parts = text.Split(':');
            if (parts.Length is not (2 or 4) || !TryPort(parts[1], out var bare) || !ValidHost(parts[0]))
                return false;
            proxy =
                parts.Length == 4
                    ? new RedeemProxy("http", parts[0], bare, parts[2], parts[3])
                    : new RedeemProxy("http", parts[0], bare, null, null);
            return parts.Length == 2 || parts[2].Length > 0;
        }

        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri))
            return false;
        var scheme = uri.Scheme.ToLowerInvariant();
        if (
            !Schemes.Contains(scheme)
            || uri.Port <= 0
            || !ValidHost(uri.IdnHost)
            || uri.AbsolutePath is not ("" or "/")
            || uri.Query.Length > 0
        )
            return false;
        // An explicit port is required: the default for a socks scheme is not something the owner should have to guess.
        var authority = text[(text.IndexOf("://", StringComparison.Ordinal) + 3)..].TrimEnd('/');
        if (!authority[(authority.LastIndexOf('@') + 1)..].Contains(':'))
            return false;

        string? user = null,
            password = null;
        if (uri.UserInfo.Length > 0)
        {
            var colon = uri.UserInfo.IndexOf(':');
            user = Uri.UnescapeDataString(colon < 0 ? uri.UserInfo : uri.UserInfo[..colon]);
            password = colon < 0 ? null : Uri.UnescapeDataString(uri.UserInfo[(colon + 1)..]);
            if (user.Length == 0)
                return false;
        }

        proxy = new RedeemProxy(scheme, uri.IdnHost, uri.Port, user, password);
        return true;
    }

    /// <summary>The owner's text, one proxy per line; blank lines and lines starting with # are ignored.</summary>
    public static (List<RedeemProxy> Proxies, List<int> BadLines) ParseList(string? text)
    {
        var proxies = new List<RedeemProxy>();
        var bad = new List<int>();
        var lines = (text ?? "").Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            if (line.Length == 0 || line.StartsWith('#'))
                continue;
            if (TryParse(line, out var p))
            {
                if (!proxies.Any(x => x.Label == p.Label && x.User == p.User))
                    proxies.Add(p);
            }
            else
            {
                bad.Add(i + 1);
            }
        }

        return (proxies, bad);
    }

    private static bool TryPort(string s, out int port) =>
        int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out port) && port is >= 1 and <= 65535;

    private static bool ValidHost(string host) => host.Length is > 0 and <= 253 && Uri.CheckHostName(host) != UriHostNameType.Unknown;
}

/// <summary>Always this proxy, for every address: <see cref="WebProxy"/> would skip it for loopback hosts.</summary>
public sealed class FixedWebProxy(Uri address, ICredentials? credentials) : IWebProxy
{
    public ICredentials? Credentials { get; set; } = credentials;

    public Uri GetProxy(Uri destination) => address;

    public bool IsBypassed(Uri host) => false;
}

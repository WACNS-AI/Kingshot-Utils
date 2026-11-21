using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace Kingshot_Utils.GiftCodes.Redeem;

/// <summary>
/// One proxy for gift-code redemption. Accepted forms (the scheme may be left out; the importer's chosen type is used):
/// <c>scheme://user:pass@host:port</c>, <c>scheme://host:port</c>, <c>scheme://host:port:user:pass</c>,
/// <c>user:pass@host:port</c>, <c>host:port@user:pass</c>, <c>host:port</c>, <c>host:port:user:pass</c> and
/// <c>user:pass:host:port</c>. Schemes: http, https (TLS to the proxy), socks4, socks4a and socks5 (socks5h is read as
/// socks5).
/// </summary>
public sealed record RedeemProxy(string Scheme, string Host, int Port, string? User, string? Password)
{
    public static readonly IReadOnlyList<string> Schemes = ["http", "https", "socks4", "socks4a", "socks5"];

    public const int MaxLineLength = 300;

    public Uri Address => new($"{Scheme}://{(Host.Contains(':') ? "[" + Host + "]" : Host)}:{Port.ToString(CultureInfo.InvariantCulture)}");

    /// <summary>Scheme, host and port: what the admin page shows. Never the credentials.</summary>
    public string Label => Address.GetLeftPart(UriPartial.Authority);

    /// <summary>The one stored form: <c>scheme://user:pass@host:port</c> with the credentials escaped.</summary>
    public string Canonical =>
        User is null
            ? Label
            : $"{Scheme}://{Uri.EscapeDataString(User)}:{Uri.EscapeDataString(Password ?? "")}@{Label[(Scheme.Length + 3)..]}";

    /// <summary>A short stable id for the admin page's buttons; reveals nothing about the credentials.</summary>
    public string Id => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Canonical)))[..12];

    public IWebProxy ToWebProxy() => new FixedWebProxy(Address, User is null ? null : new NetworkCredential(User, Password ?? ""));

    /// <param name="defaultScheme">Used for a line without a scheme.</param>
    public static bool TryParse(string? line, out RedeemProxy proxy, string defaultScheme = "http")
    {
        proxy = null!;
        var text = line?.Trim();
        if (string.IsNullOrEmpty(text) || text.Length > MaxLineLength || text.Any(char.IsWhiteSpace))
            return false;

        var scheme = NormalScheme(defaultScheme);
        var sep = text.IndexOf("://", StringComparison.Ordinal);
        if (sep >= 0)
        {
            scheme = NormalScheme(text[..sep]);
            text = text[(sep + 3)..].TrimEnd('/');
        }

        if (scheme is null || text.Length == 0)
            return false;

        string? user = null,
            password = null;
        string host;
        int port;
        var at = text.LastIndexOf('@');
        if (at >= 0)
        {
            // user:pass@host:port, or host:port@user:pass.
            var left = text[..at];
            var right = text[(at + 1)..];
            if (TryHostPort(right, out host, out port) && TryCredentials(left, out user, out password)) { }
            else if (TryHostPort(left, out host, out port) && TryCredentials(right, out user, out password)) { }
            else
                return false;
        }
        else if (TryHostPort(text, out host, out port)) { }
        else
        {
            // host:port:user:pass, or user:pass:host:port.
            var parts = text.Split(':');
            if (parts.Length != 4)
                return false;
            if (TryPort(parts[1], out port) && ValidHost(parts[0]) && parts[2].Length > 0)
                (host, user, password) = (parts[0], Unescape(parts[2]), Unescape(parts[3]));
            else if (TryPort(parts[3], out port) && ValidHost(parts[2]) && parts[0].Length > 0)
                (host, user, password) = (parts[2], Unescape(parts[0]), Unescape(parts[1]));
            else
                return false;
        }

        proxy = new RedeemProxy(scheme, host.ToLowerInvariant(), port, user, password);
        return true;
    }

    /// <summary>
    /// The owner's text: proxies separated by new lines, spaces, commas or semicolons. Lines starting with # are ignored,
    /// and a proxy listed twice is kept once.
    /// </summary>
    public static (List<RedeemProxy> Proxies, List<string> Unreadable) ParseList(string? text, string defaultScheme = "http")
    {
        var proxies = new List<RedeemProxy>();
        var bad = new List<string>();
        foreach (var raw in (text ?? "").Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
                continue;
            foreach (var item in line.Split([' ', '\t', ',', ';', '\r'], StringSplitOptions.RemoveEmptyEntries))
            {
                if (TryParse(item, out var p, defaultScheme))
                {
                    if (!proxies.Any(x => x.Canonical == p.Canonical))
                        proxies.Add(p);
                }
                else
                {
                    bad.Add(item.Length > 60 ? item[..60] + "…" : item);
                }
            }
        }

        return (proxies, bad);
    }

    private static string? NormalScheme(string s)
    {
        var lower = s.Trim().ToLowerInvariant();
        if (lower == "socks5h")
            lower = "socks5";
        return Schemes.Contains(lower) ? lower : null;
    }

    private static bool TryHostPort(string s, out string host, out int port)
    {
        host = "";
        port = 0;
        string portText;
        if (s.StartsWith('['))
        {
            var close = s.IndexOf("]:", StringComparison.Ordinal);
            if (close < 0)
                return false;
            host = s[1..close];
            portText = s[(close + 2)..];
        }
        else
        {
            var colon = s.IndexOf(':');
            if (colon < 0 || colon != s.LastIndexOf(':'))
                return false;
            host = s[..colon];
            portText = s[(colon + 1)..];
        }

        return TryPort(portText, out port) && ValidHost(host);
    }

    private static bool TryCredentials(string s, out string? user, out string? password)
    {
        var colon = s.IndexOf(':');
        user = Unescape(colon < 0 ? s : s[..colon]);
        password = colon < 0 ? null : Unescape(s[(colon + 1)..]);
        return user.Length > 0;
    }

    private static string Unescape(string s) => Uri.UnescapeDataString(s);

    private static bool TryPort(string s, out int port) =>
        int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out port) && port is >= 1 and <= 65535;

    private static bool ValidHost(string host) =>
        host.Length is > 0 and <= 253 && Uri.CheckHostName(host) is UriHostNameType.Dns or UriHostNameType.IPv4 or UriHostNameType.IPv6;
}

/// <summary>Always this proxy, for every address: <see cref="WebProxy"/> would skip it for loopback hosts.</summary>
public sealed class FixedWebProxy(Uri address, ICredentials? credentials) : IWebProxy
{
    public ICredentials? Credentials { get; set; } = credentials;

    public Uri GetProxy(Uri destination) => address;

    public bool IsBypassed(Uri host) => false;
}

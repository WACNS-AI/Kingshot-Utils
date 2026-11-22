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
    /// The owner's text or file: proxies separated by new lines, spaces, commas or semicolons, or a CSV table. A CSV
    /// table may start with a header naming its columns (host or ip, port, username, password, type), or have none:
    /// a row is then read as <c>host,port</c>, <c>host,port,user,pass</c> or <c>user,pass,host,port</c>, with an optional
    /// type first or last. Lines starting with # are ignored, and a proxy listed twice is kept once.
    /// </summary>
    public static (List<RedeemProxy> Proxies, List<string> Unreadable) ParseList(string? text, string defaultScheme = "http")
    {
        var proxies = new List<RedeemProxy>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var bad = new List<string>();
        CsvColumns? columns = null;
        var first = true;
        foreach (var raw in (text ?? "").Split('\n'))
        {
            var line = raw.Trim().TrimStart('﻿');
            if (line.Length == 0 || line.StartsWith('#'))
                continue;
            if (first)
            {
                first = false;
                columns = CsvColumns.FromHeader(line);
                if (columns is not null)
                    continue;
            }

            if (columns is not null)
            {
                // A line that is not a row of the table may still be a proxy on its own (pasted text after a file).
                if (columns.TryRead(SplitCsv(line, columns.Delimiter), defaultScheme, out var p) || TryParse(line, out p, defaultScheme))
                    Add(p);
                else
                    bad.Add(Short(line));
                continue;
            }

            // A plain list first: every piece a proxy on its own. Otherwise the line is one CSV row.
            var items = line.Split([' ', '\t', ',', ';'], StringSplitOptions.RemoveEmptyEntries);
            var read = new List<RedeemProxy>(items.Length);
            foreach (var item in items)
            {
                if (!TryParse(item, out var p, defaultScheme))
                    break;
                read.Add(p);
            }

            if (read.Count == items.Length)
            {
                read.ForEach(Add);
                continue;
            }

            var delimiter = Delimiter(line);
            if (delimiter is { } d && TryReadRow(SplitCsv(line, d), defaultScheme, out var row))
                Add(row);
            else if (delimiter is not null || items.Length == 1)
                bad.Add(Short(line));
            else
            {
                // Proxies separated by spaces, some of them unreadable.
                foreach (var item in items)
                {
                    if (TryParse(item, out var p, defaultScheme))
                        Add(p);
                    else
                        bad.Add(Short(item));
                }
            }
        }

        return (proxies, bad);

        void Add(RedeemProxy p)
        {
            if (seen.Add(p.Canonical))
                proxies.Add(p);
        }
    }

    /// <summary>
    /// Several sources (a downloaded list, an uploaded file, pasted text), each read on its own by
    /// <see cref="ParseList"/> so each can be a CSV table with its own header; a proxy found twice is kept once.
    /// </summary>
    public static (List<RedeemProxy> Proxies, List<string> Unreadable) ParseLists(IEnumerable<string?> texts, string defaultScheme = "http")
    {
        var proxies = new List<RedeemProxy>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var bad = new List<string>();
        foreach (var text in texts)
        {
            var (read, unreadable) = ParseList(text, defaultScheme);
            proxies.AddRange(read.Where(p => seen.Add(p.Canonical)));
            bad.AddRange(unreadable);
        }

        return (proxies, bad);
    }

    private static string Short(string s) => s.Length > 60 ? s[..60] + "…" : s;

    private static char? Delimiter(string line) =>
        line.Contains('\t') ? '\t'
        : line.Contains(';') ? ';'
        : line.Contains(',') ? ','
        : null;

    /// <summary>One CSV line into its cells; a cell may be quoted, with "" for a quote inside it.</summary>
    private static List<string> SplitCsv(string line, char delimiter)
    {
        var cells = new List<string>();
        var cell = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < line.Length && line[i + 1] == '"')
                {
                    cell.Append('"');
                    i++;
                }
                else if (c == '"')
                    quoted = false;
                else
                    cell.Append(c);
            }
            else if (c == '"')
                quoted = true;
            else if (c == delimiter)
            {
                cells.Add(cell.ToString().Trim());
                cell.Clear();
            }
            else
                cell.Append(c);
        }

        cells.Add(cell.ToString().Trim());
        return cells;
    }

    /// <summary>A CSV row without a header: <c>[type,]host,port[,user,pass][,type]</c> or <c>[type,]user,pass,host,port</c>.</summary>
    private static bool TryReadRow(List<string> cells, string defaultScheme, out RedeemProxy proxy)
    {
        proxy = null!;
        var scheme = defaultScheme;
        if (cells.Count > 1 && NormalScheme(cells[0]) is { } lead)
        {
            scheme = lead;
            cells = cells[1..];
        }
        else if (cells.Count > 2 && NormalScheme(cells[^1]) is { } last)
        {
            scheme = last;
            cells = cells[..^1];
        }

        return cells.Count switch
        {
            1 => TryParse(cells[0], out proxy, scheme),
            2 => Build(scheme, cells[0], cells[1], null, null, out proxy),
            4 => Build(scheme, cells[0], cells[1], cells[2], cells[3], out proxy)
                || Build(scheme, cells[2], cells[3], cells[0], cells[1], out proxy),
            _ => false,
        };
    }

    private static bool Build(string scheme, string host, string portText, string? user, string? password, out RedeemProxy proxy)
    {
        proxy = null!;
        host = host.Trim().Trim('[', ']');
        if (!TryPort(portText.Trim(), out var port) || !ValidHost(host))
            return false;
        user = string.IsNullOrEmpty(user) ? null : user;
        proxy = new RedeemProxy(scheme, host.ToLowerInvariant(), port, user, user is null ? null : password ?? "");
        return true;
    }

    /// <summary>The columns a CSV header names.</summary>
    private sealed class CsvColumns
    {
        private static readonly string[] HostNames =
        [
            "host",
            "ip",
            "ipaddress",
            "address",
            "proxyaddress",
            "proxyhost",
            "proxyip",
            "server",
            "hostname",
        ];
        private static readonly string[] PortNames = ["port", "proxyport"];
        private static readonly string[] UserNames = ["user", "username", "login", "proxyuser", "proxyusername", "proxylogin"];
        private static readonly string[] PasswordNames = ["pass", "password", "proxypass", "proxypassword", "pwd"];
        private static readonly string[] TypeNames = ["type", "scheme", "protocol", "proxytype", "proxyprotocol"];
        private static readonly string[] ProxyNames = ["proxy", "url", "proxyurl", "line"];

        public char Delimiter { get; private init; }
        private int Host { get; init; } = -1;
        private int Port { get; init; } = -1;
        private int User { get; init; } = -1;
        private int Password { get; init; } = -1;
        private int Type { get; init; } = -1;
        private int Proxy { get; init; } = -1;

        public static CsvColumns? FromHeader(string line)
        {
            var delimiter = RedeemProxy.Delimiter(line) ?? ',';
            var names = SplitCsv(line, delimiter)
                .Select(n => new string(n.ToLowerInvariant().Where(char.IsAsciiLetterOrDigit).ToArray()))
                .ToList();
            var c = new CsvColumns
            {
                Delimiter = delimiter,
                Host = names.FindIndex(HostNames.Contains),
                Port = names.FindIndex(PortNames.Contains),
                User = names.FindIndex(UserNames.Contains),
                Password = names.FindIndex(PasswordNames.Contains),
                Type = names.FindIndex(TypeNames.Contains),
                Proxy = names.FindIndex(ProxyNames.Contains),
            };
            return (c.Host >= 0 && c.Port >= 0) || c.Proxy >= 0 ? c : null;
        }

        public bool TryRead(List<string> cells, string defaultScheme, out RedeemProxy proxy)
        {
            proxy = null!;
            string? Cell(int i) => i >= 0 && i < cells.Count && cells[i].Length > 0 ? cells[i] : null;
            var scheme = Cell(Type) is { } t ? NormalScheme(t) ?? defaultScheme : defaultScheme;
            var user = Cell(User);
            var password = Cell(Password);
            if (Cell(Host) is { } host && Cell(Port) is { } port)
                return Build(scheme, host, port, user, password, out proxy);
            if (Cell(Proxy) is not { } line || !TryParse(line, out proxy, scheme))
                return false;
            if (proxy.User is null && user is not null)
                proxy = proxy with { User = user, Password = password ?? "" };
            return true;
        }
    }

    private static string? NormalScheme(string s)
    {
        var lower = s.Trim().ToLowerInvariant();
        if (lower is "socks5h" or "socks")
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

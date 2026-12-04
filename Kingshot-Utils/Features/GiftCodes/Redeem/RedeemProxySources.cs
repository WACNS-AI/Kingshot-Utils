using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Kingshot_Utils.Features.GiftCodes.Redeem;

/// <summary>What one list address gave an import: how many lines it had, or why it could not be read.</summary>
public sealed record ProxySourceRead(string Url, int Lines, string? Error);

/// <summary>
/// Downloads proxy lists from addresses the owner gives (a free list such as ProxyScrape's
/// <c>.../get?request=display_proxies&amp;proxy_format=protocolipport&amp;format=text</c>, a raw GitHub file, ...). Each
/// answer is read like a pasted list or an uploaded file. Only public addresses are reached: the client refuses to
/// connect to loopback, private or link-local addresses, so a list address cannot read the server's own network.
/// </summary>
public sealed class RedeemProxySources(IHttpClientFactory http, ILogger<RedeemProxySources>? logger = null)
{
    public const string ClientName = "proxy-lists";
    public const int MaxSources = 10;
    public const int MaxUrlLength = 1000;

    /// <summary>
    /// The owner's addresses, one per line (or separated by spaces): http or https only, at most
    /// <see cref="MaxSources"/>. A repeated address is kept once. False when any address is not one.
    /// </summary>
    public static bool TryParseUrls(string? text, out List<string> urls)
    {
        urls = [];
        foreach (var raw in (text ?? "").Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (
                raw.Length > MaxUrlLength
                || !Uri.TryCreate(raw, UriKind.Absolute, out var uri)
                || uri.Scheme is not ("http" or "https")
                || !string.IsNullOrEmpty(uri.UserInfo)
            )
                return false;
            if (!urls.Contains(uri.AbsoluteUri, StringComparer.Ordinal))
                urls.Add(uri.AbsoluteUri);
        }

        return urls.Count <= MaxSources;
    }

    /// <summary>
    /// Downloads every address, one after another: one text per list that could be read, to be parsed on its own (each
    /// list may be a CSV table with its own header). All lists together stop at <paramref name="maxChars"/>: a list
    /// that would pass it is reported as too big and left out.
    /// </summary>
    public async Task<(List<string> Texts, List<ProxySourceRead> Reads)> FetchAsync(
        IReadOnlyList<string> urls,
        int seconds,
        int maxChars,
        CancellationToken stop
    )
    {
        var texts = new List<string>(urls.Count);
        var used = 0;
        var reads = new List<ProxySourceRead>(urls.Count);
        foreach (var url in urls)
        {
            if (stop.IsCancellationRequested)
            {
                reads.Add(new ProxySourceRead(url, 0, "stopped"));
                continue;
            }

            var (body, error) = await FetchOneAsync(url, seconds, maxChars - used, stop).ConfigureAwait(false);
            if (body is null)
            {
                reads.Add(new ProxySourceRead(url, 0, error));
                continue;
            }

            var lines = body.Split('\n').Count(l => l.Trim().Length > 0);
            texts.Add(body);
            used += body.Length;
            reads.Add(new ProxySourceRead(url, lines, lines == 0 ? "empty" : null));
        }

        return (texts, reads);
    }

    private async Task<(string? Body, string? Error)> FetchOneAsync(string url, int seconds, int maxChars, CancellationToken stop)
    {
        if (maxChars <= 0)
            return (null, "too-big");
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(stop);
            cts.CancelAfter(TimeSpan.FromSeconds(Math.Max(1, seconds)));
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.Accept.ParseAdd("text/plain, text/csv, */*;q=0.5");
            using var resp = await http.CreateClient(ClientName)
                .SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token)
                .ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
                return (null, "HTTP " + (int)resp.StatusCode);
            if (resp.Content.Headers.ContentLength > maxChars * 4L)
                return (null, "too-big");

            await using var stream = await resp.Content.ReadAsStreamAsync(cts.Token).ConfigureAwait(false);
            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            var body = new StringBuilder();
            var chunk = new char[16 * 1024];
            int read;
            while ((read = await reader.ReadAsync(chunk, cts.Token).ConfigureAwait(false)) > 0)
            {
                body.Append(chunk, 0, read);
                if (body.Length > maxChars)
                    return (null, "too-big");
            }

            var text = body.ToString();
            // A binary answer (an image, an archive) is not a list.
            return text.Contains('\0', StringComparison.Ordinal)
                ? (null, "not-text")
                : (text.Replace("\r", "", StringComparison.Ordinal), null);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            return (null, "stopped");
        }
        catch (OperationCanceledException)
        {
            return (null, "timeout");
        }
        catch (HttpRequestException ex) when (ex.InnerException is BlockedAddressException)
        {
            return (null, "blocked");
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or DecoderFallbackException)
        {
            logger?.LogInformation(ex, "Fetching proxy list {Host} failed", new Uri(url).Host);
            return (null, ex.Message.Length > 120 ? ex.Message[..120] : ex.Message);
        }
    }

    /// <summary>The handler for <see cref="ClientName"/>: connects only to public addresses, checked after DNS.</summary>
    public static SocketsHttpHandler PublicOnlyHandler() =>
        new()
        {
            // No HTTP_PROXY/HTTPS_PROXY: the check below must see the list host itself (and each redirect's), not a proxy.
            UseProxy = false,
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = 5,
            AutomaticDecompression = DecompressionMethods.All,
            ConnectCallback = async (context, ct) =>
            {
                var addresses = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, ct).ConfigureAwait(false);
                return await ConnectAnyAsync(PublicAddresses(addresses), context.DnsEndPoint.Port, ct).ConfigureAwait(false);
            },
        };

    /// <summary>The public addresses among <paramref name="addresses"/>, in DNS order; none means the host is refused.</summary>
    public static IReadOnlyList<IPAddress> PublicAddresses(IEnumerable<IPAddress> addresses)
    {
        var allowed = addresses.Where(IsPublic).ToList();
        return allowed.Count > 0 ? allowed : throw new BlockedAddressException();
    }

    /// <summary>
    /// Tries each address in turn until one connects (an unreachable IPv6 address should not hide a working IPv4 one),
    /// within the caller's deadline; throws the last failure when none does.
    /// </summary>
    public static async Task<Stream> ConnectAnyAsync(IReadOnlyList<IPAddress> addresses, int port, CancellationToken ct)
    {
        Exception? last = null;
        foreach (var address in addresses)
        {
            ct.ThrowIfCancellationRequested();
            var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(new IPEndPoint(address, port), ct).ConfigureAwait(false);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch (Exception ex) when (ex is SocketException or IOException)
            {
                socket.Dispose();
                last = ex;
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }

        throw last ?? new BlockedAddressException();
    }

    /// <summary>False for loopback, private, link-local, carrier-grade NAT, multicast and unspecified addresses.</summary>
    public static bool IsPublic(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
            address = address.MapToIPv4();
        if (IPAddress.IsLoopback(address) || address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any))
            return false;
        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = address.GetAddressBytes();
            return !(
                b[0] is 0 or 10 or 127 or >= 224
                || (b[0] == 100 && b[1] is >= 64 and <= 127)
                || (b[0] == 169 && b[1] == 254)
                || (b[0] == 172 && b[1] is >= 16 and <= 31)
                || (b[0] == 192 && b[1] == 168)
            );
        }

        var v6 = address.GetAddressBytes();
        return !(
            address.IsIPv6LinkLocal || address.IsIPv6SiteLocal || address.IsIPv6Multicast || (v6[0] & 0xFE) == 0xFC // unique local fc00::/7
        );
    }

    private sealed class BlockedAddressException() : IOException("not a public address");
}

using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Kingshot_Utils.Features.GiftCodes.Redeem;
using Kingshot_Utils.Secrets;
using Kingshot_Utils.Settings;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.GiftCodes;

public class RedeemProxyTests
{
    [Theory]
    [InlineData("socks5://user:p%40ss@203.0.113.7:1080", "socks5://203.0.113.7:1080", "user", "p@ss")]
    [InlineData("SOCKS5://203.0.113.7:1080", "socks5://203.0.113.7:1080", null, null)]
    [InlineData("socks4a://proxy.example.com:1080", "socks4a://proxy.example.com:1080", null, null)]
    [InlineData("http://203.0.113.8:3128", "http://203.0.113.8:3128", null, null)]
    [InlineData("https://u:Zq9w@proxy.example.com:8443/", "https://proxy.example.com:8443", "u", "Zq9w")]
    [InlineData("203.0.113.9:8000", "http://203.0.113.9:8000", null, null)]
    [InlineData("203.0.113.9:8000:alice:secret", "http://203.0.113.9:8000", "alice", "secret")]
    [InlineData("alice:secret:203.0.113.9:8000", "http://203.0.113.9:8000", "alice", "secret")]
    [InlineData("alice:secret@203.0.113.9:8000", "http://203.0.113.9:8000", "alice", "secret")]
    [InlineData("203.0.113.9:8000@alice:secret", "http://203.0.113.9:8000", "alice", "secret")]
    [InlineData("socks5://203.0.113.9:8000:alice:secret", "socks5://203.0.113.9:8000", "alice", "secret")]
    [InlineData("socks5h://alice:secret@Proxy.Example.com:1080", "socks5://proxy.example.com:1080", "alice", "secret")]
    public void Accepted_forms(string line, string label, string? user, string? password)
    {
        Assert.True(RedeemProxy.TryParse(line, out var p));
        Assert.Equal(label, p.Label);
        Assert.Equal((user, password), (p.User, p.Password));
        Assert.DoesNotContain(password ?? "\0", p.Label, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("socks5://203.0.113.7")] // no port
    [InlineData("ftp://203.0.113.7:21")]
    [InlineData("http://203.0.113.7:3128/path")]
    [InlineData("203.0.113.9")]
    [InlineData("203.0.113.9:99999")]
    [InlineData("203.0.113.9:8000:alice")]
    [InlineData("socks5://203.0.113.7:1080 extra")]
    public void Rejected_forms(string line) => Assert.False(RedeemProxy.TryParse(line, out _));

    [Theory]
    [InlineData("http://proxy.example:80")]
    [InlineData("https://alice:secret@[2001:db8::1]:443")]
    public void Explicit_default_ports_survive_canonical_storage(string line)
    {
        Assert.True(RedeemProxy.TryParse(line, out var proxy));
        Assert.Equal(line, proxy.Canonical);
        Assert.Equal(proxy, Assert.Single(RedeemProxy.ParseList(proxy.Canonical).Proxies));
    }

    [Theory]
    [InlineData("abc,def")]
    [InlineData("abc;def")]
    [InlineData("123,def")]
    public void Stored_proxy_urls_keep_literal_credential_delimiters(string password)
    {
        var protector = new SecretProtector(new Microsoft.AspNetCore.DataProtection.EphemeralDataProtectionProvider());
        var settings = new SiteSettings
        {
            GiftRedeemProxiesProtected = protector.Protect(SecretPurposes.GiftRedeemProxies, $"http://alice:{password}@proxy.example:8080"),
        };
        var proxy = Assert.Single(RedeemExits.StoredProxies(protector, settings));
        Assert.Equal(("alice", password), (proxy.User, proxy.Password));
    }

    [Theory]
    [InlineData(',')]
    [InlineData(';')]
    [InlineData('\t')]
    public void Partially_malformed_lists_keep_valid_proxies(char delimiter)
    {
        var (proxies, bad) = RedeemProxy.ParseList($"203.0.113.7:8080{delimiter}invalid{delimiter}203.0.113.8:8080");

        Assert.Equal(["http://203.0.113.7:8080", "http://203.0.113.8:8080"], proxies.Select(p => p.Canonical));
        Assert.Equal(["invalid"], bad);
    }

    [Theory]
    [InlineData("host,port,user,pass\nproxy.example,8080,alice,")]
    [InlineData("proxy,user,pass\nproxy.example:8080,alice,")]
    [InlineData("proxy.example,8080,alice,")]
    public void Csv_rejects_credentials_that_cannot_be_reloaded(string prefix)
    {
        var (proxies, bad) = RedeemProxy.ParseList(prefix + new string('a', 300));

        Assert.Empty(proxies);
        Assert.Single(bad);
    }

    [Fact]
    public void A_proxy_without_a_scheme_takes_the_chosen_type_and_every_form_stores_the_same()
    {
        var (proxies, bad) = RedeemProxy.ParseList(
            "95.164.150.182:50101:alice:M9m\nalice:M9m@95.164.150.182:50101, socks5://alice:M9m@95.164.150.182:50101;10.0.0.1:1080",
            "socks5"
        );

        Assert.Empty(bad);
        Assert.Equal(["socks5://alice:M9m@95.164.150.182:50101", "socks5://10.0.0.1:1080"], proxies.Select(p => p.Canonical));
        Assert.Equal(12, proxies[0].Id.Length);
        Assert.NotEqual(proxies[0].Id, proxies[1].Id);
    }

    [Fact]
    public async Task The_checker_reaches_the_check_address_through_the_proxy_and_reports_dead_ones()
    {
        await using var socks = new FakeSocks5Proxy("alice", "s3cret");
        var checker = new RedeemProxyChecker(TimeProvider.System);
        Assert.True(RedeemProxy.TryParse($"socks5://alice:s3cret@127.0.0.1:{socks.Port}", out var good));
        Assert.True(RedeemProxy.TryParse($"socks5://127.0.0.1:{ClosedPort()}", out var dead));

        var ok = await checker.CheckAsync(good, "http://kingshot-giftcode.test/", TimeSpan.FromSeconds(10), CancellationToken.None);
        var bad = await checker.CheckAsync(dead, "http://kingshot-giftcode.test/", TimeSpan.FromSeconds(10), CancellationToken.None);

        Assert.True(ok.Ok, ok.Message);
        Assert.Equal("HTTP 200", ok.Message);
        Assert.NotNull(ok.LatencyMs);
        Assert.StartsWith("GET / ", socks.Request, StringComparison.Ordinal);
        Assert.False(bad.Ok);
        Assert.Equal(good.Id, ok.Id);
    }

    [Fact]
    public void List_skips_comments_blank_lines_and_duplicates_and_reports_bad_lines()
    {
        var (proxies, bad) = RedeemProxy.ParseList(
            "# mine\nsocks5://203.0.113.7:1080\n\nsocks5://203.0.113.7:1080\nnot a proxy\n203.0.113.9:8000\n"
        );

        Assert.Equal(["socks5://203.0.113.7:1080", "http://203.0.113.9:8000"], proxies.Select(p => p.Label));
        Assert.Equal(["not", "a", "proxy"], bad);
    }

    [Fact]
    public void A_csv_table_with_a_header_is_read_by_its_column_names()
    {
        var (proxies, bad) = RedeemProxy.ParseList(
            "\uFEFFProxy Address,Port,Username,Password,Type\n"
                + "203.0.113.7,1080,alice,\"Pa,ss\",SOCKS5\n"
                + "203.0.113.8,3128,,,\n"
                + "203.0.113.9,not-a-port,bob,x,http\n",
            "http"
        );

        Assert.Equal(["socks5://203.0.113.7:1080", "http://203.0.113.8:3128"], proxies.Select(p => p.Label));
        Assert.Equal(("alice", "Pa,ss"), (proxies[0].User, proxies[0].Password));
        Assert.Null(proxies[1].User);
        Assert.Single(bad);
    }

    [Fact]
    public void A_csv_header_may_name_one_proxy_column_and_separate_logins()
    {
        var (proxies, bad) = RedeemProxy.ParseList("proxy;user;pass\nsocks5://203.0.113.7:1080;alice;Hunter22\n203.0.113.8:8080;;\n");

        Assert.Empty(bad);
        Assert.Equal(["socks5://203.0.113.7:1080", "http://203.0.113.8:8080"], proxies.Select(p => p.Label));
        Assert.Equal(("alice", "Hunter22"), (proxies[0].User, proxies[0].Password));
    }

    [Fact]
    public void Csv_rows_without_a_header_are_read_by_their_shape()
    {
        var (proxies, bad) = RedeemProxy.ParseList(
            "203.0.113.7,1080,alice,Hunter22\n"
                + "socks5,203.0.113.8,1080\n"
                + "bob,Tr0ub4dor,203.0.113.9,8000\n"
                + "203.0.113.10\t3128\tcarol\tSecret1\tsocks4\n"
                + "203.0.113.11:8080,203.0.113.12:8080\n"
                + "203.0.113.13,1080,only-three\n",
            "http"
        );

        Assert.Equal(
            [
                "http://203.0.113.7:1080",
                "socks5://203.0.113.8:1080",
                "http://203.0.113.9:8000",
                "socks4://203.0.113.10:3128",
                "http://203.0.113.11:8080",
                "http://203.0.113.12:8080",
            ],
            proxies.Select(p => p.Label)
        );
        Assert.Equal(("bob", "Tr0ub4dor"), (proxies[2].User, proxies[2].Password));
        Assert.Equal(["203.0.113.13,1080,only-three"], bad);
    }

    [Fact]
    public void A_list_of_tens_of_thousands_of_lines_parses_quickly()
    {
        var text = string.Join("\n", Enumerable.Range(0, 40_000).Select(i => $"10.{i / 65536}.{i / 256 % 256}.{i % 256}:8080:u{i}:p{i}"));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var (proxies, bad) = RedeemProxy.ParseList(text + "\n" + text);

        Assert.Equal(40_000, proxies.Count);
        Assert.Empty(bad);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), $"took {watch.Elapsed}");
    }

    [Fact]
    public void Exits_are_the_direct_connection_and_every_stored_proxy()
    {
        var (exits, s) = Exits("socks5://203.0.113.7:1080\nhttp://203.0.113.8:3128");

        Assert.Equal(["direct", "socks5://203.0.113.7:1080", "http://203.0.113.8:3128"], exits.All(s).Select(e => e.Label));
        Assert.Equal(
            ["socks5://203.0.113.7:1080", "http://203.0.113.8:3128"],
            exits.All(s with { GiftRedeemUseDirect = false }).Select(e => e.Label)
        );
        Assert.Equal(["direct"], exits.All(s with { GiftRedeemProxiesProtected = null, GiftRedeemUseDirect = false }).Select(e => e.Label));
    }

    [Fact]
    public async Task Exits_take_turns_and_a_cooling_exit_is_skipped()
    {
        var (exits, s) = Exits("socks5://203.0.113.7:1080");
        var direct = (await exits.NextAsync(s, CancellationToken.None))!;
        var proxy = (await exits.NextAsync(s, CancellationToken.None))!;
        Assert.Equal(("direct", "socks5://203.0.113.7:1080"), (direct.Label, proxy.Label));

        exits.Release(direct);
        exits.Release(proxy);
        exits.CoolDown(proxy, s);
        Assert.Equal("direct", (await exits.NextAsync(s, CancellationToken.None))!.Label);
        exits.Release(direct);
        Assert.Equal("direct", (await exits.NextAsync(s, CancellationToken.None))!.Label);
        exits.Release(direct);
        Assert.Null(exits.ReadyAtUtc(s));

        exits.CoolDown(direct, s);
        Assert.Null(await exits.NextAsync(s, CancellationToken.None));
        Assert.True(exits.ReadyAtUtc(s) is { } at && at < DateTime.UtcNow.AddMinutes(11));

        exits.ClearCoolDowns();
        Assert.NotNull(await exits.NextAsync(s, CancellationToken.None));
    }

    // ------------------------------------------------------------------ real traffic --

    [Fact]
    public async Task Redeems_through_a_socks5_proxy_with_credentials()
    {
        await using var socks = new FakeSocks5Proxy("alice", "s3cret");
        using var env = new RedeemEnv();
        var s = await ProxyOnlyAsync(env, $"socks5://alice:s3cret@127.0.0.1:{socks.Port}");
        var exit = Assert.Single(env.Get<IRedeemExits>().All(s));

        var answer = await new CenturyGamesRedeemer(
            env.Get<IHttpClientFactory>(),
            env.Get<ISiteSettingsService>(),
            TimeProvider.System
        ).RedeemAsync("123456789", 1241, "VIP777", exit, CancellationToken.None);

        Assert.Equal(RedeemOutcome.Success, answer.Outcome);
        Assert.False(answer.ExitProblem);
        Assert.Equal(("alice", "s3cret"), socks.Credentials);
        Assert.Contains("cdk=VIP777", socks.Request);
    }

    [Fact]
    public async Task Redeems_through_an_http_proxy()
    {
        await using var proxy = new FakeHttpProxy();
        using var env = new RedeemEnv();
        var s = await ProxyOnlyAsync(env, $"127.0.0.1:{proxy.Port}");
        var exit = Assert.Single(env.Get<IRedeemExits>().All(s));

        var answer = await new CenturyGamesRedeemer(
            env.Get<IHttpClientFactory>(),
            env.Get<ISiteSettingsService>(),
            TimeProvider.System
        ).RedeemAsync("123456789", 1241, "VIP777", exit, CancellationToken.None);

        Assert.Equal(RedeemOutcome.Success, answer.Outcome);
        // A proxied plain-HTTP request names the full target URL in its request line.
        Assert.StartsWith($"POST {Target}", proxy.Request, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("socks5")]
    [InlineData("http")]
    [InlineData("https")]
    public async Task A_dead_proxy_is_an_exit_problem_not_the_players_failure(string scheme)
    {
        using var env = new RedeemEnv();
        var s = await ProxyOnlyAsync(env, $"{scheme}://127.0.0.1:{ClosedPort()}");
        var exit = Assert.Single(env.Get<IRedeemExits>().All(s));

        var answer = await new CenturyGamesRedeemer(
            env.Get<IHttpClientFactory>(),
            env.Get<ISiteSettingsService>(),
            TimeProvider.System
        ).RedeemAsync("123456789", 1241, "VIP777", exit, CancellationToken.None);

        Assert.Equal(RedeemOutcome.Failed, answer.Outcome);
        Assert.True(answer.ExitProblem, answer.Message);
    }

    // ------------------------------------------------------------------ helpers --

    /// <summary>Plain HTTP so the fake proxies can answer as the game; the admin form only accepts https.</summary>
    private const string Target = "http://kingshot-giftcode.test/api/gift_code";

    private static (RedeemExits Exits, SiteSettings Settings) Exits(string proxies)
    {
        var protector = new SecretProtector(new Microsoft.AspNetCore.DataProtection.EphemeralDataProtectionProvider());
        var s = new SiteSettings { GiftRedeemProxiesProtected = protector.Protect(SecretPurposes.GiftRedeemProxies, proxies) };
        return (new RedeemExits(protector, new NoWaitPacer(), TimeProvider.System), s);
    }

    private static async Task<SiteSettings> ProxyOnlyAsync(RedeemEnv env, string proxy)
    {
        var protector = env.Get<ISecretProtector>();
        await env.Configure(x =>
            x with
            {
                GiftRedeemEndpoint = Target,
                GiftRedeemUseDirect = false,
                GiftRedeemProxiesProtected = protector.Protect(SecretPurposes.GiftRedeemProxies, proxy),
            }
        );
        return await env.Get<ISiteSettingsService>().GetAsync();
    }

    private static int ClosedPort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    private const string GameAnswer = """{"code":0,"msg":"SUCCESS","err_code":20000}""";

    /// <summary>Reads one HTTP request (head and Content-Length body) and answers it as the game would.</summary>
    internal static async Task<string> AnswerHttpAsync(Stream stream, CancellationToken ct)
    {
        var buffer = new MemoryStream();
        var chunk = new byte[4096];
        string text;
        while (true)
        {
            var n = await stream.ReadAsync(chunk, ct);
            if (n == 0)
                return Encoding.ASCII.GetString(buffer.ToArray());
            buffer.Write(chunk, 0, n);
            text = Encoding.ASCII.GetString(buffer.ToArray());
            var end = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
            if (end < 0)
                continue;
            var length = text[..end]
                .Split("\r\n")
                .Where(h => h.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                .Select(h => int.Parse(h[15..].Trim(), CultureInfo.InvariantCulture))
                .FirstOrDefault();
            if (buffer.Length >= end + 4 + length)
                break;
        }

        var body = Encoding.UTF8.GetBytes(GameAnswer);
        var head = Encoding.ASCII.GetBytes(
            $"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n"
        );
        await stream.WriteAsync(head, ct);
        await stream.WriteAsync(body, ct);
        await stream.FlushAsync(ct);
        return text;
    }

    [Theory]
    [InlineData("127.0.0.1", false)]
    [InlineData("10.1.2.3", false)]
    [InlineData("172.20.0.5", false)]
    [InlineData("192.168.1.1", false)]
    [InlineData("169.254.169.254", false)]
    [InlineData("100.64.0.1", false)]
    [InlineData("0.0.0.0", false)]
    [InlineData("::1", false)]
    [InlineData("fd00::1", false)]
    [InlineData("fe80::1", false)]
    [InlineData("::ffff:10.0.0.1", false)]
    [InlineData("104.21.3.4", true)]
    [InlineData("2606:4700::1111", true)]
    public void List_downloads_reach_only_public_addresses(string ip, bool allowed) =>
        Assert.Equal(allowed, RedeemProxySources.IsPublic(System.Net.IPAddress.Parse(ip)));

    [Fact]
    public void A_list_host_keeps_every_public_address_and_none_is_refused()
    {
        var mixed = new[] { "10.0.0.1", "2606:4700::1111", "127.0.0.1", "104.21.3.4" }.Select(IPAddress.Parse);
        Assert.Equal(["2606:4700::1111", "104.21.3.4"], RedeemProxySources.PublicAddresses(mixed).Select(a => a.ToString()));
        Assert.ThrowsAny<IOException>(() => RedeemProxySources.PublicAddresses([IPAddress.Loopback, IPAddress.Parse("192.168.1.1")]));
    }

    [Fact]
    public void A_list_download_connects_to_the_list_host_itself_never_through_an_environment_proxy()
    {
        using var handler = RedeemProxySources.PublicOnlyHandler();
        Assert.False(handler.UseProxy);
        Assert.NotNull(handler.ConnectCallback);
    }

    [Fact]
    public void A_list_download_waits_as_long_as_the_owner_set_not_the_default_100_seconds()
    {
        using var env = new RedeemEnv();
        var client = env.Get<IHttpClientFactory>().CreateClient(RedeemProxySources.ClientName);
        Assert.Equal(Timeout.InfiniteTimeSpan, client.Timeout);
    }

    [Fact]
    public async Task A_list_download_tries_the_next_address_when_one_does_not_connect()
    {
        // Only IPv4 listens: the IPv6 address first is refused, and the download goes on to the next one.
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var accept = listener.AcceptTcpClientAsync(cts.Token);
            await using var stream = await RedeemProxySources.ConnectAnyAsync(
                [IPAddress.IPv6Loopback, IPAddress.Loopback],
                port,
                cts.Token
            );
            using var client = await accept;
            Assert.True(client.Connected);
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public void List_addresses_must_be_http_or_https_and_few()
    {
        Assert.True(
            RedeemProxySources.TryParseUrls(" https://a.example/x.txt\r\nhttp://b.example/y \n https://a.example/x.txt", out var urls)
        );
        Assert.Equal(["https://a.example/x.txt", "http://b.example/y"], urls);
        Assert.True(RedeemProxySources.TryParseUrls("", out var none));
        Assert.Empty(none);
        Assert.False(RedeemProxySources.TryParseUrls("file:///etc/passwd", out _));
        Assert.False(RedeemProxySources.TryParseUrls("not a url", out _));
        Assert.False(RedeemProxySources.TryParseUrls("https://user:pw@a.example/", out _));
        Assert.False(
            RedeemProxySources.TryParseUrls(string.Join("\n", Enumerable.Range(0, 11).Select(i => $"https://a.example/{i}")), out _)
        );
    }

    [Fact]
    public void A_protocol_ip_port_text_list_reads_each_type()
    {
        var (proxies, bad) = RedeemProxy.ParseList(
            "http://203.0.113.1:80\nsocks5://203.0.113.2:1080\nsocks4://203.0.113.3:4145\n",
            "https"
        );
        Assert.Empty(bad);
        Assert.Equal([("http", 80), ("socks5", 1080), ("socks4", 4145)], proxies.Select(p => (p.Scheme, p.Port)));
    }
}

/// <summary>A one-connection SOCKS5 proxy (RFC 1928 with RFC 1929 username/password) that answers the tunnelled request itself.</summary>
internal sealed class FakeSocks5Proxy : IAsyncDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _run;

    public FakeSocks5Proxy(string user, string password)
    {
        _listener.Start();
        _run = RunAsync(user, password);
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;
    public (string User, string Password)? Credentials { get; private set; }
    public string Request { get; private set; } = "";

    private async Task RunAsync(string user, string password)
    {
        var ct = _stop.Token;
        using var client = await _listener.AcceptTcpClientAsync(ct);
        var s = client.GetStream();
        var methods = await ReadAsync(s, 2, ct);
        await ReadAsync(s, methods[1], ct);
        await s.WriteAsync(new byte[] { 5, 2 }, ct); // username/password
        var ver = await ReadAsync(s, 2, ct);
        var u = Encoding.UTF8.GetString(await ReadAsync(s, ver[1], ct));
        var plen = await ReadAsync(s, 1, ct);
        var p = Encoding.UTF8.GetString(await ReadAsync(s, plen[0], ct));
        Credentials = (u, p);
        var ok = u == user && p == password;
        await s.WriteAsync(new byte[] { 1, (byte)(ok ? 0 : 1) }, ct);
        if (!ok)
            return;
        var head = await ReadAsync(s, 4, ct); // ver, cmd, rsv, atyp
        _ = head[3] switch
        {
            1 => await ReadAsync(s, 4, ct),
            4 => await ReadAsync(s, 16, ct),
            _ => await ReadAsync(s, (await ReadAsync(s, 1, ct))[0], ct),
        };
        await ReadAsync(s, 2, ct); // port
        await s.WriteAsync(new byte[] { 5, 0, 0, 1, 127, 0, 0, 1, 0, 0 }, ct);
        Request = await RedeemProxyTests.AnswerHttpAsync(s, ct);
    }

    private static async Task<byte[]> ReadAsync(Stream s, int count, CancellationToken ct)
    {
        var b = new byte[count];
        await s.ReadExactlyAsync(b, ct);
        return b;
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        _listener.Stop();
        try
        {
            await _run;
        }
        catch (Exception ex) when (ex is OperationCanceledException or SocketException or IOException or ObjectDisposedException) { }

        _stop.Dispose();
    }
}

/// <summary>A one-connection HTTP proxy that answers the forwarded request itself.</summary>
internal sealed class FakeHttpProxy : IAsyncDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _run;

    public FakeHttpProxy()
    {
        _listener.Start();
        _run = RunAsync();
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;
    public string Request { get; private set; } = "";

    private async Task RunAsync()
    {
        using var client = await _listener.AcceptTcpClientAsync(_stop.Token);
        Request = await RedeemProxyTests.AnswerHttpAsync(client.GetStream(), _stop.Token);
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        _listener.Stop();
        try
        {
            await _run;
        }
        catch (Exception ex) when (ex is OperationCanceledException or SocketException or IOException or ObjectDisposedException) { }

        _stop.Dispose();
    }
}

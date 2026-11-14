using System.Net;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Access;

public class ForwardedHeadersTests
{
    private sealed class Seen
    {
        public string? Ip;
        public string? Scheme;
    }

    private sealed class CaptureFilter(Seen seen) : IResourceFilter
    {
        public void OnResourceExecuting(ResourceExecutingContext context)
        {
            seen.Ip = context.HttpContext.Connection.RemoteIpAddress?.ToString();
            seen.Scheme = context.HttpContext.Request.Scheme;
        }

        public void OnResourceExecuted(ResourceExecutedContext context) { }
    }

    /// <summary>Pretends the TCP peer is <paramref name="peer"/> (TestServer has no real socket).</summary>
    private sealed class PeerStartupFilter(string peer) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) =>
            app =>
            {
                app.Use(
                    (ctx, nxt) =>
                    {
                        ctx.Connection.RemoteIpAddress = IPAddress.Parse(peer);
                        return nxt();
                    }
                );
                next(app);
            };
    }

    private static SiteFactory Factory(string peer, Seen seen, string? knownProxy)
    {
        var f = new SiteFactory().ConfigureTestServices(s =>
        {
            s.AddSingleton<IStartupFilter>(new PeerStartupFilter(peer));
            s.Configure<Microsoft.AspNetCore.Mvc.MvcOptions>(o => o.Filters.Add(new CaptureFilter(seen)));
        });
        return knownProxy is null ? f : f.WithConfig("ForwardedHeaders:KnownProxies:0", knownProxy);
    }

    private static HttpRequestMessage Request() =>
        new(HttpMethod.Get, "/admin/login") { Headers = { { "X-Forwarded-For", "203.0.113.9" }, { "X-Forwarded-Proto", "https" } } };

    [Fact]
    public async Task Configured_known_proxy_makes_forwarded_client_ip_the_remote_ip()
    {
        var seen = new Seen();
        using var f = Factory("10.1.2.3", seen, knownProxy: "10.1.2.3");
        var r = await f.CreateClient().SendAsync(Request());
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("203.0.113.9", seen.Ip);
        Assert.Equal("https", seen.Scheme);
    }

    [Fact]
    public async Task Unconfigured_proxy_is_not_trusted_so_forwarded_headers_are_ignored()
    {
        var seen = new Seen();
        using var f = Factory("10.1.2.3", seen, knownProxy: null);
        await f.CreateClient().SendAsync(Request());
        Assert.Equal("10.1.2.3", seen.Ip);
    }

    [Fact]
    public async Task Loopback_is_trusted_by_default()
    {
        var seen = new Seen();
        using var f = Factory("127.0.0.1", seen, knownProxy: null);
        await f.CreateClient().SendAsync(Request());
        Assert.Equal("203.0.113.9", seen.Ip);
    }
}

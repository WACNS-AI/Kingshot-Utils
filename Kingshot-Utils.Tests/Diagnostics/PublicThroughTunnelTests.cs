using Kingshot_Utils.Paging;
using System.Net;
using Kingshot_Utils.Diagnostics;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Diagnostics;

/// <summary>
/// A Development instance published through a tunnel (cloudflared on the same machine): the tunnel connects from
/// loopback and adds X-Forwarded-For. Developer conveniences stay for the developer on localhost; anything that came
/// through the tunnel is treated like Production (no developer exception page, no localhost script sources).
/// </summary>
public class PublicThroughTunnelTests
{
    /// <summary>Pretends the TCP peer is loopback, as it is for cloudflared on the same machine.</summary>
    private sealed class LoopbackPeerStartupFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) =>
            app =>
            {
                app.Use(
                    (ctx, nxt) =>
                    {
                        ctx.Connection.RemoteIpAddress = IPAddress.Loopback;
                        return nxt();
                    }
                );
                next(app);
            };
    }

    private static SiteFactory DevelopmentSite() =>
        new SiteFactory().ConfigureTestServices(s =>
        {
            s.AddSingleton<IStartupFilter>(new LoopbackPeerStartupFilter());
            s.AddSingleton<IStartupFilter>(new FailingPagesStartupFilter("tunnel-boom"));
        });

    private static async Task<(HttpResponseMessage Res, string Html)> GetAsync(SiteFactory f, string url, bool viaTunnel)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        if (viaTunnel)
        {
            req.Headers.Add("X-Forwarded-For", "203.0.113.9");
            req.Headers.Add("X-Forwarded-Proto", "https");
        }

        var res = await f.CreateClient().SendAsync(req);
        return (res, await res.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Visitors_through_the_tunnel_never_see_the_developer_exception_page()
    {
        using var f = DevelopmentSite();

        var (res, html) = await GetAsync(f, "/__test/boom", viaTunnel: true);

        Assert.Equal(HttpStatusCode.InternalServerError, res.StatusCode);
        Assert.DoesNotContain("tunnel-boom", html); // no exception message
        Assert.DoesNotContain("FailingPagesStartupFilter", html); // no stack trace
        Assert.Matches("<code[^>]* dir=\"ltr\"[^>]*>[0-9a-f]{32}</code>", html); // the normal page with its reference
        var (rows, _) = await f.Services.GetRequiredService<ErrorLog>().SearchAsync(null, "tunnel-boom", KeysetRequest.FirstPage(50), CancellationToken.None);
        Assert.Single(rows); // still recorded for the owner
    }

    [Fact]
    public async Task The_developer_on_localhost_keeps_the_developer_exception_page()
    {
        using var f = DevelopmentSite();

        var (res, html) = await GetAsync(f, "/__test/boom", viaTunnel: false);

        Assert.Equal(HttpStatusCode.InternalServerError, res.StatusCode);
        Assert.Contains("tunnel-boom", html);
    }

    [Fact]
    public async Task Visitors_through_the_tunnel_get_the_production_script_policy()
    {
        using var f = DevelopmentSite();

        var (publicRes, _) = await GetAsync(f, "/privacy", viaTunnel: true);
        var (localRes, _) = await GetAsync(f, "/privacy", viaTunnel: false);

        Assert.DoesNotContain("localhost", string.Join(",", publicRes.Headers.GetValues("Content-Security-Policy")));
        Assert.Contains("localhost", string.Join(",", localRes.Headers.GetValues("Content-Security-Policy")));
    }
}

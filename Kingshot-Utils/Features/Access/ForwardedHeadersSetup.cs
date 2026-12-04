using System.Net;
using Microsoft.AspNetCore.HttpOverrides;

namespace Kingshot_Utils.Features.Access;

/// <summary>
/// Makes <c>HttpContext.Connection.RemoteIpAddress</c> the real client IP behind a reverse proxy, so the per-IP
/// rate limiter and the admin login throttle partition by client rather than by proxy.
/// Config section <c>ForwardedHeaders</c>: <c>KnownProxies</c> (IP addresses) and <c>KnownNetworks</c> (CIDR, e.g.
/// <c>172.16.0.0/12</c>). Only loopback is trusted when neither is set; proxies are never trusted blindly.
/// </summary>
public static class ForwardedHeadersSetup
{
    public const string SectionName = "ForwardedHeaders";

    public static IServiceCollection AddSiteForwardedHeaders(this IServiceCollection services, IConfiguration config) =>
        services.Configure<ForwardedHeadersOptions>(o =>
        {
            o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            var section = config.GetSection(SectionName);
            // The defaults (loopback only) stay in place; configured entries are added to them.
            foreach (var p in section.GetSection("KnownProxies").Get<string[]>() ?? [])
            {
                if (IPAddress.TryParse(p.Trim(), out var ip))
                {
                    o.KnownProxies.Add(ip);
                }
            }

            foreach (var n in section.GetSection("KnownNetworks").Get<string[]>() ?? [])
            {
                if (System.Net.IPNetwork.TryParse(n.Trim(), out var net))
                {
                    o.KnownIPNetworks.Add(net);
                }
            }
        });
}

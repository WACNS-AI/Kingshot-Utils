using System.Net;

namespace Kingshot_Utils.Features.Access;

/// <summary>The client address as the site records it: after forwarded headers, IPv4-mapped IPv6 unwrapped.</summary>
public static class ClientIp
{
    public static IPAddress? Address(HttpContext? context)
    {
        var ip = context?.Connection.RemoteIpAddress;
        if (ip is null)
            return null;
        return ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip;
    }

    public static string? Of(HttpContext? context) => Address(context)?.ToString();
}

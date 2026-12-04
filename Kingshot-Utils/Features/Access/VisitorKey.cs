using Kingshot_Utils.Features.Accounts;

namespace Kingshot_Utils.Features.Access;

/// <summary>
/// Who counts as "one visitor" for per-visitor caps. The address is the one the rate limiter partitions by (the connection's
/// remote address, which the forwarded-headers middleware has already set from a trusted proxy only, so a header a visitor
/// sends cannot change it). A signed-in visitor is keyed by account instead, so two people behind one shared address do not
/// share a cap. The owner is exempt, as from the rate limits.
/// </summary>
public static class VisitorKey
{
    /// <summary>The visitor's address as the rate limiter keys it.</summary>
    public static string Address(HttpContext http) => http.Connection.RemoteIpAddress?.ToString() ?? "unknown";

    /// <summary>The key to cap this request's visitor by, or null when there is no cap (no request, or the owner).</summary>
    public static string? For(HttpContext? http)
    {
        if (http is null)
            return null;
        var visitor = new CurrentVisitor(http.User);
        if (visitor.IsOwner || http.User.IsInRole(Roles.Owner))
            return null;
        return visitor.UserId is { } id ? "user:" + id.ToString(System.Globalization.CultureInfo.InvariantCulture) : "ip:" + Address(http);
    }
}

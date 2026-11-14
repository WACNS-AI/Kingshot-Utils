namespace Kingshot_Utils.Security;

/// <summary>
/// Browser security headers on every response: scripts only from this site, no framing, no MIME sniffing, a
/// trimmed referrer and no device features. Pages keep no inline scripts or handlers, so the script policy needs no
/// hashes; inline style attributes (meter and bar widths) stay allowed. Images come from MightPulse's CDNs, so any
/// https source is allowed for them.
/// </summary>
public static class SecurityHeaders
{
    /// <summary>
    /// The Content-Security-Policy value. In Development the localhost origins of the IDE's browser-refresh
    /// script and its websocket are allowed too.
    /// </summary>
    public static string ContentSecurityPolicy(bool development)
    {
        const string local = " http://localhost:* https://localhost:*";
        return string.Join(
            "; ",
            "default-src 'self'",
            "script-src 'self'" + (development ? local : ""),
            "style-src 'self' 'unsafe-inline'",
            "img-src 'self' https: data:",
            "font-src 'self'",
            "connect-src 'self'" + (development ? local + " ws://localhost:* wss://localhost:*" : ""),
            "object-src 'none'",
            "base-uri 'self'",
            "frame-ancestors 'none'"
        );
    }

    /// <summary>
    /// Adds the headers. In Development the relaxed policy is only for requests from the machine itself; a request that
    /// came through a trusted proxy (the site published from a development box) gets the production policy.
    /// </summary>
    public static IApplicationBuilder UseSecurityHeaders(this IApplicationBuilder app, bool development)
    {
        var strict = ContentSecurityPolicy(false);
        var relaxed = ContentSecurityPolicy(development);
        return app.Use(
            (context, next) =>
            {
                var csp = development && !ProxiedRequest.Is(context) ? relaxed : strict;
                context.Response.OnStarting(() =>
                {
                    var h = context.Response.Headers;
                    h["X-Content-Type-Options"] = "nosniff";
                    h["X-Frame-Options"] = "DENY";
                    h["Referrer-Policy"] = "strict-origin-when-cross-origin";
                    h["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), payment=(), usb=()";
                    h["Content-Security-Policy"] = csp;
                    return Task.CompletedTask;
                });
                return next(context);
            }
        );
    }
}

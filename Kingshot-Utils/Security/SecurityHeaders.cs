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
    public static string ContentSecurityPolicy(bool development, bool recaptcha = false)
    {
        const string local = " http://localhost:* https://localhost:*";
        const string google = " https://www.google.com/recaptcha/ https://www.gstatic.com/recaptcha/";
        string[] directives =
        [
            "default-src 'self'",
            "script-src 'self'" + (development ? local : "") + (recaptcha ? google : ""),
            "style-src 'self' 'unsafe-inline'",
            "img-src 'self' https: data:",
            "font-src 'self'",
            "connect-src 'self'" + (development ? local + " ws://localhost:* wss://localhost:*" : ""),
            "object-src 'none'",
            "base-uri 'self'",
            "frame-ancestors 'none'",
        ];
        return string.Join(
            "; ",
            recaptcha ? [.. directives, "frame-src https://www.google.com/recaptcha/ https://recaptcha.google.com/recaptcha/"] : directives
        );
    }

    private const string RecaptchaItem = "csp.recaptcha";

    /// <summary>
    /// Lets this one response load Google's reCAPTCHA script and frame (a page with a reCAPTCHA form, while the owner
    /// has it switched on). Every other response keeps the strict policy.
    /// </summary>
    public static void AllowRecaptcha(HttpContext context) => context.Items[RecaptchaItem] = true;

    /// <summary>
    /// Adds the headers. In Development the relaxed policy is only for requests from the machine itself; a request that
    /// came through a trusted proxy (the site published from a development box) gets the production policy.
    /// </summary>
    public static IApplicationBuilder UseSecurityHeaders(this IApplicationBuilder app, bool development)
    {
        var strict = ContentSecurityPolicy(false);
        var relaxed = ContentSecurityPolicy(development);
        var strictRecaptcha = ContentSecurityPolicy(false, recaptcha: true);
        var relaxedRecaptcha = ContentSecurityPolicy(development, recaptcha: true);
        return app.Use(
            (context, next) =>
            {
                var local = development && !ProxiedRequest.Is(context);
                context.Response.OnStarting(() =>
                {
                    var recaptcha = context.Items.ContainsKey(RecaptchaItem);
                    var csp =
                        recaptcha ? (local ? relaxedRecaptcha : strictRecaptcha)
                        : local ? relaxed
                        : strict;
                    var h = context.Response.Headers;
                    h["X-Content-Type-Options"] = "nosniff";
                    h["X-Frame-Options"] = "DENY";
                    h.TryAdd("Referrer-Policy", "strict-origin-when-cross-origin");
                    h["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), payment=(), usb=()";
                    h["Content-Security-Policy"] = csp;
                    return Task.CompletedTask;
                });
                return next(context);
            }
        );
    }
}

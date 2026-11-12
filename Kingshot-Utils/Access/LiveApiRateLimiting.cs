using System.Globalization;
using System.Net.Mime;
using System.Text.Encodings.Web;
using System.Threading.RateLimiting;
using Kingshot_Utils.Localization;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Localization;

namespace Kingshot_Utils.Access;

/// <summary>
/// Per-client-IP guard for the controllers that spend MightPulse calls (Players, Alliances, Kingdoms, Kvk, Events).
/// Controllers opt in with <c>[EnableRateLimiting(LiveApiRateLimiting.PolicyName)]</c>.
/// </summary>
public static class LiveApiRateLimiting
{
    public const string PolicyName = "live-api";

    public static IServiceCollection AddLiveApiRateLimiting(this IServiceCollection services) =>
        services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            o.AddPolicy(PolicyName, http =>
            {
                var ip = http.Connection.RemoteIpAddress?.ToString() ?? "unknown";
                return RateLimitPartition.GetFixedWindowLimiter(ip, _ =>
                {
                    // Read when the partition is created (the first request from an IP in a window), so a change
                    // in Settings applies from the next window. After the first load the settings are cached.
                    var settings = http.RequestServices.GetRequiredService<SafeSiteSettings>()
                        .GetAsync(http.RequestAborted).GetAwaiter().GetResult();
                    return new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = Math.Max(1, settings.PerIpPermitsPerMinute),
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0,
                        AutoReplenishment = true,
                    };
                });
            });
            o.OnRejected = async (context, ct) =>
            {
                var http = context.HttpContext;
                var retry = context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var after) ? after : TimeSpan.FromSeconds(60);
                http.Response.Headers.RetryAfter = Math.Ceiling(retry.TotalSeconds).ToString(CultureInfo.InvariantCulture);
                http.Response.ContentType = MediaTypeNames.Text.Html + "; charset=utf-8";

                // Same markup as Views/Shared/_ApiProblem for QuotaExhausted.
                var text = http.RequestServices.GetRequiredService<IStringLocalizer<SharedResource>>()["Problem.QuotaExhausted"].Value;
                await http.Response.WriteAsync(
                    "<div class=\"notice notice--warn\" role=\"alert\" data-problem=\"QuotaExhausted\">" +
                    "<span class=\"notice-swatch\" aria-hidden=\"true\"></span>" +
                    $"<p class=\"notice-text\">{HtmlEncoder.Default.Encode(text)}</p></div>", ct);
            };
        });
}

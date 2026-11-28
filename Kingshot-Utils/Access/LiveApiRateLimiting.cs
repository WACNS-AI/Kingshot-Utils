using System.Globalization;
using System.Threading.RateLimiting;
using Kingshot_Utils.Localization;
using Microsoft.AspNetCore.RateLimiting;

namespace Kingshot_Utils.Access;

/// <summary>
/// Per-client-IP guard for the controllers that spend MightPulse calls (Players, Alliances, Kingdoms, Kvk, Events,
/// and the Home dashboard once a home kingdom is configured). Controllers opt in with
/// <c>[EnableRateLimiting(LiveApiRateLimiting.PolicyName)]</c>. A rejected request gets status 429 and a Retry-After
/// header and no body; the status-code pages then re-execute it to the localized page inside the site layout.
/// </summary>
public static class LiveApiRateLimiting
{
    public const string PolicyName = "live-api";
    public const string SuggestionsPolicyName = "stored-suggestions";

    public static IServiceCollection AddLiveApiRateLimiting(this IServiceCollection services) =>
        services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            o.AddPolicy(
                PolicyName,
                http =>
                {
                    // Read per request (cached after the first load), so a Settings change applies to new partitions.
                    var settings = http
                        .RequestServices.GetRequiredService<SafeSiteSettings>()
                        .GetAsync(http.RequestAborted)
                        .GetAwaiter()
                        .GetResult();

                    // Unconfigured Home makes no API calls for anonymous visitors.
                    if (settings.HomeKingdomId is not > 0 && IsHomeIndex(http)
                        && http.User.Identity?.IsAuthenticated != true
                        && http.RequestServices.GetRequiredService<Kingshot_Utils.Accounts.HomeKingdomResolver>()
                            .PersonalAsync(http.RequestAborted).GetAwaiter().GetResult() is null)
                        return RateLimitPartition.GetNoLimiter("home-unconfigured");

                    var ip = http.Connection.RemoteIpAddress?.ToString() ?? "unknown";
                    // The limit is fixed when the partition is created (the first request from an IP in a window).
                    return RateLimitPartition.GetFixedWindowLimiter(
                        ip,
                        _ => new FixedWindowRateLimiterOptions
                        {
                            PermitLimit = Math.Max(1, settings.PerIpPermitsPerMinute),
                            Window = TimeSpan.FromMinutes(1),
                            QueueLimit = 0,
                            AutoReplenishment = true,
                        }
                    );
                }
            );
            o.AddPolicy(SuggestionsPolicyName, http =>
                RateLimitPartition.GetFixedWindowLimiter(
                    http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 120,
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0,
                        AutoReplenishment = true,
                    }));
            o.OnRejected = (context, _) =>
            {
                var http = context.HttpContext;
                var retry = context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var after) ? after : TimeSpan.FromSeconds(60);
                http.Response.Headers.RetryAfter = Math.Max(1, Math.Ceiling(retry.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
                http.Response.Headers.CacheControl = "no-store";
                // No body: UseStatusCodePagesWithReExecute renders Views/Status/TooManyRequests in the layout.
                return ValueTask.CompletedTask;
            };
        });

    private static bool IsHomeIndex(HttpContext http) =>
        string.Equals(http.GetRouteValue("controller") as string, "Home", StringComparison.OrdinalIgnoreCase)
        && string.Equals(http.GetRouteValue("action") as string, "Index", StringComparison.OrdinalIgnoreCase);
}

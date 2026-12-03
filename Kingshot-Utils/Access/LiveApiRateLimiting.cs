using System.Globalization;
using System.Threading.RateLimiting;
using Kingshot_Utils.Accounts;
using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Localization;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.RateLimiting;

namespace Kingshot_Utils.Access;

/// <summary>
/// Per-client-IP guard for the controllers that spend MightPulse calls (Players, Alliances, Kingdoms, Kvk, Events,
/// and the Home dashboard once a home kingdom is configured). Controllers opt in with
/// <c>[EnableRateLimiting(LiveApiRateLimiting.PolicyName)]</c>. A rejected request gets status 429 and a Retry-After
/// header and no body; the status-code pages then re-execute it to the localized page inside the site layout.
/// <para>
/// The site-wide limit (<see cref="SiteSettings.GlobalPerIpPermitsPerMinute"/>) covers every request except static files
/// (a path with an extension) and a signed-in owner. The health check is answered before the limiter runs.
/// <see cref="ImagesPolicyName"/> has its own limit (<see cref="SiteSettings.ImagePerIpPermitsPerMinute"/>).
/// </para>
/// </summary>
public static class LiveApiRateLimiting
{
    public const string PolicyName = "live-api";
    public const string SuggestionsPolicyName = "stored-suggestions";
    public const string ImagesPolicyName = "images";

    public static IServiceCollection AddLiveApiRateLimiting(this IServiceCollection services)
    {
        services.AddSingleton<SettingsSnapshot>();
        services.AddSingleton<IDomainEventHandler<SiteSettingsChanged>>(sp => sp.GetRequiredService<SettingsSnapshot>());
        return services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            // Never reads the database: the limits come from SettingsSnapshot, which is kept in memory.
            o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(http =>
            {
                if (IsExempt(http))
                    return RateLimitPartition.GetNoLimiter("exempt");
                var permits = http.RequestServices.GetRequiredService<SettingsSnapshot>().Current.GlobalPerIpPermitsPerMinute;
                return MinuteLimiter(http, permits);
            });
            o.AddPolicy(
                ImagesPolicyName,
                http => MinuteLimiter(http, http.RequestServices.GetRequiredService<SettingsSnapshot>().Current.ImagePerIpPermitsPerMinute)
            );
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
    }

    /// <summary>
    /// Requests the global limit does not count: a signed-in owner, a static file (a path with an extension that no page
    /// route serves), and the status and error pages the pipeline runs again for a request that was already counted or
    /// refused (checked by the re-execute features, so a visitor who types <c>/status/429</c> is still counted).
    /// </summary>
    private static bool IsExempt(HttpContext http) =>
        http.User.IsInRole(Roles.Owner)
        || http.Features.Get<IStatusCodeReExecuteFeature>() is not null
        || http.Features.Get<IExceptionHandlerFeature>() is not null
        || (Path.HasExtension(http.Request.Path.Value) && http.GetEndpoint()?.Metadata.GetMetadata<ControllerActionDescriptor>() is null);

    private static RateLimitPartition<string> MinuteLimiter(HttpContext http, int permits) =>
        RateLimitPartition.GetFixedWindowLimiter(
            http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = Math.Max(1, permits),
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true,
            }
        );

    private static bool IsHomeIndex(HttpContext http) =>
        string.Equals(http.GetRouteValue("controller") as string, "Home", StringComparison.OrdinalIgnoreCase)
        && string.Equals(http.GetRouteValue("action") as string, "Index", StringComparison.OrdinalIgnoreCase);
}

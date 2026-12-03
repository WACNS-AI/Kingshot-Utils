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
    public const string StatusPolicyName = "refresh-status";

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
                    // Never waits on the database: the in-memory snapshot, like the other two policies.
                    var settings = http.RequestServices.GetRequiredService<SettingsSnapshot>().Current;

                    // Unconfigured Home makes no API calls for anonymous visitors (marked by HomeLimitExemptionMiddleware).
                    if (http.Items.TryGetValue(HomeLimitExemptionMiddleware.Key, out var exempt) && exempt is true)
                        return RateLimitPartition.GetNoLimiter("home-unconfigured");

                    return MinuteLimiter(http, settings.PerIpPermitsPerMinute);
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
            // The fetching notice's polling has its own per-visitor allowance (an admin setting), so it cannot use up the page
            // allowance of that policy. It is NOT outside the site-wide limit: the global limiter above still counts every status
            // poll like any other request, so a visitor's polling also draws on the site-wide per-visitor limit.
            o.AddPolicy(StatusPolicyName, http =>
            {
                // Status and error pages the pipeline runs again for a request that was already counted are not counted twice.
                if (http.Features.Get<IStatusCodeReExecuteFeature>() is not null || http.Features.Get<IExceptionHandlerFeature>() is not null)
                    return RateLimitPartition.GetNoLimiter("status-reexecute");
                var permits = http.RequestServices.GetRequiredService<SettingsSnapshot>().Current.StatusPollPermitsPerMinute;
                return MinuteLimiter(http, permits, "status|");
            });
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

    /// <summary>
    /// One visitor's one-minute window at one limit. The limit is part of the partition key, so a saved change gives every
    /// visitor a new limiter at once; the limiter for the old limit is no longer used and expires with its window.
    /// </summary>
    private static RateLimitPartition<string> MinuteLimiter(HttpContext http, int permits, string keyPrefix = "")
    {
        var limit = Math.Max(1, permits);
        var ip = http.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        return RateLimitPartition.GetFixedWindowLimiter(
            keyPrefix + ip + "|" + limit.ToString(CultureInfo.InvariantCulture),
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = limit,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true,
            }
        );
    }
}

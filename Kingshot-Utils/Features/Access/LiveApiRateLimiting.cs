using System.Globalization;
using System.Threading.RateLimiting;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.ShareChat;
using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Localization;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.RateLimiting;

namespace Kingshot_Utils.Features.Access;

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
    public const string ChatSharePolicyName = "share-chat";

    /// <summary>The private status page of a removal request: <c>privacy.status.per_ip_per_minute</c> per address, owner included (a guess at a token is the same for anyone).</summary>
    public const string RemovalStatusPolicyName = "removal-status";

    public static IServiceCollection AddLiveApiRateLimiting(this IServiceCollection services)
    {
        services.AddSingleton<SettingsSnapshot>();
        services.AddSingleton<IDomainEventHandler<SiteSettingsChanged>>(sp => sp.GetRequiredService<SettingsSnapshot>());
        // One address-ceiling limiter per policy and per host (not static: test hosts in one process would share counters, and the
        // global limit and a policy must not draw on the same bucket).
        var globalCeilings = new AddressCeilings();
        var liveCeilings = new AddressCeilings();
        var suggestCeilings = new AddressCeilings();
        var statusCeilings = new AddressCeilings();
        var shareCeilings = new AddressCeilings();
        // A partitioned limiter runs a timer until it is disposed, and nothing else owns these: they go when the host stops.
        services.AddHostedService(_ => new CeilingsOwner([globalCeilings, liveCeilings, suggestCeilings, statusCeilings, shareCeilings]));
        return services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            // Never reads the database: the limits come from SettingsSnapshot, which is kept in memory.
            o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(http =>
            {
                if (IsExempt(http))
                    return RateLimitPartition.GetNoLimiter("exempt");
                var permits = http.RequestServices.GetRequiredService<SettingsSnapshot>().Current.GlobalPerIpPermitsPerMinute;
                return MinuteLimiter(http, permits, globalCeilings);
            });
            // Images are loaded by anonymous browsers and link bots: always by address.
            o.AddPolicy(
                ImagesPolicyName,
                http => AddressLimiter(http, http.RequestServices.GetRequiredService<SettingsSnapshot>().Current.ImagePerIpPermitsPerMinute)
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

                    if (RateKeys.IsExempt(http))
                        return RateLimitPartition.GetNoLimiter("owner");

                    // An anonymous visitor on a preview page has the preview allowance instead of the normal one.
                    if (PreviewLimit(http) is { } preview)
                        return AddressLimiter(http, preview, "preview|");

                    return MinuteLimiter(http, settings.PerIpPermitsPerMinute, liveCeilings);
                }
            );
            o.AddPolicy(SuggestionsPolicyName, http =>
                RateKeys.IsExempt(http)
                    ? RateLimitPartition.GetNoLimiter("owner")
                    : MinuteLimiter(http, http.RequestServices.GetRequiredService<SettingsSnapshot>().Current.SuggestionPermitsPerMinute, suggestCeilings, "suggest|"));
            // The fetching notice's polling has its own per-visitor allowance (an admin setting), so it cannot use up the page
            // allowance of that policy. It is NOT outside the site-wide limit: the global limiter above still counts every status
            // poll like any other request, so a visitor's polling also draws on the site-wide per-visitor limit.
            o.AddPolicy(StatusPolicyName, http =>
            {
                // Status and error pages the pipeline runs again for a request that was already counted are not counted twice.
                if (http.Features.Get<IStatusCodeReExecuteFeature>() is not null || http.Features.Get<IExceptionHandlerFeature>() is not null)
                    return RateLimitPartition.GetNoLimiter("status-reexecute");
                if (RateKeys.IsExempt(http))
                    return RateLimitPartition.GetNoLimiter("owner");
                var permits = http.RequestServices.GetRequiredService<SettingsSnapshot>().Current.StatusPollPermitsPerMinute;
                return MinuteLimiter(http, permits, statusCeilings, "status|");
            });
            o.AddPolicy(RemovalStatusPolicyName, http =>
            {
                if (http.Features.Get<IStatusCodeReExecuteFeature>() is not null || http.Features.Get<IExceptionHandlerFeature>() is not null)
                    return RateLimitPartition.GetNoLimiter("status-reexecute");
                var permits = http.RequestServices.GetRequiredService<ISettings>().Current(Features.Privacy.PrivacySettings.StatusPerIpPerMinute);
                return AddressLimiter(http, permits, "removal|");
            });
            // "Copy for chat" reads stored text only; its own allowance is share.chat.per_minute, read from the catalog's in-memory copy.
            o.AddPolicy(
                ChatSharePolicyName,
                http =>
                    RateKeys.IsExempt(http)
                        ? RateLimitPartition.GetNoLimiter("owner")
                        : MinuteLimiter(
                            http,
                            http.RequestServices.GetRequiredService<ISettings>().Current(ChatShareSettings.PerMinute),
                            shareCeilings,
                            "share|"
                        )
            );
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
    /// <c>preview.per_ip_per_minute</c> when this request is an anonymous visit to a <see cref="PreviewableAttribute"/> endpoint whose feature
    /// is at the <c>preview</c> level; null otherwise. Memory only: a cold access cache gives null (the normal limit applies).
    /// </summary>
    private static int? PreviewLimit(HttpContext http)
    {
        if (http.GetEndpoint()?.Metadata.GetMetadata<PreviewableAttribute>() is not { } previewable)
            return null;
        if (RateKeys.For(http).IsUser)
            return null;
        var sp = http.RequestServices;
        if (!sp.GetRequiredService<FeatureAccessStore>().TryGetCached(previewable.FeatureKey, out var audience)
            || !FeatureAudience.TryParse(audience, out var parsed)
            || parsed.Level != AudienceLevel.Preview)
            return null;
        return sp.GetRequiredService<ISettings>().Current(RateSettings.PreviewPerIpPerMinute);
    }

    /// <summary>
    /// One address's one-minute window at one limit. The limit is part of the partition key, so a saved change gives every
    /// visitor a new limiter at once; the limiter for the old limit is no longer used and expires with its window.
    /// </summary>
    private static RateLimitPartition<string> AddressLimiter(HttpContext http, int permits, string keyPrefix = "")
    {
        var limit = Math.Max(1, permits);
        var ip = VisitorKey.Address(http);
        return RateLimitPartition.GetFixedWindowLimiter(keyPrefix + ip + "|" + limit.ToString(CultureInfo.InvariantCulture), _ => Window(limit));
    }

    /// <summary>
    /// One visitor's one-minute window. An anonymous visitor shares their address's bucket. A signed-in user has their own bucket at
    /// <c>limit x plan multiplier / 100</c> and also counts against their address at <c>limit x rate.ip_ceiling_multiplier</c>, so
    /// one person with many accounts is still capped per address. The address is part of the user's partition key, so a user who
    /// changes address starts a fresh bucket (the address ceiling still holds).
    /// </summary>
    private static RateLimitPartition<string> MinuteLimiter(HttpContext http, int permits, AddressCeilings ceilings, string keyPrefix = "")
    {
        var key = RateKeys.For(http);
        if (!key.IsUser)
            return AddressLimiter(http, permits, keyPrefix);

        var limit = Math.Max(1, permits);
        var userLimit = Scale(limit, key.PlanMultiplierPercent, 100);
        var multiplier = http.RequestServices.GetRequiredService<ISettings>().Current(RateSettings.IpCeilingMultiplier);
        var ceilingLimit = Scale(limit, Math.Max(1, multiplier), 1);
        var ceiling = new CeilingRequest(keyPrefix + "ceil|" + key.Address + "|" + ceilingLimit.ToString(CultureInfo.InvariantCulture), ceilingLimit);
        var partition = keyPrefix + key.Value + "|" + key.Address + "|" + userLimit.ToString(CultureInfo.InvariantCulture) + "|" + ceilingLimit.ToString(CultureInfo.InvariantCulture);
        return RateLimitPartition.Get(partition, _ => new UserAndAddressLimiter(new FixedWindowRateLimiter(Window(userLimit)), ceilings.Limiter, ceiling));
    }

    private static int Scale(int limit, int numerator, int denominator) =>
        (int)Math.Clamp((long)limit * numerator / denominator, 1, int.MaxValue);

    private static FixedWindowRateLimiterOptions Window(int limit) =>
        new()
        {
            PermitLimit = limit,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
            AutoReplenishment = true,
        };

    internal sealed record CeilingRequest(string Key, int Limit);

    /// <summary>The shared per-address buckets behind every signed-in user's second check (one set per host).</summary>
    /// <summary>Disposes the address ceilings when the host stops (their timers would otherwise keep a stopped host reachable).</summary>
    private sealed class CeilingsOwner(IReadOnlyList<AddressCeilings> ceilings) : IHostedService
    {
        public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StopAsync(CancellationToken cancellationToken)
        {
            foreach (var c in ceilings)
                c.Dispose();
            return Task.CompletedTask;
        }
    }

    internal sealed class AddressCeilings : IDisposable
    {
        public PartitionedRateLimiter<CeilingRequest> Limiter { get; } =
            PartitionedRateLimiter.Create<CeilingRequest, string>(r => RateLimitPartition.GetFixedWindowLimiter(r.Key, _ => Window(r.Limit)));

        public void Dispose() => Limiter.Dispose();
    }

    /// <summary>Takes a permit from the user's bucket, then one from their address's ceiling bucket; refused if either refuses (the refusal carries its retry time).</summary>
    private sealed class UserAndAddressLimiter(RateLimiter user, PartitionedRateLimiter<CeilingRequest> ceilings, CeilingRequest ceiling) : RateLimiter
    {
        public override TimeSpan? IdleDuration => user.IdleDuration;

        public override RateLimiterStatistics? GetStatistics() => user.GetStatistics();

        protected override RateLimitLease AttemptAcquireCore(int permitCount)
        {
            var first = user.AttemptAcquire(permitCount);
            if (!first.IsAcquired)
                return first;
            var second = ceilings.AttemptAcquire(ceiling, permitCount);
            if (second.IsAcquired)
            {
                second.Dispose();
                return first;
            }
            first.Dispose();
            return second;
        }

        protected override ValueTask<RateLimitLease> AcquireAsyncCore(int permitCount, CancellationToken cancellationToken) =>
            ValueTask.FromResult(AttemptAcquireCore(permitCount));

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                user.Dispose();
            base.Dispose(disposing);
        }
    }
}

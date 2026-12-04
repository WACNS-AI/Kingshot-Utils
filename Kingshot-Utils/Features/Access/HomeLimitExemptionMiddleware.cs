using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Localization;

namespace Kingshot_Utils.Features.Access;

/// <summary>
/// Marks the Home page as exempt from the live-API rate limit for an anonymous visitor when no home kingdom is configured:
/// that page makes no MightPulse calls for them. It awaits the settings and the home lookup here, before the rate limiter,
/// so the limiter's partition function never has to block on the database. Any failure leaves the mark unset, so the
/// request keeps the normal limit.
/// </summary>
public sealed class HomeLimitExemptionMiddleware(RequestDelegate next)
{
    /// <summary>The <see cref="HttpContext.Items"/> key the live-API partitioner reads (set to <c>true</c> when exempt).</summary>
    public const string Key = "Kingshot.HomeLimitExempt";

    public async Task InvokeAsync(HttpContext context, SafeSiteSettings settings, HomeKingdomResolver home)
    {
        try
        {
            if (
                IsHomeIndex(context)
                && (await settings.GetAsync(context.RequestAborted)).HomeKingdomId is not > 0
                && context.User.Identity?.IsAuthenticated != true
                && await home.PersonalAsync(context.RequestAborted) is null
            )
            {
                context.Items[Key] = true;
            }
        }
        catch (Exception)
        {
            // Unknown without the data: the request keeps the normal limit.
        }

        await next(context);
    }

    private static bool IsHomeIndex(HttpContext http) =>
        string.Equals(http.GetRouteValue("controller") as string, "Home", StringComparison.OrdinalIgnoreCase)
        && string.Equals(http.GetRouteValue("action") as string, "Index", StringComparison.OrdinalIgnoreCase);
}

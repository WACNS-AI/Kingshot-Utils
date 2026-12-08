using Kingshot_Utils.Localization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Net.Http.Headers;

namespace Kingshot_Utils.Features.Access;

public static class AccessPolicies
{
    public const string Site = "SiteAccess";
}

/// <summary>
/// The site-wide access rule, the fallback policy for every endpoint without its own [Authorize] or [AllowAnonymous].
/// Satisfied for everyone unless the owner turned on <see cref="Settings.SiteSettings.RequireSignIn"/>; then only for a
/// signed-in account or the owner (or an anonymous visitor to a <see cref="PreviewableAttribute"/> page at the <c>preview</c> level).
/// </summary>
public sealed class SiteAccessRequirement : IAuthorizationRequirement;

/// <summary>
/// Reads the switch from the cached site settings (no database call once loaded). The fallback policy names no scheme, so
/// <see cref="AuthorizationHandlerContext.User"/> is the request's user: the site cookie (the default scheme), merged in
/// Program.cs with the break-glass Admin cookie, so the owner signed in either way always passes.
/// </summary>
public sealed class SiteAccessHandler(SafeSiteSettings settings, FeatureAccessStore access) : AuthorizationHandler<SiteAccessRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, SiteAccessRequirement requirement)
    {
        if (context.User.Identities.Any(i => i.IsAuthenticated) || !(await settings.GetAsync()).RequireSignIn)
        {
            context.Succeed(requirement);
            return;
        }

        // Behind the wall an anonymous visitor still reaches a previewable page whose feature is set to "preview": the filter
        // then renders the small stored-only preview (so a shared link works). Anything else keeps the wall.
        if ((context.Resource as HttpContext)?.GetEndpoint()?.Metadata.GetMetadata<PreviewableAttribute>() is { } previewable
            && await access.GetAsync(previewable.FeatureKey) is { } audience
            && FeatureAudience.TryParse(audience, out var parsed)
            && parsed.Level == AudienceLevel.Preview)
        {
            context.Succeed(requirement);
        }
    }

    /// <summary>
    /// What an anonymous visitor gets while the site is behind sign-in: a script asking for a fragment or data (it sent
    /// <c>X-Requested-With</c>, or asks for JSON and not HTML) gets a bare 401; anything else is sent to the sign-in page,
    /// which brings them back afterwards.
    /// </summary>
    public static void Challenge(HttpContext context)
    {
        var request = context.Request;
        if (IsScriptRequest(request))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        var returnUrl = Uri.EscapeDataString($"{request.PathBase}{request.Path}{request.QueryString}");
        context.Response.Redirect($"{request.PathBase}/signin?returnUrl={returnUrl}");
    }

    internal static bool IsScriptRequest(HttpRequest request)
    {
        if (request.Headers.ContainsKey("X-Requested-With"))
            return true;
        var accept = request.Headers[HeaderNames.Accept].ToString();
        return accept.Contains("application/json", StringComparison.OrdinalIgnoreCase)
            && !accept.Contains("text/html", StringComparison.OrdinalIgnoreCase);
    }
}

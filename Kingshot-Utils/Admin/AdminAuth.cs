using Kingshot_Utils.Features.Accounts;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;

namespace Kingshot_Utils.Admin;

public static class AdminAuth
{
    /// <summary>Cookie authentication scheme for the break-glass owner password login.</summary>
    public const string Scheme = "Admin";

    /// <summary>Authorization policy: an owner, by the site account's <c>owner</c> role or by the break-glass Admin cookie.</summary>
    public const string OwnerPolicy = "Owner";

    /// <summary>
    /// Authorization policy for managing events, sign-ups and lineups. The owner only for now; this is the one place an
    /// Officer role is added later (pipeline rule 2).
    /// </summary>
    public const string EventManagerPolicy = "EventManager";

    /// <summary>
    /// Authorization policy for managing the watchlist. The owner only for now; the one place an Officer role is added
    /// later (pipeline rule 2).
    /// </summary>
    public const string HistoryManagerPolicy = "HistoryManager";

    /// <summary>
    /// Authorization policy for recording Bear Hunts and their results. The owner only for now; the one place an Officer
    /// role is added later (pipeline rule 2).
    /// </summary>
    public const string BearHuntManagerPolicy = "BearHuntManager";

    /// <summary>Name of the break-glass cookie (read by the pipeline to decide whether to authenticate it).</summary>
    public const string CookieName = ".KingshotUtils.Admin";

    public const string LoginPath = "/admin/login";
    public const string ClaimPath = "/admin/claim";

    public static AuthorizationPolicy BuildEventManagerPolicy() =>
        new AuthorizationPolicyBuilder(AuthSchemes.User, Scheme).RequireAuthenticatedUser().RequireRole(Roles.Owner).Build();

    public static AuthorizationPolicy BuildHistoryManagerPolicy() =>
        new AuthorizationPolicyBuilder(AuthSchemes.User, Scheme).RequireAuthenticatedUser().RequireRole(Roles.Owner).Build();

    public static AuthorizationPolicy BuildBearHuntManagerPolicy() =>
        new AuthorizationPolicyBuilder(AuthSchemes.User, Scheme).RequireAuthenticatedUser().RequireRole(Roles.Owner).Build();

    public static AuthorizationPolicy BuildOwnerPolicy() =>
        new AuthorizationPolicyBuilder(AuthSchemes.User, Scheme).RequireAuthenticatedUser().RequireRole(Roles.Owner).Build();

    /// <summary>
    /// The Owner policy names two cookie schemes, and the stock handler would challenge both and send people to whichever
    /// answered last. This sends an anonymous visitor to /signin (which links to the break-glass login), a signed-in
    /// non-owner to the claim form while no owner exists, and otherwise answers 403.
    /// </summary>
    public sealed class OwnerResultHandler : IAuthorizationMiddlewareResultHandler
    {
        private readonly AuthorizationMiddlewareResultHandler _default = new();

        public async Task HandleAsync(
            RequestDelegate next,
            HttpContext context,
            AuthorizationPolicy policy,
            PolicyAuthorizationResult authorizeResult
        )
        {
            // The site-wide sign-in switch (the fallback policy): its own challenge, which answers scripts with a 401.
            if (authorizeResult.Challenged && policy.Requirements.Any(r => r is Kingshot_Utils.Features.Access.SiteAccessRequirement))
            {
                Kingshot_Utils.Features.Access.SiteAccessHandler.Challenge(context);
                return;
            }

            if (authorizeResult.Succeeded || !policy.AuthenticationSchemes.Contains(Scheme))
            {
                await _default.HandleAsync(next, context, policy, authorizeResult);
                return;
            }

            var request = context.Request;
            if (authorizeResult.Challenged)
            {
                var returnUrl = Uri.EscapeDataString($"{request.PathBase}{request.Path}{request.QueryString}");
                context.Response.Redirect($"{request.PathBase}/signin?returnUrl={returnUrl}");
                return;
            }

            var accounts = context.RequestServices.GetRequiredService<AccountService>();
            if (!await accounts.OwnerExistsAsync(context.RequestAborted))
            {
                context.Response.Redirect($"{request.PathBase}{ClaimPath}");
                return;
            }

            context.Response.StatusCode = StatusCodes.Status403Forbidden;
        }
    }
}

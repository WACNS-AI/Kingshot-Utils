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
    /// Authorization policy for the staff areas: the owner (owner role or break-glass Admin cookie), or a manager while
    /// <c>ManagerRoleEnabled</c> is on. A manager gets read access only (GET/HEAD) unless <c>ManagerCanChange</c> is on. It is
    /// applied only to the areas the manager design lists; everything else stays on <see cref="OwnerPolicy"/> (fail closed).
    /// </summary>
    public const string StaffPolicy = "Staff";

    /// <summary>
    /// For imperative checks that decide whether to show manage buttons: passes for the owner, and for a manager only while managers may
    /// change things. Never used as an <c>[Authorize]</c> gate (the method rule of <see cref="StaffPolicy"/> already covers requests).
    /// </summary>
    public const string StaffChangePolicy = "StaffChange";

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

    // Events, watchlist and Bear Hunt are staff areas, so their policies are the staff policy.
    public static AuthorizationPolicy BuildEventManagerPolicy() => BuildStaffPolicy();

    public static AuthorizationPolicy BuildHistoryManagerPolicy() => BuildStaffPolicy();

    public static AuthorizationPolicy BuildBearHuntManagerPolicy() => BuildStaffPolicy();

    public static AuthorizationPolicy BuildStaffPolicy() =>
        new AuthorizationPolicyBuilder(AuthSchemes.User, Scheme).RequireAuthenticatedUser().AddRequirements(new StaffRequirement()).Build();

    /// <summary>Like <see cref="BuildStaffPolicy"/> but for the question "could this caller change things?", whatever the method.</summary>
    public static AuthorizationPolicy BuildStaffChangePolicy() =>
        new AuthorizationPolicyBuilder(AuthSchemes.User, Scheme).RequireAuthenticatedUser().AddRequirements(new StaffRequirement(true)).Build();

    /// <summary>True for the policies that staff (managers included) may pass; the audit filter records their changes.</summary>
    public static bool IsStaffAreaPolicy(string? policy) =>
        policy is StaffPolicy or EventManagerPolicy or HistoryManagerPolicy or BearHuntManagerPolicy;

    public static AuthorizationPolicy BuildOwnerPolicy() =>
        new AuthorizationPolicyBuilder(AuthSchemes.User, Scheme).RequireAuthenticatedUser().RequireRole(Roles.Owner).Build();

    /// <summary>
    /// Marker for <see cref="StaffHandler"/>. <paramref name="RequireChange"/>: the caller must be allowed to change things, whatever the
    /// request method (for showing manage buttons: would a POST be accepted?).
    /// </summary>
    public sealed record StaffRequirement(bool RequireChange = false) : IAuthorizationRequirement;

    /// <summary>
    /// Decides the staff policies at request time: the owner always passes; a manager passes only while the role is switched on and the
    /// database still says the account holds it (the cookie claim alone is not trusted), and (unless changes are allowed) only for GET and HEAD.
    /// </summary>
    public sealed class StaffHandler(ManagerAccess access, IHttpContextAccessor http, ILogger<StaffHandler> logger)
        : AuthorizationHandler<StaffRequirement>
    {
        protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, StaffRequirement requirement)
        {
            var identities = context.User.Identities.Where(i => i.IsAuthenticated).ToList();
            if (identities.Count == 0)
                return;

            var owner = identities.Any(i => i.AuthenticationType == Scheme || i.HasClaim(i.RoleClaimType, Roles.Owner));
            if (owner)
            {
                context.Succeed(requirement);
                return;
            }

            var site = identities.FirstOrDefault(i => i.HasClaim(i.RoleClaimType, Roles.Manager));
            if (
                site is null
                || !long.TryParse(site.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var userId)
            )
                return;

            try
            {
                var ct = http.HttpContext?.RequestAborted ?? CancellationToken.None;
                var switches = await access.GetSwitchesAsync(ct);
                if (!switches.RoleEnabled || !await access.HoldsRoleAsync(userId, ct))
                    return;

                if (switches.CanChange)
                {
                    context.Succeed(requirement);
                    return;
                }

                if (requirement.RequireChange)
                    return;

                var httpContext = context.Resource as HttpContext ?? http.HttpContext;
                var method = httpContext?.Request.Method;
                if (method is not null && (HttpMethods.IsGet(method) || HttpMethods.IsHead(method)))
                    context.Succeed(requirement);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Fail closed: when the answer cannot be read, a manager gets nothing.
                logger.LogWarning(ex, "Could not check the manager role; refusing.");
            }
        }
    }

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

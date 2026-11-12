using Microsoft.AspNetCore.Authorization;

namespace Kingshot_Utils.Access;

public static class AccessPolicies
{
    public const string Site = "SiteAccess";
}

/// <summary>Seam for future site-wide access rules (spec section 6). Always satisfied for now.</summary>
public sealed class SiteAccessRequirement : IAuthorizationRequirement;

public sealed class SiteAccessHandler : AuthorizationHandler<SiteAccessRequirement>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, SiteAccessRequirement requirement)
    {
        context.Succeed(requirement);
        return Task.CompletedTask;
    }
}

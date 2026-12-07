using Kingshot_Utils.Features.Plans;
using System.Globalization;
using System.Security.Claims;
using Kingshot_Utils.Admin;

namespace Kingshot_Utils.Features.Accounts;

/// <summary>
/// Who is making this request, read from the authenticated principal. The owner's break-glass Admin cookie counts as
/// owner with no <see cref="UserId"/>; a site account is owner only through the <c>owner</c> role. The principal may carry
/// both identities (a signed-in account that also holds the Admin cookie).
/// </summary>
public sealed class CurrentVisitor
{
    private readonly PlanService? _plans;

    public CurrentVisitor(ClaimsPrincipal? principal, PlanService? plans = null)
    {
        _plans = plans;
        var identities = principal?.Identities.Where(i => i.IsAuthenticated).ToList() ?? [];
        if (identities.Count == 0)
        {
            return;
        }

        IsSignedIn = true;
        var isAdminCookie = identities.Any(i => i.AuthenticationType == AdminAuth.Scheme);
        Roles = identities.SelectMany(i => i.FindAll(i.RoleClaimType)).Select(c => c.Value).Distinct(StringComparer.Ordinal).ToList();
        IsOwner = isAdminCookie || Roles.Contains(Accounts.Roles.Owner);
        HoldsManagerRole = !IsOwner && Roles.Contains(Accounts.Roles.Manager);

        var site = identities.FirstOrDefault(i => i.AuthenticationType != AdminAuth.Scheme);
        if (
            site is not null
            && long.TryParse(site.FindFirst(ClaimTypes.NameIdentifier)?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var id)
        )
        {
            UserId = id;
            DisplayName = site.Name;
            AvatarUrl = Accounts.AvatarUrl.Safe(site.FindFirst(UserSignIn.AvatarClaim)?.Value);
        }
    }

    /// <summary>The plan in force for this visitor: their unexpired assignment, else the default (anonymous visitors included).</summary>
    public Task<Plan> GetPlanAsync(CancellationToken ct = default) =>
        (_plans ?? throw new InvalidOperationException("CurrentVisitor was created without a PlanService.")).EffectiveFor(UserId, ct);

    public long? UserId { get; }
    public bool IsSignedIn { get; }
    public bool IsOwner { get; }

    /// <summary>
    /// The cookie says this account holds the manager role (and is not the owner). It ignores <c>ManagerRoleEnabled</c> and the
    /// database, and grants nothing: access is decided only by <see cref="AdminAuth.StaffPolicy"/> and its change variant.
    /// </summary>
    public bool HoldsManagerRole { get; }
    public IReadOnlyList<string> Roles { get; } = [];
    public string? DisplayName { get; }
    public string? AvatarUrl { get; }
}

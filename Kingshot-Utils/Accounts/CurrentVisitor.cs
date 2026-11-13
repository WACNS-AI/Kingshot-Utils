using System.Globalization;
using System.Security.Claims;
using Kingshot_Utils.Admin;

namespace Kingshot_Utils.Accounts;

/// <summary>
/// Who is making this request, read from the authenticated principal. The owner's break-glass Admin cookie counts as
/// owner with no <see cref="UserId"/>; a site account is owner only through the <c>owner</c> role. The principal may carry
/// both identities (a signed-in account that also holds the Admin cookie).
/// </summary>
public sealed class CurrentVisitor
{
    public CurrentVisitor(ClaimsPrincipal? principal)
    {
        var identities = principal?.Identities.Where(i => i.IsAuthenticated).ToList() ?? [];
        if (identities.Count == 0)
        {
            return;
        }

        IsSignedIn = true;
        var isAdminCookie = identities.Any(i => i.AuthenticationType == AdminAuth.Scheme);
        Roles = identities.SelectMany(i => i.FindAll(i.RoleClaimType)).Select(c => c.Value).Distinct(StringComparer.Ordinal).ToList();
        IsOwner = isAdminCookie || Roles.Contains(Accounts.Roles.Owner);

        var site = identities.FirstOrDefault(i => i.AuthenticationType != AdminAuth.Scheme);
        if (site is not null && long.TryParse(site.FindFirst(ClaimTypes.NameIdentifier)?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var id))
        {
            UserId = id;
            DisplayName = site.Name;
            AvatarUrl = Accounts.AvatarUrl.Safe(site.FindFirst(UserSignIn.AvatarClaim)?.Value);
        }
    }

    public long? UserId { get; }
    public bool IsSignedIn { get; }
    public bool IsOwner { get; }
    public IReadOnlyList<string> Roles { get; } = [];
    public string? DisplayName { get; }
    public string? AvatarUrl { get; }
}

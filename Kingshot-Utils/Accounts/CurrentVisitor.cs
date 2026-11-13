using System.Globalization;
using System.Security.Claims;
using Kingshot_Utils.Admin;

namespace Kingshot_Utils.Accounts;

/// <summary>
/// Who is making this request, read from the authenticated principal. The owner's break-glass Admin cookie counts as
/// owner with no <see cref="UserId"/>; a site account is owner only through the <c>owner</c> role.
/// </summary>
public sealed class CurrentVisitor
{
    public CurrentVisitor(ClaimsPrincipal? principal)
    {
        var identity = principal?.Identity;
        if (identity is not { IsAuthenticated: true })
        {
            return;
        }

        IsSignedIn = true;
        var isAdminCookie = identity.AuthenticationType == AdminAuth.Scheme;
        Roles = principal!.FindAll(ClaimTypes.Role).Select(c => c.Value).Distinct(StringComparer.Ordinal).ToList();
        IsOwner = isAdminCookie || Roles.Contains(Accounts.Roles.Owner);

        if (!isAdminCookie && long.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), NumberStyles.None, CultureInfo.InvariantCulture, out var id))
        {
            UserId = id;
            DisplayName = principal.Identity?.Name;
            AvatarUrl = Accounts.AvatarUrl.Safe(principal.FindFirstValue(UserSignIn.AvatarClaim));
        }
    }

    public long? UserId { get; }
    public bool IsSignedIn { get; }
    public bool IsOwner { get; }
    public IReadOnlyList<string> Roles { get; } = [];
    public string? DisplayName { get; }
    public string? AvatarUrl { get; }
}

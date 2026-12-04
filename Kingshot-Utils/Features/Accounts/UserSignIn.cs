using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;

namespace Kingshot_Utils.Features.Accounts;

/// <summary>Builds the site-cookie principal for an account and signs it in. The one place the cookie's claims are defined.</summary>
public static class UserSignIn
{
    /// <summary>The account's security stamp at sign-in; <see cref="SecurityStampValidator"/> compares it with the database.</summary>
    public const string StampClaim = "stamp";

    /// <summary>The account's avatar, only when it is a safe https URL (see <see cref="AvatarUrl"/>).</summary>
    public const string AvatarClaim = "avatar";

    /// <summary>Auth-property item: unix seconds of the last time the cookie was checked against the database.</summary>
    public const string IssuedItem = "issued";

    public static ClaimsPrincipal CreatePrincipal(UserAccount user)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.Id.ToString(CultureInfo.InvariantCulture)),
            new(ClaimTypes.Name, user.DisplayName),
            new(StampClaim, user.SecurityStamp),
        };
        claims.AddRange(user.Roles.Select(r => new Claim(ClaimTypes.Role, r)));
        if (AvatarUrl.Safe(user.AvatarUrl) is { } avatar)
        {
            claims.Add(new Claim(AvatarClaim, avatar));
        }

        return new ClaimsPrincipal(new ClaimsIdentity(claims, AuthSchemes.User, ClaimTypes.Name, ClaimTypes.Role));
    }

    public static Task SignInAsync(HttpContext context, UserAccount user, TimeProvider time)
    {
        var props = new AuthenticationProperties { IsPersistent = true };
        props.Items[IssuedItem] = time.GetUtcNow().ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        return context.SignInAsync(AuthSchemes.User, CreatePrincipal(user), props);
    }
}

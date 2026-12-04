using System.Security.Claims;

namespace Kingshot_Utils.Features.Accounts;

/// <summary>What an OAuth provider told us about the person who just signed in.</summary>
public sealed record ExternalIdentity(
    string Provider,
    string ProviderKey,
    string? DisplayName,
    string? Email,
    bool EmailVerified,
    string? AvatarUrl
)
{
    public static ExternalIdentity? FromPrincipal(string provider, ClaimsPrincipal p)
    {
        var key = p.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (string.IsNullOrWhiteSpace(key))
        {
            return null;
        }

        var email = Normalize(p.FindFirst(ClaimTypes.Email)?.Value);
        var verified =
            email is not null
            && provider switch
            {
                "Google" => p.FindFirst("email_verified")?.Value == "true",
                "Discord" => p.FindFirst("urn:discord:verified")?.Value == "true",
                _ => false, // Facebook (and anything else) gives no verification flag
            };

        // Google: urn:google:picture (handler default). Discord: the package's avatar URL claim. Facebook: "picture" (see ProviderClaims).
        var avatar =
            p.FindFirst("urn:google:picture")?.Value
            ?? p.FindFirst(ProviderClaims.DiscordAvatarUrl)?.Value
            ?? p.FindFirst("picture")?.Value;
        var name = p.FindFirst(ClaimTypes.Name)?.Value;
        return new ExternalIdentity(
            provider,
            key,
            string.IsNullOrWhiteSpace(name) ? null : name.Trim(),
            email,
            verified,
            string.IsNullOrWhiteSpace(avatar) ? null : avatar
        );
    }

    internal static string? Normalize(string? email)
    {
        var e = email?.Trim().ToLowerInvariant();
        return string.IsNullOrEmpty(e) || e.Length > 254 ? null : e; // over-long emails count as absent so inserts cannot fail
    }
}

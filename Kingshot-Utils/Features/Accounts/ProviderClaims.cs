using System.Text.Json;

namespace Kingshot_Utils.Features.Accounts;

/// <summary>JSON-to-claim mappers for the provider handlers, producing the exact strings <see cref="ExternalIdentity.FromPrincipal"/> reads.</summary>
public static class ProviderClaims
{
    /// <summary>A JSON boolean (or "true" string) as the lowercase "true"/"false"; JsonElement.ToString() would give "True".</summary>
    public static Func<JsonElement, string?> Verified(string property) =>
        user =>
            user.ValueKind == JsonValueKind.Object
            && user.TryGetProperty(property, out var v)
            && (
                v.ValueKind == JsonValueKind.True
                || (v.ValueKind == JsonValueKind.String && string.Equals(v.GetString(), "true", StringComparison.OrdinalIgnoreCase))
            )
                ? "true"
                : "false";

    /// <summary>Claim carrying the Discord avatar URL (the package only exposes the avatar hash).</summary>
    public const string DiscordAvatarUrl = "urn:discord:avatar:url";

    /// <summary>Discord's CDN URL from the user's <c>id</c> and <c>avatar</c> hash; null when the account has no custom avatar.</summary>
    public static string? DiscordAvatar(JsonElement user) =>
        user.ValueKind == JsonValueKind.Object
        && user.TryGetProperty("id", out var id)
        && id.ValueKind == JsonValueKind.String
        && user.TryGetProperty("avatar", out var hash)
        && hash.ValueKind == JsonValueKind.String
        && id.GetString() is { Length: > 0 } uid
        && hash.GetString() is { Length: > 0 } h
            ? $"https://cdn.discordapp.com/avatars/{Uri.EscapeDataString(uid)}/{Uri.EscapeDataString(h)}.png"
            : null;

    /// <summary>Facebook nests the avatar as <c>picture.data.url</c>.</summary>
    public static string? FacebookPicture(JsonElement user) =>
        user.ValueKind == JsonValueKind.Object
        && user.TryGetProperty("picture", out var p)
        && p.ValueKind == JsonValueKind.Object
        && p.TryGetProperty("data", out var d)
        && d.ValueKind == JsonValueKind.Object
        && d.TryGetProperty("url", out var u)
        && u.ValueKind == JsonValueKind.String
            ? u.GetString()
            : null;
}

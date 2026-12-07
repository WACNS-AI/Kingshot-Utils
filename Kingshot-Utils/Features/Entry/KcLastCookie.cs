using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.WebUtilities;

namespace Kingshot_Utils.Features.Entry;

/// <summary>What the <c>kc_last</c> cookie holds: public game identifiers only, never a player or user id.</summary>
public sealed record KcLast(int Kid, int? AllianceKid, string? Tag);

/// <summary>
/// The format of the <c>kc_last</c> cookie: <c>v1.{kid}.{allianceKid}.{tagBase64Url}</c>, the alliance parts empty when unknown.
/// Reading is strict: anything that is not exactly that shape is treated as "nothing remembered", so a forged or damaged value
/// can at worst pick a default page (a forged kingdom shows "No kingdom n found").
/// </summary>
public static class KcLastCookie
{
    public const string Name = "kc_last";
    public const string Version = "v1";

    /// <summary>The longest alliance tag the cookie will hold or accept, in characters.</summary>
    public const int MaxTagLength = 24;

    /// <summary>The longest whole cookie value read; anything longer is dropped without parsing.</summary>
    public const int MaxValueLength = 96;

    public static string Format(int kid, (int Kid, string Tag)? alliance)
    {
        var inv = CultureInfo.InvariantCulture;
        if (alliance is not { } a || !IsTag(a.Tag) || a.Kid <= 0)
            return $"{Version}.{kid.ToString(inv)}..";
        return $"{Version}.{kid.ToString(inv)}.{a.Kid.ToString(inv)}.{WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(a.Tag.Trim()))}";
    }

    public static KcLast? Parse(string? value)
    {
        if (string.IsNullOrEmpty(value) || value.Length > MaxValueLength)
            return null;
        var parts = value.Split('.');
        if (parts.Length != 4 || parts[0] != Version || !TryKid(parts[1], out var kid))
            return null;

        // The kingdom stands on its own; a damaged alliance part only costs the alliance.
        if (TryKid(parts[2], out var allianceKid) && TryTag(parts[3], out var tag))
            return new KcLast(kid, allianceKid, tag);
        return new KcLast(kid, null, null);
    }

    private static bool TryKid(string text, out int kid)
    {
        kid = 0;
        return text.Length is >= 1 and <= 9
            && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out kid)
            && kid > 0;
    }

    private static bool TryTag(string text, out string tag)
    {
        tag = string.Empty;
        if (text.Length == 0 || text.Length > MaxValueLength)
            return false;
        try
        {
            var decoded = new UTF8Encoding(false, true).GetString(WebEncoders.Base64UrlDecode(text));
            if (!IsTag(decoded))
                return false;
            tag = decoded.Trim();
            return true;
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException)
        {
            return false;
        }
    }

    private static bool IsTag(string tag) =>
        tag.Trim() is { Length: > 0 and <= MaxTagLength } t && !t.Any(char.IsControl);
}

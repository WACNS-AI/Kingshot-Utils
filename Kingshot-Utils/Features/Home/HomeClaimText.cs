using System.Globalization;

namespace Kingshot_Utils.Features.Home;

/// <summary>
/// Reads the "Claim from Home" result the controller leaves in TempData: <c>{Redeemed},{Already},{Attention},{Stop}</c>,
/// where Stop is the <see cref="ClaimStop"/> name. Anything else reads as null, so nothing is shown for it.
/// </summary>
public static class HomeClaimText
{
    public static ClaimAllResult? Parse(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return null;

        var parts = text.Split(',');
        if (parts.Length != 4)
            return null;

        if (!TryCount(parts[0], out var redeemed) || !TryCount(parts[1], out var already) || !TryCount(parts[2], out var attention))
            return null;

        if (!Enum.TryParse<ClaimStop>(parts[3], ignoreCase: false, out var stop) || !Enum.IsDefined(stop))
            return null;

        return new ClaimAllResult(redeemed, already, attention, stop);
    }

    private static bool TryCount(string text, out int value) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value) && value >= 0;
}

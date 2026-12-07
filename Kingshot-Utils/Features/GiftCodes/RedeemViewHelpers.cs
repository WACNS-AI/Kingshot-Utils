using System.Globalization;

namespace Kingshot_Utils.Features.GiftCodes;

/// <summary>Number and time formats the redeem pages share (imported into each view and partial with <c>@using static</c>).</summary>
public static class RedeemViewHelpers
{
    public static string Iso(DateTime d) => d.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    public static string Plain(DateTime d) => d.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + " UTC";

    public static string Num(long v) => v.ToString("N0", CultureInfo.CurrentCulture);
}

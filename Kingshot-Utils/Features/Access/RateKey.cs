using System.Globalization;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.Plans;

namespace Kingshot_Utils.Features.Access;

/// <summary>
/// Who a request counts as for the rate limiter. <see cref="Value"/> is <c>u:{userId}</c> for a signed-in site account and
/// <c>ip:{address}</c> otherwise; <see cref="Address"/> is always the connection address; <see cref="PlanMultiplierPercent"/> is the
/// account's plan multiplier (100 for an anonymous visitor).
/// </summary>
public readonly record struct RateKey(string Value, bool IsUser, string Address, int PlanMultiplierPercent);

public static class RateKeys
{
    /// <summary>Reads the principal and the in-memory plan snapshot only; never the database, so the limiter's partition function can call it.</summary>
    public static RateKey For(HttpContext http)
    {
        var address = VisitorKey.Address(http);
        if (new CurrentVisitor(http.User).UserId is not { } id)
            return new RateKey("ip:" + address, false, address, PlanRateSnapshot.NeutralPercent);
        var percent = http.RequestServices.GetService<PlanRateSnapshot>()?.PercentFor(id) ?? PlanRateSnapshot.NeutralPercent;
        return new RateKey("u:" + id.ToString(CultureInfo.InvariantCulture), true, address, percent);
    }

    /// <summary>The owner is not limited: the same rule <see cref="VisitorKey.For"/> uses.</summary>
    public static bool IsExempt(HttpContext http) => VisitorKey.For(http) is null;
}

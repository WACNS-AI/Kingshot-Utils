using Kingshot_Utils.Localization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Features.Access;

/// <summary>
/// The <c>kingdom.browse-other</c> rule: opening a kingdom other than the site's home kingdom may be limited. With no home
/// kingdom configured nothing is "other", so nothing is restricted. A signed-in player's own home kingdom is never "other" for them.
/// </summary>
public sealed class BrowseOtherGate(IAccessService access, SafeSiteSettings settings, Kingshot_Utils.Features.Accounts.HomeKingdomResolver? homes = null)
{
    public const string Feature = "kingdom.browse-other";

    /// <summary>The gate that blocks the visitor from <paramref name="kid"/>, or null when they may open it.</summary>
    public async Task<FeatureGate?> BlockedAsync(int kid, CancellationToken ct = default)
    {
        var home = (await settings.GetAsync(ct)).HomeKingdomId;
        if (home is not > 0 || home == kid)
        {
            return null;
        }

        if (homes is not null && (await homes.PersonalAsync(ct))?.Kid == kid)
        {
            return null;
        }

        var gate = await access.GateAsync(Feature, ct);
        return gate is FeatureGate.Allowed ? null : gate;
    }
}

public static class GateResults
{
    /// <summary>What a controller returns for a blocked gate: the notice page (200) for sign-in and plan gates, 404 for a hidden feature.</summary>
    public static IActionResult GatePage(this Controller controller, FeatureGate gate) =>
        gate is FeatureGate.Hidden ? controller.NotFound() : controller.View("FeatureGatePage", gate.AsNotice());
}

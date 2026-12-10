using Kingshot_Utils.Admin;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Features.Intel.Targets.Controllers;

/// <summary>What the Targets and feeds page shows: the distinct entities members track beside the caps the daily job refreshes up to.</summary>
public sealed record AdminTargetsFeedsVm(TargetCounts Tracked, int PlayersCap, int AlliancesCap, int KingdomsCap);

/// <summary>Admin &gt; Community &gt; Targets and feeds (spec S4 §8): the My targets settings and "N tracked, cap M". Staff may open it; saving settings is the owner's.</summary>
[Route("admin/targets-feeds")]
[Authorize(Policy = AdminAuth.StaffPolicy)]
public sealed class AdminTargetsFeedsController(TargetStore store, ISettings settings) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken ct) =>
        View(
            new AdminTargetsFeedsVm(
                // Members' targets only: the caps apply to them, the owner's Featured entries are always refreshed and not capped.
                await store.UserDistinctCountsAsync(ct),
                await settings.GetAsync(TargetSettings.TrackedPlayersCap, ct),
                await settings.GetAsync(TargetSettings.TrackedAlliancesCap, ct),
                await settings.GetAsync(TargetSettings.TrackedKingdomsCap, ct)
            )
        );
}

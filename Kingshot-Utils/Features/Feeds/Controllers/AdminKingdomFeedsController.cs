using Kingshot_Utils.Admin;
using Kingshot_Utils.Diagnostics;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Features.Feeds.Controllers;

/// <summary>One feed's panel. <see cref="Test"/> is set only in the answer to its test read.</summary>
public sealed record FeedPanelVm(string Key, string TitleKey, IReadOnlyList<FeedFact> Facts, IReadOnlyList<FeedProbeStep>? Test);

public sealed record AdminKingdomFeedsVm(IReadOnlyList<FeedPanelVm> Feeds, bool CanTest);

/// <summary>
/// Admin &gt; Data sources &gt; Kingdom feeds (kingdom feeds spec §3): each feed's state and settings, and the owner's test read. Staff may
/// open it; saving settings and testing are the owner's. Opening it asks the source nothing.
/// </summary>
[Route("admin/kingdom-feeds")]
[Authorize(Policy = AdminAuth.StaffPolicy)]
public sealed class AdminKingdomFeedsController(IEnumerable<IFeedPanel> panels, FeedProbe probe, IAuthorizationService authorization) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken ct) => View(await PageAsync(null, null, ct));

    // Every POST to an owner action is written to the audit log (AuditFilter): who, and the feed.
    [HttpPost("{feed}/test")]
    [Authorize(Policy = AdminAuth.OwnerPolicy)]
    [ValidateAntiForgeryToken]
    [RequestDeadline(DeadlineKind.Long)] // live calls, each between two reads of /usage
    public async Task<IActionResult> Test(string feed, CancellationToken ct)
    {
        if (panels.FirstOrDefault(p => p.Key == feed) is not { } panel)
            return NotFound();
        var steps = await probe.RunAsync(panel, ct);
        return View(nameof(Index), await PageAsync(panel.Key, steps, ct));
    }

    private async Task<AdminKingdomFeedsVm> PageAsync(string? tested, IReadOnlyList<FeedProbeStep>? steps, CancellationToken ct)
    {
        var feeds = new List<FeedPanelVm>();
        foreach (var panel in panels)
            feeds.Add(new FeedPanelVm(panel.Key, panel.TitleKey, await panel.FactsAsync(ct), panel.Key == tested ? steps : null));
        var owner = (await authorization.AuthorizeAsync(User, AdminAuth.OwnerPolicy)).Succeeded;
        return new AdminKingdomFeedsVm(feeds, owner);
    }
}

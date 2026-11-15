using Kingshot_Utils.Access;
using Kingshot_Utils.Admin;
using Kingshot_Utils.BearHunt;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Controllers;

/// <param name="Rules">The owner's thresholds, shown next to each list so members know what it means.</param>
/// <param name="Window">How many latest hunts the views look at.</param>
public sealed record BearHuntPageVm(BearHuntReport Report, BearHuntRules Rules, int Window, string? Intro, bool CanManage);

public sealed record BearHuntHuntVm(Hunt Hunt, HuntSummary Summary, IReadOnlyList<HuntEntry> Entries, bool CanManage);

/// <summary>The public Bear Hunt report (main spec §7.14) and each hunt's results. Viewing is a Feature access key.</summary>
[Route("bear-hunt")]
[RequireFeature(BearHuntFeatures.View)]
public sealed class BearHuntController(BearHuntService bearHunt, IAuthorizationService authorization) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var (report, s) = await bearHunt.ReportAsync(ct);
        return View(new BearHuntPageVm(report, BearHuntRules.From(s), s.BearHuntRecentHunts, s.BearHuntIntro, await CanManageAsync()));
    }

    [HttpGet("{id:long}")]
    public async Task<IActionResult> Hunt(long id, CancellationToken ct) =>
        await bearHunt.HuntAsync(id, ct) is var (hunt, summary, entries)
            ? View(new BearHuntHuntVm(hunt, summary, entries, await CanManageAsync()))
            : NotFound();

    private async Task<bool> CanManageAsync() => (await authorization.AuthorizeAsync(User, AdminAuth.BearHuntManagerPolicy)).Succeeded;
}

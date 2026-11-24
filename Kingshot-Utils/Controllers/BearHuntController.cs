using Kingshot_Utils.Access;
using Kingshot_Utils.Admin;
using Kingshot_Utils.BearHunt;
using Kingshot_Utils.Paging;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Controllers;

/// <param name="Rules">The owner's thresholds, shown next to each list so members know what it means.</param>
/// <param name="Window">How many latest hunts the report looks at.</param>
/// <param name="Hunts">Every hunt, newest first, one page (SQL).</param>
/// <param name="Attendance">Per-player aggregates over the window, one page (sliced in memory).</param>
public sealed record BearHuntPageVm(
    BearHuntReport Report,
    BearHuntRules Rules,
    int Window,
    string? Intro,
    bool CanManage,
    Paged<HuntSummary> Hunts,
    Paged<PlayerAttendance> Attendance,
    Paged<UnreliablePlayer> Unreliable,
    Paged<PromotionCandidate> Promotion
);

public sealed record BearHuntHuntVm(Hunt Hunt, HuntSummary Summary, Paged<HuntEntry> Entries, string Sort, bool CanManage);

/// <summary>The public Bear Hunt report (main spec §7.14) and each hunt's results. Viewing is a Feature access key.</summary>
[Route("bear-hunt")]
[RequireFeature(BearHuntFeatures.View)]
public sealed class BearHuntController(BearHuntService bearHunt, IAuthorizationService authorization, ISiteSettingsService settings)
    : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(int? hunts, int? attendance, int? unreliable, int? promotion, CancellationToken ct)
    {
        var (report, s) = await bearHunt.ReportAsync(ct);
        var size = s.ListPageSize;
        var pageHunts = await bearHunt.HuntsPageAsync(PageRequest.From(hunts, size), ct);
        return View(
            new BearHuntPageVm(
                report,
                BearHuntRules.From(s),
                s.BearHuntRecentHunts,
                s.BearHuntIntro,
                await CanManageAsync(),
                pageHunts,
                ListSlice.Of(report.Attendance, PageRequest.From(attendance, size)),
                ListSlice.Of(report.Unreliable, PageRequest.From(unreliable, size)),
                ListSlice.Of(report.Promotion, PageRequest.From(promotion, size))
            )
        );
    }

    [HttpGet("{id:long}")]
    public async Task<IActionResult> Hunt(long id, string? sort, int? page, CancellationToken ct)
    {
        var order = sort is "rank" or "row" ? sort : "damage";
        var size = (await settings.GetAsync(ct)).ListPageSize;
        return await bearHunt.HuntPageAsync(id, order, PageRequest.From(page, size), ct) is var (hunt, summary, entries)
            ? View(new BearHuntHuntVm(hunt, summary, entries, order, await CanManageAsync()))
            : NotFound();
    }

    private async Task<bool> CanManageAsync() => (await authorization.AuthorizeAsync(User, AdminAuth.BearHuntManagerPolicy)).Succeeded;
}

using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Admin;
using Kingshot_Utils.Features.BearHunt;
using Kingshot_Utils.Paging;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Features.BearHunt.Controllers;

/// <summary>The public Bear Hunt report (main spec §7.14) and each hunt's results. Viewing is a Feature access key.</summary>
[Route("bear-hunt")]
[RequireFeature(BearHuntFeatures.View)]
public sealed class BearHuntController(
    BearHuntService bearHunt,
    IAuthorizationService authorization,
    ISiteSettingsService settings,
    Kingshot_Utils.Features.Events.GameCalendarService calendar,
    TimeProvider time,
    IAccessService access
)
    : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(int? hunts, int? attendance, int? unreliable, int? promotion, CancellationToken ct)
    {
        var (report, s) = await bearHunt.ReportAsync(ct);
        var size = s.ListPageSize;
        var pageHunts = await bearHunt.HuntsPageAsync(PageRequest.From(hunts, size), ct);
        var now = time.GetUtcNow().UtcDateTime;
        DateTime? nextHunt = pageHunts.Items.Where(x => x.Hunt.HuntUtc > now).Select(x => (DateTime?)x.Hunt.HuntUtc).OrderBy(x => x).FirstOrDefault();
        if (nextHunt is null && pageHunts.Total == 0 && await access.CanAsync(Kingshot_Utils.Features.Events.EventFeatures.Calendar, ct))
        {
            // No hunt is stored: the next calendar event named like a bear hunt (the schedule's own words), if any.
            try
            {
                nextHunt = (await calendar.GetAsync(System.Globalization.CultureInfo.CurrentUICulture, ct))
                    .Items.FirstOrDefault(i => i.StartsUtc > now && (i.TypeSlug.Contains("bear", StringComparison.OrdinalIgnoreCase) || i.Name.Contains("bear", StringComparison.OrdinalIgnoreCase)))
                    ?.StartsUtc;
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { }
        }
        return View(
            new BearHuntPageVm(
                report,
                BearHuntRules.From(s),
                s.BearHuntRecentHunts,
                s.BearHuntIntro,
                await CanManageAsync(),
                pageHunts,
                BearHuntSlice.Of(report.Attendance, PageRequest.From(attendance, size)),
                BearHuntSlice.Of(report.Unreliable, PageRequest.From(unreliable, size)),
                BearHuntSlice.Of(report.Promotion, PageRequest.From(promotion, size))
            )
            {
                NextHuntUtc = nextHunt,
            }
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

    private async Task<bool> CanManageAsync() => (await authorization.AuthorizeAsync(User, AdminAuth.StaffChangePolicy)).Succeeded;
}

using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Alliances;
using Kingshot_Utils.Features.Input;
using Kingshot_Utils.Features.Privacy;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.Paging;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Kingshot_Utils.Features.Alliances.Controllers;

[Route("alliances")]
[EnableRateLimiting(LiveApiRateLimiting.PolicyName)]
[ListsPlayers(PrivacySurface.Roster)]
public sealed class AlliancesController(
    AllianceService alliances,
    IAccessService access,
    ISiteSettingsService settings,
    Kingshot_Utils.Features.Privacy.IPlayerPrivacy privacy,
    Kingshot_Utils.Features.Access.Preview.PreviewBuilder preview,
    Kingshot_Utils.Features.Insights.IInsightEngine insights
) : Controller
{
    [HttpGet("compare"), RequireFeature("alliance.compare")]
    public async Task<IActionResult> Compare(string? a, string? b, CancellationToken ct)
    {
        if (!TryParseSide(a, out var sideA) || !TryParseSide(b, out var sideB))
        {
            return Redirect(
                "/intel/compare?type=alliances&bad=1&a="
                    + Uri.EscapeDataString(a ?? "")
                    + "&b="
                    + Uri.EscapeDataString(b ?? "")
                    + "#compare-a"
            );
        }

        var page = await alliances.CompareAsync(sideA, sideB, ct);
        return View(new AllianceComparePageVm(a!.Trim(), b!.Trim(), page));
    }

    [
        HttpGet("{kid:int}/{tag}"),
        RequireFeature("alliance.lookup"),
        Previewable("alliance.lookup"),
        ServiceFilter(typeof(Kingshot_Utils.Features.Entry.RememberVisitFilter))
    ]
    public async Task<IActionResult> Details(int kid, string tag, string? sort, string? dir, int? page, string? open, CancellationToken ct)
    {
        if (
            !IdParsing.TryParseKingdomId(kid.ToString(System.Globalization.CultureInfo.InvariantCulture), out var kingdom)
            || !IdParsing.TryParseAllianceTag(tag, out var parsedTag)
        )
        {
            // Not a kingdom and tag the site can parse: the Intel page searches the text.
            return Redirect(
                "/intel?type=alliances&q="
                    + Uri.EscapeDataString(kid.ToString(System.Globalization.CultureInfo.InvariantCulture) + " " + tag)
            );
        }

        var data = await alliances.GetAsync(kingdom, parsedTag, ct);
        // A signed-out visitor at the preview level gets the header and the card, never the roster.
        if (Kingshot_Utils.Features.Access.Preview.PreviewMode.IsOn(HttpContext))
        {
            if (data.Model is not { } found)
                return View("~/Views/Shared/PreviewPage.cshtml", preview.AllianceNotStored(kingdom, parsedTag));
            // The best stored verdict lines for this alliance (stored data only; the engine makes no MightPulse call).
            var insight = await insights.AllianceAsync(kingdom, parsedTag, ct);
            var lines = await preview.VerdictsAsync(insight.Verdicts, access, ct);
            return View("~/Views/Shared/PreviewPage.cshtml", preview.Alliance(found, lines));
        }

        if (data.Status == MightPulseStatus.NotFound)
        {
            Response.StatusCode = StatusCodes.Status404NotFound;
        }

        var rosterSort = RosterPaging.ParseSort(sort);
        var descending = RosterPaging.ParseDescending(dir, rosterSort);
        var removed = await privacy.OptedOutGovernorIdsAsync(ct);
        Paged<AllianceMemberVm>? members = null;
        if (data.Model is { } alliance)
        {
            var siteSettings = await settings.GetAsync(ct);
            // A roster up to the show-all limit is one page with every member; a larger one is paged.
            var request = RosterPaging.RequestFor(alliance.Roster.Count, siteSettings.RosterShowAllMax, page, siteSettings.ListPageSize);
            // A removed member keeps its place in the order, but its name must not decide where it sits.
            var shown = await privacy.FilterAsync(alliance.Roster, m => PlayerRef.OfGovernor(m.GovernorId), PrivacySurface.Roster, ct);
            var roster = shown.Select(m => removed.Contains(m.GovernorId) ? m with { NickName = null } : m).ToList();
            members = RosterPaging.Page(roster, rosterSort, descending, request);
            // A page past the last one goes to the last page, keeping the sort, so a stale link still lands on rows.
            if (members.IsEmpty && members.Total > 0 && members.Page > 1)
                return RedirectToAction(
                    nameof(Details),
                    new
                    {
                        kid = kingdom,
                        tag = parsedTag,
                        sort,
                        dir,
                        page = members.Pages,
                    }
                );
        }

        return View(
            new AllianceDetailsPageVm(
                kingdom,
                parsedTag,
                data,
                await access.CanAsync("player.full-image", ct),
                removed,
                members,
                rosterSort,
                descending,
                string.Equals(open, "history", StringComparison.Ordinal)
            )
        );
    }

    /// <summary>"1241:ABC": kingdom id, a colon, then the tag (which may itself contain colons).</summary>
    private static bool TryParseSide(string? input, out (int kid, string tag) side)
    {
        side = default;
        var colon = input?.IndexOf(':') ?? -1;
        if (
            colon < 0
            || !IdParsing.TryParseKingdomId(input![..colon], out var kid)
            || !IdParsing.TryParseAllianceTag(input[(colon + 1)..], out var tag)
        )
        {
            return false;
        }

        side = (kid, tag);
        return true;
    }
}

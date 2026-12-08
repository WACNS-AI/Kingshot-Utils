using Kingshot_Utils.Features.Privacy;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Alliances;
using Kingshot_Utils.Features.Input;
using Kingshot_Utils.Features.Scout;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.Paging;
using Kingshot_Utils.Search;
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
    ScoutHubBuilder hub,
    SearchIndex search,
    ISiteSettingsService settings,
    Kingshot_Utils.Features.Privacy.IPlayerPrivacy privacy,
    Kingshot_Utils.Features.Access.Preview.PreviewBuilder preview
) : Controller
{
    [HttpGet(""), RequireFeature("alliance.lookup")]
    public async Task<IActionResult> Index(CancellationToken ct) =>
        View("~/Features/Scout/Views/Scout/Index.cshtml", await hub.BuildAsync("alliances", ct: ct));

    [HttpGet("lookup"), RequireFeature("alliance.lookup")]
    public async Task<IActionResult> Lookup(string? kid, string? tag, CancellationToken ct) =>
        IdParsing.TryParseKingdomId(kid, out var kingdom) && IdParsing.TryParseAllianceTag(tag, out var parsedTag)
            ? RedirectToAction(nameof(Details), new { kid = kingdom, tag = parsedTag })
            : await InvalidAsync(
                new AlliancesIndexVm
                {
                    Kid = kid,
                    Tag = tag,
                    LookupInvalid = true,
                },
                ct
            );

    [HttpGet("search"), RequireFeature("alliance.lookup")]
    public async Task<IActionResult> Search(string? q, int? page, CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        var text = (q ?? "").Trim();
        if (text.Length > 100)
            text = text[..100];
        // A tag can be a single character, so the minimum applies to names only when the text is longer than a tag.
        var tooShort = text.Length == 0;
        var request = PageRequest.From(page, s.ListPageSize);
        var hits = tooShort
            ? Paged<AllianceHit>.Of([], 0, request)
            : await search.SearchAlliancesPagedAsync(text, request, s.SearchMaxResults, ct);
        // A page past the last one goes to the last page, so a stale link still lands on results.
        if (hits.IsEmpty && hits.Total > 0 && hits.Page > 1)
            return RedirectToAction(nameof(Search), new { q = text, page = hits.Pages });
        return View(new AllianceSearchVm(text, hits, tooShort, s.SearchMaxResults));
    }

    /// <summary>Suggestions while the visitor types in an alliance search field: stored name and tag matches.</summary>
    [HttpGet("suggest"), RequireFeature("alliance.lookup")]
    [EnableRateLimiting(LiveApiRateLimiting.SuggestionsPolicyName)]
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public async Task<IActionResult> Suggest(string? q, CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        var text = SearchSuggestVm.Clean(q);
        var tooShort = text.Length == 0;
        IReadOnlyList<AllianceHit> hits = tooShort ? [] : await search.SearchAlliancesAsync(text, s.SearchSuggestResults, ct);
        return PartialView(
            "_SearchSuggest",
            new SearchSuggestVm("alliances", text, null, [], hits, tooShort, 1, "/alliances/search?q=" + Uri.EscapeDataString(text))
        );
    }

    [HttpGet("compare"), RequireFeature("alliance.compare")]
    public async Task<IActionResult> Compare(string? a, string? b, CancellationToken ct)
    {
        if (!TryParseSide(a, out var sideA) || !TryParseSide(b, out var sideB))
        {
            return await InvalidAsync(
                new AlliancesIndexVm
                {
                    CompareA = a,
                    CompareB = b,
                    CompareInvalid = true,
                },
                ct
            );
        }

        var page = await alliances.CompareAsync(sideA, sideB, ct);
        return View(new AllianceComparePageVm(a!.Trim(), b!.Trim(), page));
    }

    [HttpGet("{kid:int}/{tag}"), RequireFeature("alliance.lookup"), Previewable("alliance.lookup"), ServiceFilter(typeof(Kingshot_Utils.Features.Entry.RememberVisitFilter))]
    public async Task<IActionResult> Details(int kid, string tag, string? sort, string? dir, int? page, string? open, CancellationToken ct)
    {
        if (
            !IdParsing.TryParseKingdomId(kid.ToString(System.Globalization.CultureInfo.InvariantCulture), out var kingdom)
            || !IdParsing.TryParseAllianceTag(tag, out var parsedTag)
        )
        {
            return await InvalidAsync(
                new AlliancesIndexVm
                {
                    Kid = kid.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    Tag = tag,
                    LookupInvalid = true,
                },
                ct
            );
        }

        var data = await alliances.GetAsync(kingdom, parsedTag, ct);
        // A signed-out visitor at the preview level gets the header and the card, never the roster.
        if (Kingshot_Utils.Features.Access.Preview.PreviewMode.IsOn(HttpContext))
        {
            return View(
                "~/Views/Shared/PreviewPage.cshtml",
                data.Model is { } found ? preview.Alliance(found) : preview.AllianceNotStored(kingdom, parsedTag)
            );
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

    /// <summary>The scout hub with the failed form echoed back and its validation shown.</summary>
    private async Task<IActionResult> InvalidAsync(AlliancesIndexVm vm, CancellationToken ct) =>
        View("~/Features/Scout/Views/Scout/Index.cshtml", await hub.BuildAsync("alliances", alliances: vm, ct: ct));
}

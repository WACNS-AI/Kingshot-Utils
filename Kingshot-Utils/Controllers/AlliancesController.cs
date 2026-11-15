using Kingshot_Utils.Access;
using Kingshot_Utils.Features.Alliances;
using Kingshot_Utils.Features.Input;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.Search;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Kingshot_Utils.Controllers;

[Route("alliances")]
[EnableRateLimiting(LiveApiRateLimiting.PolicyName)]
public sealed class AlliancesController(
    AllianceService alliances,
    IAccessService access,
    SearchIndex search,
    ISiteSettingsService settings,
    Kingshot_Utils.Privacy.PlayerRemovals removals
) : Controller
{
    [HttpGet(""), RequireFeature("alliance.lookup")]
    public IActionResult Index() => View(new AlliancesIndexVm());

    [HttpGet("lookup"), RequireFeature("alliance.lookup")]
    public IActionResult Lookup(string? kid, string? tag) =>
        IdParsing.TryParseKingdomId(kid, out var kingdom) && IdParsing.TryParseAllianceTag(tag, out var parsedTag)
            ? RedirectToAction(nameof(Details), new { kid = kingdom, tag = parsedTag })
            : View(
                nameof(Index),
                new AlliancesIndexVm
                {
                    Kid = kid,
                    Tag = tag,
                    LookupInvalid = true,
                }
            );

    [HttpGet("search"), RequireFeature("alliance.lookup")]
    public async Task<IActionResult> Search(string? q, CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        var text = (q ?? "").Trim();
        if (text.Length > 100)
            text = text[..100];
        // A tag can be a single character, so the minimum applies to names only when the text is longer than a tag.
        var tooShort = text.Length == 0;
        IReadOnlyList<AllianceHit> hits = tooShort ? [] : await search.SearchAlliancesAsync(text, s.SearchMaxResults, ct);
        return View(new AllianceSearchVm(text, hits, tooShort, s.SearchMaxResults));
    }

    /// <summary>Suggestions while the visitor types in an alliance search field: stored name and tag matches.</summary>
    [HttpGet("suggest"), RequireFeature("alliance.lookup")]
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
            return View(
                nameof(Index),
                new AlliancesIndexVm
                {
                    CompareA = a,
                    CompareB = b,
                    CompareInvalid = true,
                }
            );
        }

        var page = await alliances.CompareAsync(sideA, sideB, ct);
        return View(new AllianceComparePageVm(a!.Trim(), b!.Trim(), page));
    }

    [HttpGet("{kid:int}/{tag}"), RequireFeature("alliance.lookup")]
    public async Task<IActionResult> Details(int kid, string tag, CancellationToken ct)
    {
        if (
            !IdParsing.TryParseKingdomId(kid.ToString(System.Globalization.CultureInfo.InvariantCulture), out var kingdom)
            || !IdParsing.TryParseAllianceTag(tag, out var parsedTag)
        )
        {
            return View(
                nameof(Index),
                new AlliancesIndexVm
                {
                    Kid = kid.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    Tag = tag,
                    LookupInvalid = true,
                }
            );
        }

        var page = await alliances.GetAsync(kingdom, parsedTag, ct);
        if (page.Status == MightPulseStatus.NotFound)
        {
            Response.StatusCode = StatusCodes.Status404NotFound;
        }

        return View(
            new AllianceDetailsPageVm(
                kingdom,
                parsedTag,
                page,
                await access.CanAsync("player.full-image", ct),
                await removals.RemovedGovernorIdsAsync(ct)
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

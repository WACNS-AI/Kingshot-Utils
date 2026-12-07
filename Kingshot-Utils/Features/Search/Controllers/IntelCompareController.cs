using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Alliances;
using Kingshot_Utils.Features.Players;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Features.Search.Controllers;

/// <summary>
/// <c>/intel/compare</c>: the Scout tab's Compare address, the one page that offers the player and the alliance compare forms (S3 §4.5).
/// <c>/intel</c> itself (the search) is <see cref="IntelController"/>. A compare that was given bad input (<c>/players/compare</c>, <c>/alliances/compare</c>)
/// comes back here with <c>bad=1</c> and the typed text, so the visitor sees the form again with its message.
/// </summary>
[Route("intel/compare")]
public sealed class IntelCompareController(IAccessService access) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Compare(string? type, string? a, string? b, string? ids, string? bad, CancellationToken ct)
    {
        // A compare is offered only while its lookup is visible and its compare gate is not Hidden.
        var players = await access.GateAsync("player.lookup", ct) is not FeatureGate.Hidden && await access.GateAsync("player.compare", ct) is not FeatureGate.Hidden;
        var alliances = await access.GateAsync("alliance.lookup", ct) is not FeatureGate.Hidden && await access.GateAsync("alliance.compare", ct) is not FeatureGate.Hidden;
        if (!players && !alliances)
            return NotFound();

        var chosen = type switch
        {
            "players" when players => "players",
            "alliances" when alliances => "alliances",
            _ => players ? "players" : "alliances",
        };
        // With no type asked for, a visitor who came with alliance sides (the old /scout?a=&b= address) lands on the alliance compare.
        if (type is null && alliances && (a is not null || b is not null))
            chosen = "alliances";

        var invalid = bad == "1";
        return View(
            "~/Features/Search/Views/Intel/Compare.cshtml",
            new IntelCompareVm(
                chosen,
                players,
                alliances,
                new LookupFormVm(ids, invalid && chosen == "players"),
                new AlliancesIndexVm { CompareA = a, CompareB = b, CompareInvalid = invalid && chosen == "alliances" }
            )
        );
    }
}

/// <summary>The compare page: which compares the visitor may use, the chosen one, and each form's echoed input.</summary>
public sealed record IntelCompareVm(string Type, bool ComparePlayers, bool CompareAlliances, LookupFormVm Players, AlliancesIndexVm Alliances);

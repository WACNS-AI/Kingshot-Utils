using Kingshot_Utils.Features.Alliances;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Features.Scout.Controllers;

/// <summary>
/// <c>/intel</c> and <c>/intel/compare</c>: the Scout tab's addresses (Search and Compare). Until the unified search replaces them they are
/// thin pages over the same hub as <c>/scout</c> (which keeps working), so nothing the visitor could do before is lost. <c>pick=mine</c> is
/// where <c>/alliance</c> sends a visitor whose alliance is not known: the hub for alliances with a line saying how to pick one.
/// </summary>
[Route("intel")]
public sealed class IntelController(ScoutHubBuilder hub) : Controller
{
    private const string View_ = "~/Features/Scout/Views/Scout/Index.cshtml";

    [HttpGet("")]
    public async Task<IActionResult> Index(string? type, string? a, string? b, string? pick, CancellationToken ct)
    {
        var picking = string.Equals(pick, "mine", StringComparison.OrdinalIgnoreCase);
        ViewData["Pick"] = picking;
        return View(
            View_,
            await hub.BuildAsync(picking ? "alliances" : type, alliances: new AlliancesIndexVm { CompareA = a, CompareB = b }, ct: ct)
        );
    }

    [HttpGet("compare")]
    public async Task<IActionResult> Compare(string? type, string? a, string? b, CancellationToken ct)
    {
        ViewData["IntelTitle"] = "Nav.Compare";
        var alliances = new AlliancesIndexVm { CompareA = a, CompareB = b };
        var vm = await hub.BuildAsync(type, alliances: alliances, openCompare: true, ct: ct);
        // With no player compare on offer the alliance compare is the page.
        if (type is null && !vm.ComparePlayers && vm.CompareAlliances)
            vm = await hub.BuildAsync("alliances", alliances: alliances, openCompare: true, ct: ct);
        return View(View_, vm);
    }
}

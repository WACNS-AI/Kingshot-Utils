using Kingshot_Utils.Features.Alliances;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Features.Scout.Controllers;

/// <summary>
/// <c>/intel/compare</c>: the Scout tab's Compare address. Until S3-c2 retires the Scout hub it is a thin page over the hub's compare forms.
/// <c>/intel</c> itself (the search) is <see cref="Features.Search.Controllers.IntelController"/>.
/// </summary>
[Route("intel/compare")]
public sealed class IntelCompareController(ScoutHubBuilder hub) : Controller
{
    private const string View_ = "~/Features/Scout/Views/Scout/Index.cshtml";

    [HttpGet("")]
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

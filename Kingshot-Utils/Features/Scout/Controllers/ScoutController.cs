using Kingshot_Utils.Features.Alliances;
using Kingshot_Utils.Features.Scout;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Features.Scout.Controllers;

/// <summary>
/// The scout hub: players, alliances and kingdoms behind one type switch. <c>a</c> and <c>b</c> prefill the alliance
/// compare; <c>compare=1</c> opens the compare fold of the chosen type.
/// </summary>
[Route("scout")]
public sealed class ScoutController(ScoutHubBuilder hub) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(string? type, string? a, string? b, string? compare, CancellationToken ct) =>
        View(
            await hub.BuildAsync(type, alliances: new AlliancesIndexVm { CompareA = a, CompareB = b }, openCompare: compare == "1", ct: ct)
        );
}

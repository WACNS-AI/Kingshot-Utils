using Kingshot_Utils.Access;
using Kingshot_Utils.Features.Input;
using Kingshot_Utils.Features.Players;
using Kingshot_Utils.MightPulse;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Kingshot_Utils.Controllers;

[Route("players")]
[EnableRateLimiting(LiveApiRateLimiting.PolicyName)]
public sealed class PlayersController(PlayerService players) : Controller
{
    [HttpGet("")]
    public IActionResult Index() => View(new PlayersIndexVm());

    [HttpGet("lookup")]
    public IActionResult Lookup(string? id) =>
        IdParsing.TryParseGovernorId(id, out var governorId)
            ? RedirectToAction(nameof(Profile), new { id = governorId })
            : View(nameof(Index), new PlayersIndexVm { LookupInput = id, LookupInvalid = true });

    [HttpGet("compare")]
    public async Task<IActionResult> Compare(string? ids, CancellationToken ct)
    {
        var list = IdParsing.ParseGovernorIdList(ids);
        if (list.Count == 0)
        {
            return View(nameof(Index), new PlayersIndexVm { CompareInput = ids, CompareInvalid = true });
        }

        var page = await players.CompareAsync(list, ct);
        return View(new PlayerCompareRequestVm(list, ids, page));
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> Profile(string id, CancellationToken ct)
    {
        if (!IdParsing.TryParseGovernorId(id, out var governorId))
        {
            return View(nameof(Index), new PlayersIndexVm { LookupInput = id, LookupInvalid = true });
        }

        if (governorId != id)
        {
            return RedirectToAction(nameof(Profile), new { id = governorId });
        }

        var page = await players.GetProfileAsync(governorId, ct);
        if (page.Status == MightPulseStatus.NotFound)
        {
            Response.StatusCode = StatusCodes.Status404NotFound;
        }

        return View(new PlayerProfilePageVm(governorId, page));
    }
}

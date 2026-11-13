using Kingshot_Utils.Access;
using Kingshot_Utils.Features.Input;
using Kingshot_Utils.Features.Players;
using Kingshot_Utils.MightPulse;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Kingshot_Utils.Controllers;

[Route("players")]
[EnableRateLimiting(LiveApiRateLimiting.PolicyName)]
public sealed class PlayersController(PlayerService players, IAccessService access) : Controller
{
    [HttpGet(""), RequireFeature("player.lookup")]
    public IActionResult Index() => View(new PlayersIndexVm());

    [HttpGet("lookup"), RequireFeature("player.lookup")]
    public IActionResult Lookup(string? id) =>
        IdParsing.TryParseGovernorId(id, out var governorId)
            ? RedirectToAction(nameof(Profile), new { id = governorId })
            : View(nameof(Index), new PlayersIndexVm { LookupInput = id, LookupInvalid = true });

    [HttpGet("compare"), RequireFeature("player.compare")]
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

    [HttpGet("{id}"), RequireFeature("player.lookup")]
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

        // Gated data is removed here, before the view exists, so it can never reach the HTML.
        var location = await access.GateAsync("player.location", ct);
        var heroes = await access.GateAsync("player.heroes-gear", ct);
        if (page.Model is { } model)
        {
            if (location is not FeatureGate.Allowed) model = model with { X = null, Y = null };
            if (heroes is not FeatureGate.Allowed) model = model with { Heroes = [], GovGear = null };
            page = page with { Model = model };
        }

        return View(new PlayerProfilePageVm(governorId, page)
        {
            LocationGate = location is FeatureGate.Allowed ? null : location,
            HeroesGate = heroes is FeatureGate.Allowed ? null : heroes,
            FullImageAllowed = await access.CanAsync("player.full-image", ct),
        });
    }
}

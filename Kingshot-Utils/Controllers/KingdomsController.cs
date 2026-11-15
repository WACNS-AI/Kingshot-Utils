using System.Globalization;
using Kingshot_Utils.Access;
using Kingshot_Utils.Features;
using Kingshot_Utils.Features.Input;
using Kingshot_Utils.Features.Kingdoms;
using Kingshot_Utils.MightPulse;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Kingshot_Utils.Controllers;

[Route("kingdoms")]
[EnableRateLimiting(LiveApiRateLimiting.PolicyName)]
public sealed class KingdomsController(
    KingdomService kingdoms,
    BrowseOtherGate browse,
    IAccessService access,
    Kingshot_Utils.Privacy.PlayerRemovals removals
) : Controller
{
    [HttpGet("")]
    public Task<IActionResult> Index(int page, CancellationToken ct) => IndexView(page, null, false, ct);

    [HttpGet("go")]
    public Task<IActionResult> Go(string? kid, CancellationToken ct) =>
        IdParsing.TryParseKingdomId(kid, out var id)
            ? Task.FromResult<IActionResult>(Redirect($"/kingdoms/{id.ToString(CultureInfo.InvariantCulture)}"))
            : IndexView(1, kid, true, ct);

    [HttpGet("{kid:int}")]
    public async Task<IActionResult> Details(int kid, CancellationToken ct)
    {
        if (ValidKid(kid) && await browse.BlockedAsync(kid, ct) is { } gate)
            return this.GatePage(gate);

        if (!ValidKid(kid))
        {
            return View(new KingdomDetailsPageVm(kid, PageResult.Invalid<KingdomDetailsVm>()));
        }

        var page = await kingdoms.GetAsync(kid, ct);
        if (page.Status == MightPulseStatus.NotFound)
        {
            Response.StatusCode = StatusCodes.Status404NotFound;
        }

        return View(new KingdomDetailsPageVm(kid, page, await access.CanAsync("player.full-image", ct)));
    }

    /// <summary>The board picker submits here; the chosen board has its own address.</summary>
    [HttpGet("{kid:int}/boards")]
    public IActionResult Pick(int kid, string? slug) =>
        Redirect($"/kingdoms/{kid.ToString(CultureInfo.InvariantCulture)}/boards/{Uri.EscapeDataString(slug ?? string.Empty)}");

    [HttpGet("{kid:int}/boards/{slug}")]
    public async Task<IActionResult> Board(int kid, string slug, CancellationToken ct)
    {
        if (ValidKid(kid) && await browse.BlockedAsync(kid, ct) is { } gate)
            return this.GatePage(gate);

        var page = ValidKid(kid) ? await kingdoms.GetBoardAsync(kid, slug, ct) : PageResult.Invalid<BoardVm>();
        if (page.Status == MightPulseStatus.NotFound)
        {
            Response.StatusCode = StatusCodes.Status404NotFound;
        }

        return View("Leaderboard", new KingdomBoardPageVm(kid, slug, page, await removals.RemovedGovernorIdsAsync(ct)));
    }

    private async Task<IActionResult> IndexView(int page, string? goValue, bool goInvalid, CancellationToken ct) =>
        View(nameof(Index), new KingdomsIndexVm(await kingdoms.ListAsync(page, ct), goValue, goInvalid));

    private static bool ValidKid(int kid) => IdParsing.TryParseKingdomId(kid.ToString(CultureInfo.InvariantCulture), out _);
}

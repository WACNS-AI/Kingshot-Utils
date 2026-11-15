using System.Globalization;
using Kingshot_Utils.Access;
using Kingshot_Utils.Features;
using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Features.Input;
using Kingshot_Utils.Localization;
using Kingshot_Utils.MightPulse;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Kingshot_Utils.Controllers;

[Route("events")]
[EnableRateLimiting(LiveApiRateLimiting.PolicyName)]
public sealed class EventsController(EventsService events, Kingshot_Utils.Accounts.HomeKingdomResolver homes, BrowseOtherGate browse) : Controller
{
    /// <summary>The home kingdom's events when one is configured, otherwise a kingdom form.</summary>
    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var home = (await homes.ResolveAsync(ct))?.Kid;
        return home is > 0
            ? Redirect($"/events/{home.Value.ToString(CultureInfo.InvariantCulture)}")
            : View(new EventsPageVm(null, null, null, false));
    }

    [HttpGet("go")]
    public IActionResult Go(string? kid) =>
        IdParsing.TryParseKingdomId(kid, out var id)
            ? Redirect($"/events/{id.ToString(CultureInfo.InvariantCulture)}")
            : View(nameof(Index), new EventsPageVm(null, null, kid, true));

    [HttpGet("{kid:int}")]
    public async Task<IActionResult> Details(int kid, CancellationToken ct)
    {
        if (
            IdParsing.TryParseKingdomId(kid.ToString(CultureInfo.InvariantCulture), out _) && await browse.BlockedAsync(kid, ct) is { } gate
        )
            return this.GatePage(gate);

        var valid = IdParsing.TryParseKingdomId(kid.ToString(CultureInfo.InvariantCulture), out _);
        var page = valid ? await events.GetAsync(kid, ct) : PageResult.Invalid<EventsVm>();
        if (page.Status == MightPulseStatus.NotFound)
        {
            Response.StatusCode = StatusCodes.Status404NotFound;
        }

        return View(nameof(Index), new EventsPageVm(kid, page, null, false));
    }
}

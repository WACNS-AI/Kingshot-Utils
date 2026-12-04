using System.Globalization;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.BearHunt;
using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Features;
using Kingshot_Utils.Features.Input;
using Kingshot_Utils.Localization;
using Kingshot_Utils.MightPulse;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Kingshot_Utils.Features.Events.Controllers;

[Route("events")]
[EnableRateLimiting(LiveApiRateLimiting.PolicyName)]
public sealed class EventsController(
    EventsService events,
    Kingshot_Utils.Features.Accounts.HomeKingdomResolver homes,
    BrowseOtherGate browse,
    IAccessService access,
    EventStore eventStore,
    BearHuntStore hunts,
    TimeProvider time
) : Controller
{
    /// <summary>The Events hub: calendar, sign-ups, Bear Hunt and the kingdom events.</summary>
    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken ct) => View("Hub", await HubAsync(null, false, ct));

    [HttpGet("go")]
    public async Task<IActionResult> Go(string? kid, CancellationToken ct)
    {
        if (IdParsing.TryParseKingdomId(kid, out var id))
            return Redirect($"/events/{id.ToString(CultureInfo.InvariantCulture)}");
        return View("Hub", await HubAsync(kid, true, ct));
    }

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

    private async Task<EventsHubVm> HubAsync(string? goValue, bool goInvalid, CancellationToken ct)
    {
        var home = (await homes.ResolveAsync(ct))?.Kid;
        var signups = await access.CanAsync(EventFeatures.Signups, ct);
        var bearHunt = await access.CanAsync(BearHuntFeatures.View, ct);
        return new EventsHubVm(
            HomeKid: home is > 0 ? home : null,
            SignupsAllowed: signups,
            BearHuntAllowed: bearHunt,
            OpenSignups: signups ? await eventStore.CountOpenAsync(time.GetUtcNow().UtcDateTime, ct) : 0,
            HuntCount: bearHunt ? await hunts.CountAsync(ct) : 0,
            GoValue: goValue,
            GoInvalid: goInvalid
        );
    }
}

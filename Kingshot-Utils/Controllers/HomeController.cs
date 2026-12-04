using System.Diagnostics;
using Kingshot_Utils.Access;
using Kingshot_Utils.Accounts;
using Kingshot_Utils.Features.Home;
using Kingshot_Utils.Features.GiftCodes;
using Kingshot_Utils.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Kingshot_Utils.Controllers;

public class HomeController(HomeService home, HomeClaimService claim, CurrentVisitor visitor) : Controller
{
    [EnableRateLimiting(LiveApiRateLimiting.PolicyName)]
    public async Task<IActionResult> Index([FromQuery(Name = "claim")] string? flag, CancellationToken ct)
    {
        var vm = await home.GetAsync(ct);
        // A press that started no run comes back with ?claim=none or ?claim=not-eligible (a fixed pair; anything else is ignored).
        ClaimAllResult? notice = flag switch
        {
            "none" => new ClaimAllResult(0, 0, 0, ClaimStop.None),
            "not-eligible" => new ClaimAllResult(0, 0, 0, ClaimStop.NotEligible),
            _ => null,
        };
        if (notice is not null && vm.Gift is { } gift)
            vm = vm with { Gift = gift with { Notice = notice } };
        // A card that shows a run (going, or just finished) must never come from a browser or proxy cache.
        if (vm.Gift?.Run is not null)
            Response.Headers.CacheControl = "private, no-store";
        return View(vm);
    }

    /// <summary>
    /// Starts a claim run for the codes an approved governor has not redeemed yet and answers at once; the Home card then
    /// shows the run's progress. The server decides eligibility, so an ineligible POST starts nothing.
    /// </summary>
    [HttpPost("/home/claim")]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting(LiveApiRateLimiting.PolicyName)]
    [RequireFeature(GiftCodeFeatures.Redeem)]
    public async Task<IActionResult> Claim(CancellationToken ct)
    {
        if (visitor.UserId is not { } userId)
            return Redirect("/signin?returnUrl=" + Uri.EscapeDataString("/"));

        var start = await claim.StartAsync(userId, ct);
        return Redirect(
            start switch
            {
                { RunId: not null } or { Refused: ClaimStop.Busy } => "/#gift-card", // started, or one is already going: the card shows its progress
                { Refused: ClaimStop.NotEligible } => "/?claim=not-eligible#gift-card",
                _ => "/?claim=none#gift-card",
            }
        );
    }

    [AllowAnonymous]
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error()
    {
        return View(ErrorViewModel.For(HttpContext));
    }
}

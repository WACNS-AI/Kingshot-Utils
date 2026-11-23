using System.Diagnostics;
using Kingshot_Utils.Access;
using Kingshot_Utils.Accounts;
using Kingshot_Utils.Features.Home;
using Kingshot_Utils.GiftCodes;
using Kingshot_Utils.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Localization;

namespace Kingshot_Utils.Controllers;

public class HomeController(HomeService home, HomeClaimService claim, CurrentVisitor visitor, IStringLocalizer<SharedResource> localizer)
    : Controller
{
    [EnableRateLimiting(LiveApiRateLimiting.PolicyName)]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var vm = await home.GetAsync(ct);
        if (vm is { Configured: true, Kid: { } kid })
        {
            ViewData[ChronicleItem.ViewDataKey] = HomeChronicle.Build(kid, vm.Kvk?.Model, localizer);
        }

        return View(vm);
    }

    /// <summary>
    /// Claim the codes an approved governor has not redeemed yet. The result goes back to Home in TempData; the server
    /// decides eligibility, so an ineligible POST redeems nothing.
    /// </summary>
    [HttpPost("/home/claim")]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting(LiveApiRateLimiting.PolicyName)]
    [RequireFeature(GiftCodeFeatures.Redeem)]
    public async Task<IActionResult> Claim(CancellationToken ct)
    {
        if (visitor.UserId is not { } userId)
            return Redirect("/signin?returnUrl=" + Uri.EscapeDataString("/"));

        var r = await claim.ClaimAllAsync(userId, ct);
        TempData["HomeClaim"] = $"{r.Redeemed},{r.Already},{r.Attention},{r.Stop}";
        return Redirect("/#gift-card");
    }

    [AllowAnonymous]
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error()
    {
        return View(ErrorViewModel.For(HttpContext));
    }
}

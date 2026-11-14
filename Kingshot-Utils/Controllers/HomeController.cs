using System.Diagnostics;
using Kingshot_Utils.Access;
using Kingshot_Utils.Features.Home;
using Kingshot_Utils.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Localization;

namespace Kingshot_Utils.Controllers;

public class HomeController(HomeService home, IStringLocalizer<SharedResource> localizer) : Controller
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

    [AllowAnonymous]
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error()
    {
        return View(new ErrorViewModel { RequestId = Kingshot_Utils.Diagnostics.TraceRef.Current(HttpContext) });
    }
}

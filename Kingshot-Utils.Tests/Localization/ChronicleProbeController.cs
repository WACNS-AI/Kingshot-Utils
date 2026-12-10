using Kingshot_Utils.Models;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc;

// In a Home namespace so the feature view expander looks in /Features/Home/Views/ (the probe renders Home/Index and its partials).
namespace Kingshot_Utils.Features.Home.Probes;

[Route("test/chronicle")]
public sealed class ChronicleProbeController : Controller
{
    [HttpGet]
    public IActionResult Get()
    {
        ViewData[ChronicleItem.ViewDataKey] = new List<ChronicleItem>
        {
            new("Script chip", ChronicleKind.Loss, "javascript:alert(1)"),
            new("Local chip", ChronicleKind.Win, "/kvk"),
            new("External chip", ChronicleKind.Info, "https://example.com/x"),
        };
        // Home's own partials (_Welcome ...) are looked up by controller name.
        RouteData.Values["controller"] = "Home";
        return View(RepoPaths.ViewVirtualPath("Home/Index.cshtml"), new Kingshot_Utils.Features.Home.MyCommandVm(
                Kingshot_Utils.Features.Home.HomeMode.Welcome,
                Kingshot_Utils.Features.Me.MeContext.Anonymous,
                new Kingshot_Utils.Features.Access.FeatureGate.NeedsSignIn(),
                Kingshot_Utils.Features.Home.Section<Kingshot_Utils.Features.Home.MyPlayerVm>.Hidden,
                Kingshot_Utils.Features.Home.Section<Kingshot_Utils.Features.GiftCodes.GiftCardVm>.Hidden,
                Kingshot_Utils.Features.Home.Section<Kingshot_Utils.Features.Home.KingdomBriefingVm>.Hidden,
                null,
                false,
                false,
                false,
                Kingshot_Utils.Features.Home.HomeFrameVm.NotConfigured
            )
        );
    }
}

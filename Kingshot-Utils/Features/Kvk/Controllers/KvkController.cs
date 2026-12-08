using System.Globalization;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features;
using Kingshot_Utils.Features.Entry;
using Kingshot_Utils.Features.Input;
using Kingshot_Utils.Localization;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.Paging;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Kingshot_Utils.Features.Kvk.Controllers;

[Route("kvk")]
[EnableRateLimiting(LiveApiRateLimiting.PolicyName)]
public sealed class KvkController(
    KvkService kvk,
    Kingshot_Utils.Features.Accounts.HomeKingdomResolver homes,
    IEntryContext entry,
    BrowseOtherGate browse,
    IAccessService access,
    Kingshot_Utils.Settings.ISiteSettingsService settings,
    Kingshot_Utils.Features.Access.Preview.PreviewBuilder preview
) : Controller
{
    /// <summary>The KvK of the visitor's kingdom (own home, last viewed here, or the site's) when one is known, otherwise the pick page.</summary>
    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        if (await entry.KingdomAsync(ct) is { } kingdom)
            return Redirect($"/kvk/{kingdom.Kid.ToString(CultureInfo.InvariantCulture)}");

        // "Live now" only lists pairings the visitor may open: the same gate as /kvk/matchups, Allowed only.
        var rows = await access.GateAsync("kvk.matchups", ct) is not FeatureGate.Allowed
            ? []
            : await kvk.LiveNowAsync((await settings.GetAsync(ct)).KvkEntryLiveRows, ct);
        return View(new KvkPageVm(null, null, null, false, LiveNow: rows));
    }

    [HttpGet("go")]
    public IActionResult Go(string? kid) =>
        IdParsing.TryParseKingdomId(kid, out var id)
            ? Redirect($"/kvk/{id.ToString(CultureInfo.InvariantCulture)}")
            : View(nameof(Index), new KvkPageVm(null, null, kid, true));

    [HttpGet("{kid:int}"), ServiceFilter(typeof(RememberVisitFilter))]
    public async Task<IActionResult> Details(int kid, CancellationToken ct)
    {
        if (ValidKid(kid) && await browse.BlockedAsync(kid, ct) is { } gate)
            return this.GatePage(gate);

        var page = ValidKid(kid) ? await kvk.GetAsync(kid, ct) : PageResult.Invalid<KvkVm>();
        if (page.Status == MightPulseStatus.NotFound)
        {
            Response.StatusCode = StatusCodes.Status404NotFound;
            var empty = await kvk.EmptyFactsAsync(kid, ct);
            return View(nameof(Index), new KvkPageVm(kid, page, null, false, empty));
        }

        return View(nameof(Index), new KvkPageVm(kid, page, null, false));
    }

    /// <summary>Every pairing of the season, one SQL-bounded page at a time; <c>kid</c> narrows to the pairings of one kingdom.</summary>
    [HttpGet("matchups"), RequireFeature("kvk.matchups"), Previewable("kvk.matchups")]
    public async Task<IActionResult> Matchups(int? page, string? kid, CancellationToken ct)
    {
        // A signed-out visitor at the preview level gets the title and the sign-in panel: the pairings are for signed-in visitors.
        if (Kingshot_Utils.Features.Access.Preview.PreviewMode.IsOn(HttpContext))
            return View("~/Views/Shared/PreviewPage.cshtml", preview.KvkMatchups());

        int? filter = null;
        var invalid = false;
        if (!string.IsNullOrWhiteSpace(kid))
        {
            if (IdParsing.TryParseKingdomId(kid, out var id))
                filter = id;
            else
                invalid = true;
        }

        var size = (await settings.GetAsync(ct)).ListPageSize;
        var data = await kvk.GetMatchupsPageAsync(PageRequest.From(page, size), filter, ct);
        var home = (await homes.ResolveAsync(ct))?.Kid;
        return View(new KvkMatchupsViewVm(data, kid, invalid, filter, home));
    }

    private static bool ValidKid(int kid) => IdParsing.TryParseKingdomId(kid.ToString(CultureInfo.InvariantCulture), out _);
}

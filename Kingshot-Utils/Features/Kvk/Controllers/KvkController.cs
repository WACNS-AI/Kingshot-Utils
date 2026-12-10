using System.Globalization;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features;
using Kingshot_Utils.Features.Entry;
using Kingshot_Utils.Features.Input;
using Kingshot_Utils.Features.Mood;
using Kingshot_Utils.Localization;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.Paging;
using Kingshot_Utils.Settings;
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
    Kingshot_Utils.Features.Access.Preview.PreviewBuilder preview,
    Dossier.KvkDossierService dossiers,
    ISettings catalog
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

        var warBand = page.Model is { } model && await catalog.GetAsync(KvkSettings.WarRoomEnabled, ct)
            ? await WarBandAsync(model, ct)
            : null;
        return View(nameof(Index), new KvkPageVm(kid, page, null, false, WarBand: warBand));
    }

    /// <summary>
    /// The war band of <c>/kvk/{kid}</c> (spec S5-b2). When its kingdom is in a live prep day or the battle, the page sets the site mood
    /// for this one response (<c>kvk.warroom.page_mood</c>): the aurora and the live edge then light up here even when the home kingdom is calm.
    /// </summary>
    private async Task<WarBandVm?> WarBandAsync(KvkVm model, CancellationToken ct)
    {
        var band = KvkWarBand.Build(model, (await settings.GetAsync(ct)).KvkBattleStages);
        if (band?.Mood is { } mood && await catalog.GetAsync(KvkSettings.WarRoomPageMood, ct))
            PageMood.Set(HttpContext, mood);
        return band;
    }

    /// <summary>The menu's "Opponent" row: the dossier of the visitor's kingdom when one is known, otherwise the KvK pick page.</summary>
    [HttpGet("opponent")]
    public async Task<IActionResult> OpponentOfMine(CancellationToken ct) =>
        await entry.KingdomAsync(ct) is { } kingdom
            ? Redirect($"/kvk/{kingdom.Kid.ToString(CultureInfo.InvariantCulture)}/opponent")
            : Redirect("/kvk");

    /// <summary>
    /// The opponent dossier (spec S5 4.3): <paramref name="kid"/> is "us", the opponent is the other side of its pairing. Signed-in by default
    /// (<c>kvk.dossier</c>); the shield column and who to hit also need <c>kvk.shield-status</c>. Never indexed.
    /// </summary>
    [HttpGet("{kid:int}/opponent"), RequireFeature("kvk.dossier"), ServiceFilter(typeof(RememberVisitFilter))]
    public async Task<IActionResult> Opponent(int kid, CancellationToken ct)
    {
        Response.Headers["X-Robots-Tag"] = "noindex";
        if (!ValidKid(kid))
            return NotFound();
        if (await browse.BlockedAsync(kid, ct) is { } gate)
            return this.GatePage(gate);

        var result = await dossiers.GetAsync(kid, ct);
        if (result.Matchup.Status == MightPulseStatus.NotFound)
        {
            Response.StatusCode = StatusCodes.Status404NotFound;
            return View(new Dossier.KvkDossierPageVm(kid, result, await kvk.EmptyFactsAsync(kid, ct)));
        }

        return View(new Dossier.KvkDossierPageVm(kid, result, null));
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

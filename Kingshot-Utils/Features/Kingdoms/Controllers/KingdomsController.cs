using Kingshot_Utils.Features.Privacy;
using System.Globalization;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.Entry;
using Kingshot_Utils.Features;
using Kingshot_Utils.Features.Input;
using Kingshot_Utils.Features.Kingdoms;
using Kingshot_Utils.Features.Scout;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.Paging;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Kingshot_Utils.Features.Kingdoms.Controllers;

[Route("kingdoms")]
[EnableRateLimiting(LiveApiRateLimiting.PolicyName)]
[ListsPlayers(PrivacySurface.Board)]
public sealed class KingdomsController(
    KingdomService kingdoms,
    BrowseOtherGate browse,
    IAccessService access,
    ScoutHubBuilder hub,
    Kingshot_Utils.Features.Privacy.IPlayerPrivacy privacy,
    ISiteSettingsService settings,
    IEntryContext entry
) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(int? page, CancellationToken ct)
    {
        var request = PageRequest.From(page, (await settings.GetAsync(ct)).ListPageSize);
        var list = await kingdoms.ListAsync(request, ct);
        // A page past the last one goes to the last page, so a stale link still lands on rows.
        if (list.Model is { } rows && rows.IsEmpty && rows.Total > 0 && rows.Page > 1)
            return Redirect($"/kingdoms?page={rows.Pages}");
        var kingdom = await entry.KingdomAsync(ct);
        var tag = kingdom is null ? null : (await entry.AllianceAsync(ct)) is { } a && a.Kid == kingdom.Kid ? a.Tag : null;
        return IndexView(list, kingdom is null ? null : new KingdomHome(kingdom.Kid, kingdom.Source == EntrySource.Remembered, tag));
    }

    [HttpGet("go")]
    public async Task<IActionResult> Go(string? kid, CancellationToken ct) =>
        IdParsing.TryParseKingdomId(kid, out var id)
            ? Redirect($"/kingdoms/{id.ToString(CultureInfo.InvariantCulture)}")
            : View("~/Features/Scout/Views/Scout/Index.cshtml", await hub.BuildAsync("kingdoms", goValue: kid, goInvalid: true, ct: ct));

    [HttpGet("{kid:int}"), ServiceFilter(typeof(RememberVisitFilter))]
    public async Task<IActionResult> Details(int kid, string? open, CancellationToken ct)
    {
        if (ValidKid(kid) && await browse.BlockedAsync(kid, ct) is { } gate)
            return this.GatePage(gate);

        var openHistory = string.Equals(open, "history", StringComparison.Ordinal);
        if (!ValidKid(kid))
        {
            return View(new KingdomDetailsPageVm(kid, PageResult.Invalid<KingdomDetailsVm>(), OpenHistory: openHistory));
        }

        var page = await kingdoms.GetAsync(kid, ct);
        if (page.Status == MightPulseStatus.NotFound)
        {
            Response.StatusCode = StatusCodes.Status404NotFound;
        }

        return View(new KingdomDetailsPageVm(kid, page, await access.CanAsync("player.full-image", ct), openHistory));
    }

    /// <summary>The board picker submits here; the chosen board has its own address.</summary>
    [HttpGet("{kid:int}/boards")]
    public IActionResult Pick(int kid, string? slug) =>
        Redirect($"/kingdoms/{kid.ToString(CultureInfo.InvariantCulture)}/boards/{Uri.EscapeDataString(slug ?? string.Empty)}");

    [HttpGet("{kid:int}/boards/{slug}")]
    public async Task<IActionResult> Board(int kid, string slug, int? page, CancellationToken ct)
    {
        if (ValidKid(kid) && await browse.BlockedAsync(kid, ct) is { } gate)
            return this.GatePage(gate);

        var board = ValidKid(kid) ? await kingdoms.GetBoardAsync(kid, slug, ct) : PageResult.Invalid<BoardVm>();
        if (board.Status == MightPulseStatus.NotFound)
        {
            Response.StatusCode = StatusCodes.Status404NotFound;
        }

        var request = PageRequest.From(page, (await settings.GetAsync(ct)).ListPageSize);
        Paged<BoardRowVm>? rows = null;
        if (board.Model is { } b)
        {
            // Masked (the default): the row keeps its rank and totals and the view hides the name. Drop: the row is removed here.
            var shown = await privacy.FilterAsync(b.Rows, r => PlayerRef.OfGovernor(r.GovernorId), PrivacySurface.Board, ct);
            rows = ListSlice.Page(shown, request);
            // A page past the last one goes to the last page, so a stale link still lands on rows.
            if (rows.IsEmpty && rows.Total > 0 && rows.Page > 1)
                return Redirect(
                    $"/kingdoms/{kid.ToString(CultureInfo.InvariantCulture)}/boards/{Uri.EscapeDataString(slug)}?page={rows.Pages}"
                );
        }

        return View("Leaderboard", new KingdomBoardPageVm(kid, slug, board, await privacy.OptedOutGovernorIdsAsync(ct), rows));
    }

    private IActionResult IndexView(PageResult<Paged<KingdomListItemVm>> page, KingdomHome? home) =>
        View(nameof(Index), new KingdomsIndexVm(page, Home: home));

    private static bool ValidKid(int kid) => IdParsing.TryParseKingdomId(kid.ToString(CultureInfo.InvariantCulture), out _);
}

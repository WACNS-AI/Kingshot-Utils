using Kingshot_Utils.Features.Privacy;
using System.Globalization;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.Entry;
using Kingshot_Utils.Features;
using Kingshot_Utils.Features.Input;
using Kingshot_Utils.Features.Kingdoms;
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
    KingdomListStore lists,
    BrowseOtherGate browse,
    IAccessService access,
    Kingshot_Utils.Features.Privacy.IPlayerPrivacy privacy,
    ISiteSettingsService settings,
    IEntryContext entry
) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(
        int? page,
        string? q,
        string? sort,
        string? dir,
        string? powerMin,
        string? powerMax,
        string? playersMin,
        string? playersMax,
        string? ageMin,
        string? ageMax,
        string? activeMin,
        CancellationToken ct
    )
    {
        var request = PageRequest.From(page, (await settings.GetAsync(ct)).ListPageSize);
        var kingdom = await entry.KingdomAsync(ct);
        var tag = kingdom is null ? null : (await entry.AllianceAsync(ct)) is { } a && a.Kid == kingdom.Kid ? a.Tag : null;
        var home = kingdom is null ? null : new KingdomHome(kingdom.Kid, kingdom.Source == EntrySource.Remembered, tag);

        var filter = KingdomListFilter.Parse(q, sort, dir, powerMin, powerMax, playersMin, playersMax, ageMin, ageMax, activeMin);
        var stored = await lists.GetAsync(ct);
        if (stored is not null)
        {
            var rows = filter.Apply(stored);
            var slice = ListSlice.Page(rows, request);
            // A page past the last one goes to the last page of the same query, so a stale link still lands on rows.
            if (slice.IsEmpty && slice.Total > 0 && slice.Page > 1)
                return Redirect(ListUrl(slice.Pages));
            var items = slice.Items.Select(ToRowVm).ToList();
            return View(nameof(Index), new KingdomsIndexVm(null, Home: home, Stored: Paged<KingdomRowVm>.Of(items, slice.Total, request), Filter: filter, StoredDay: stored.Max(r => r.Day)));
        }

        // Too few stored kingdoms for sorting and filters: the live API page, as before (the view says so). The API's pages are a little
        // shorter than the longest list page allowed here.
        var list = await kingdoms.ListAsync(PageRequest.From(page, Math.Min(request.Size, MightPulse.Storage.KingdomsPageResource.MaxSize)), ct);
        // A page past the last one goes to the last page, so a stale link still lands on rows.
        if (list.Model is { } apiRows && apiRows.IsEmpty && apiRows.Total > 0 && apiRows.Page > 1)
            return Redirect($"/kingdoms?page={apiRows.Pages}");
        return IndexView(list, home);
    }

    private static KingdomRowVm ToRowVm(KingdomStoredRow r) =>
        new(r.Kid, r.Name, r.Power, r.Players, r.Alliances, r.PowerRank, r.AgeDays, r.GrowthPct, r.ActivePct, r.PairedKid, r.Day);

    /// <summary>The list address for a page, keeping every other query value as it was.</summary>
    private string ListUrl(int page)
    {
        var parts = Request.Query.Where(kv => !string.Equals(kv.Key, "page", StringComparison.OrdinalIgnoreCase))
            .SelectMany(kv => kv.Value.Select(v => Uri.EscapeDataString(kv.Key) + "=" + Uri.EscapeDataString(v ?? string.Empty)))
            .Append("page=" + page.ToString(CultureInfo.InvariantCulture));
        return "/kingdoms?" + string.Join("&", parts);
    }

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

        var showVerdicts = await access.CanAsync("insights.verdicts", ct);
        var page = await kingdoms.GetAsync(kid, ct, showVerdicts);
        if (page.Status == MightPulseStatus.NotFound)
        {
            Response.StatusCode = StatusCodes.Status404NotFound;
        }

        return View(
            new KingdomDetailsPageVm(kid, page, await access.CanAsync("player.full-image", ct), openHistory, await privacy.OptedOutGovernorIdsAsync(ct), showVerdicts)
        );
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

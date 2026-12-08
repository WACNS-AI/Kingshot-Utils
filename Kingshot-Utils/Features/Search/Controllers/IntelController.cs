using System.Globalization;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.Entry;
using Kingshot_Utils.Paging;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Kingshot_Utils.Features.Search.Controllers;

/// <summary>
/// <c>/intel</c>: the Scout tab's search (S3 §5). The full page works without scripts (a plain GET form and plain links); the spotlight fetches
/// <c>/intel/suggest</c> while the visitor types. Both are made by <see cref="UnifiedSearch"/>. The old addresses (<c>/search</c>, <c>/players/search</c>,
/// <c>/alliances/search</c> and the three <c>/suggest</c> paths) are redirected here by the legacy redirects and honour <c>q</c> and <c>type</c>.
/// </summary>
[Route("intel")]
public sealed class IntelController(
    UnifiedSearch search,
    RecentSearches recents,
    ISettings settings,
    CurrentVisitor visitor,
    IEntryContext entry
) : Controller
{
    [HttpGet("")]
    [RequireFeature(SearchFeatures.Intel)]
    [EnableRateLimiting(LiveApiRateLimiting.SuggestionsPolicyName)]
    public async Task<IActionResult> Index(
        string? q,
        string? type,
        int? page,
        int? kid,
        string? tag,
        string? pmin,
        string? pmax,
        int? tmin,
        int? tmax,
        string? pick,
        CancellationToken ct
    )
    {
        var kind = IntelVm.TypeOf(type);
        var filters = ReadFilters(kid, tag, pmin, pmax, tmin, tmax);
        var query = SearchQueryParser.Clean(q);
        var pageNumber = Math.Max(1, page ?? 1);
        // Nothing typed and no filter: the idle page (recents, quick chips, a hint). It asks the search nothing, so it costs what any page costs.
        var idle = query.Length == 0 && filters.IsEmpty;
        var result = idle ? SearchResult.Short("", 0) : await search.RunAsync(new SearchRequest(query, kind, filters, pageNumber, SearchMode.Page), ct);

        // A page past the last one goes to the last page, so a stale link still lands on results.
        var vm = await BuildAsync(query, kind, filters, result, string.Equals(pick, "mine", StringComparison.OrdinalIgnoreCase), ct);
        if (kind != SearchType.All && result.Groups.Count == 1 && result.Groups[0] is { Hits.Count: 0, Total: > 0 } past && pageNumber > 1)
        {
            var last = (int)Math.Max(1, (past.Total + result.PageSize - 1) / result.PageSize);
            return Redirect(vm.Href(page: last));
        }

        return View(vm);
    }

    /// <summary>The spotlight's results: stored matches only, so typing never spends API calls. Same allowance as the player suggestions.</summary>
    [HttpGet("suggest")]
    [EnableRateLimiting(LiveApiRateLimiting.SuggestionsPolicyName)]
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public async Task<IActionResult> Suggest(string? q, string? type, CancellationToken ct)
    {
        // The same gate as /intel: only an allowed visitor gets results (a hidden search is not there; any other gate is refused).
        switch (await IntelGateAsync(ct))
        {
            case FeatureGate.Allowed:
                break;
            case FeatureGate.Hidden or null:
                return NotFound();
            default:
                return StatusCode(StatusCodes.Status403Forbidden);
        }

        var result = await search.RunAsync(new SearchRequest(SearchQueryParser.Clean(q), IntelVm.TypeOf(type), SearchFilters.None, 1, SearchMode.Suggest), ct);
        return PartialView("_Suggest", result);
    }

    /// <summary>
    /// The recent searches as spotlight rows. A signed-in visitor's come from the database; a signed-out visitor's browser lists them in <c>r</c> (<c>kind:ref,kind:ref</c>) and the
    /// server re-reads each label and drops removed players (S3 §6.2).
    /// </summary>
    [HttpGet("recents")]
    [EnableRateLimiting(LiveApiRateLimiting.SuggestionsPolicyName)]
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public async Task<IActionResult> Recents(string? r, string? view, CancellationToken ct)
    {
        var rows = await RecentsOfAsync(r, ct);
        // view=list is the Intel page's own list (no option ids, which would repeat the dialog's); otherwise the spotlight's options.
        return string.Equals(view, "list", StringComparison.Ordinal)
            ? PartialView("_RecentsList", new RecentsListVm(rows, visitor.UserId is not null))
            : PartialView("_Recents", rows);
    }

    [HttpPost("recent")]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting(LiveApiRateLimiting.SuggestionsPolicyName)]
    public async Task<IActionResult> Remember([FromForm] string? kind, [FromForm(Name = "ref_key")] string? refKey, CancellationToken ct)
    {
        if (visitor.UserId is not { } userId)
            return NoContent(); // signed-out recents live in the browser
        return await recents.AddAsync(userId, kind, refKey, ct) ? NoContent() : BadRequest();
    }

    [HttpPost("recent/remove")]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting(LiveApiRateLimiting.SuggestionsPolicyName)]
    public async Task<IActionResult> Remove([FromForm] string? kind, [FromForm(Name = "ref_key")] string? refKey, CancellationToken ct)
    {
        if (visitor.UserId is { } userId)
            await recents.RemoveAsync(userId, kind, refKey, ct);
        return Done();
    }

    [HttpPost("recent/clear")]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting(LiveApiRateLimiting.SuggestionsPolicyName)]
    public async Task<IActionResult> Clear(CancellationToken ct)
    {
        if (visitor.UserId is { } userId)
            await recents.ClearAsync(userId, ct);
        return Done();
    }

    /// <summary>A script call gets 204; a plain form post goes back to the search page.</summary>
    private IActionResult Done() => Request.Headers.ContainsKey("X-Requested-With") ? NoContent() : Redirect("/intel");

    /// <summary>The visitor's Intel gate, or null when the access rules cannot be read (closed).</summary>
    private async Task<FeatureGate?> IntelGateAsync(CancellationToken ct)
    {
        try
        {
            return await HttpContext.RequestServices.GetRequiredService<IAccessService>().GateAsync(SearchFeatures.Intel, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }

    private async Task<IReadOnlyList<RecentSearch>> RecentsOfAsync(string? local, CancellationToken ct)
    {
        if (visitor.UserId is { } userId)
            return await recents.ListAsync(userId, ct);
        var pairs = (local ?? "").Length > 2000 ? [] : (local ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return await recents.ResolveAsync(pairs.Take(60), ct);
    }

    private static SearchFilters ReadFilters(int? kid, string? tag, string? pmin, string? pmax, int? tmin, int? tmax) =>
        new(kid, string.IsNullOrWhiteSpace(tag) ? null : tag.Trim(), SearchQueryParser.ParseAmount(pmin), SearchQueryParser.ParseAmount(pmax), tmin, tmax);

    private async Task<IntelVm> BuildAsync(string query, SearchType kind, SearchFilters filters, SearchResult result, bool picking, CancellationToken ct)
    {
        var max = await settings.GetAsync(SearchSettings.RecentsMax, ct);
        var mode = max <= 0 ? RecentsMode.Off : visitor.IsSignedIn && visitor.UserId is not null ? RecentsMode.Server : RecentsMode.Local;
        var empty = query.Length == 0 && filters.IsEmpty;
        IReadOnlyList<RecentSearch> rows = mode == RecentsMode.Server && empty ? await recents.ListAsync(visitor.UserId!.Value, ct) : [];

        var chips = new List<QuickChip>();
        if (empty && !picking)
        {
            if (await entry.AllianceAsync(ct) is { } alliance)
                chips.Add(new QuickChip("Search.Chip.MyAlliance", "/intel?type=players&kid=" + alliance.Kid.ToString(CultureInfo.InvariantCulture) + "&tag=" + Uri.EscapeDataString(alliance.Tag)));
            if (await entry.KingdomAsync(ct) is { } kingdom)
                chips.Add(new QuickChip("Search.Chip.MyKingdom", "/intel?type=players&kid=" + kingdom.Kid.ToString(CultureInfo.InvariantCulture)));
        }

        return new IntelVm(
            query,
            kind,
            filters,
            filters.PowerMin?.ToString(CultureInfo.InvariantCulture) ?? "",
            filters.PowerMax?.ToString(CultureInfo.InvariantCulture) ?? "",
            empty ? null : result,
            rows,
            mode,
            chips,
            await settings.GetAsync(SearchSettings.FiltersEnabled, ct),
            await settings.GetAsync(SearchSettings.FilterTcCeiling, ct),
            picking,
            max
        );
    }
}

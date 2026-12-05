using Kingshot_Utils.Features.Access;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Kingshot_Utils.Features.Search.Controllers;

/// <summary>Site-wide search: the full page (works without scripts) and the fragment the spotlight fetches while the visitor types.</summary>
[Route("search")]
public sealed class SearchController(SiteSearch search) : Controller
{
    [HttpGet("")]
    [EnableRateLimiting(LiveApiRateLimiting.SuggestionsPolicyName)]
    public async Task<IActionResult> Index(string? q, CancellationToken ct) =>
        View(await search.SuggestAsync(q ?? "", await search.PageSizeAsync(ct), ct));

    /// <summary>The spotlight's results: stored matches only, so typing never spends API calls. Same allowance as the player suggestions.</summary>
    [HttpGet("suggest")]
    [EnableRateLimiting(LiveApiRateLimiting.SuggestionsPolicyName)]
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public async Task<IActionResult> Suggest(string? q, CancellationToken ct) =>
        PartialView("_Suggest", await search.SuggestAsync(q ?? "", await search.SuggestSizeAsync(ct), ct));
}

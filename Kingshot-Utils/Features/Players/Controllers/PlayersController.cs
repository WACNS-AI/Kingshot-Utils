using Kingshot_Utils.Features.Privacy;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Input;
using Kingshot_Utils.Features.Players;
using Kingshot_Utils.Features.Scout;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.Paging;
using Kingshot_Utils.Search;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Kingshot_Utils.Features.Players.Controllers;

[Route("players")]
[EnableRateLimiting(LiveApiRateLimiting.PolicyName)]
[ListsPlayers(PrivacySurface.Profile)]
[ListsPlayers(PrivacySurface.Compare)]
public sealed class PlayersController(
    PlayerService players,
    IAccessService access,
    ScoutHubBuilder hub,
    SearchIndex search,
    ISiteSettingsService settings,
    Kingshot_Utils.Features.Privacy.IPlayerPrivacy privacy,
    Kingshot_Utils.Features.Sensitive.ISensitiveData sensitive,
    Kingshot_Utils.Features.Access.Preview.PreviewBuilder preview
) : Controller
{
    [HttpGet(""), RequireFeature("player.lookup")]
    public async Task<IActionResult> Index(CancellationToken ct) =>
        View("~/Features/Scout/Views/Scout/Index.cshtml", await hub.BuildAsync("players", ct: ct));

    /// <summary>A governor id opens the profile; anything with letters is a name and goes to the search results.</summary>
    [HttpGet("lookup"), RequireFeature("player.lookup")]
    public async Task<IActionResult> Lookup(string? id, CancellationToken ct)
    {
        if (IdParsing.TryParseGovernorId(id, out var governorId))
            return RedirectToAction(nameof(Profile), new { id = governorId });
        var text = id?.Trim() ?? "";
        var min = (await settings.GetAsync(ct)).SearchMinChars;
        if (text.Any(char.IsLetter) && text.Length >= min)
            return RedirectToAction(nameof(Search), new { q = text });
        return await InvalidAsync(new PlayersIndexVm { LookupInput = id, LookupInvalid = true }, ct);
    }

    [HttpGet("search"), RequireFeature("player.lookup")]
    public async Task<IActionResult> Search(string? q, int? page, CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        var text = (q ?? "").Trim();
        if (text.Length > 100)
            text = text[..100];
        var tooShort = text.Length < s.SearchMinChars;
        var request = PageRequest.From(page, s.ListPageSize);
        var hits = tooShort
            ? Paged<PlayerHit>.Of([], 0, request)
            : await search.SearchPlayersPagedAsync(text, request, s.SearchMaxResults, ct);
        // A page past the last one goes to the last page, so a stale link still lands on results.
        if (hits.IsEmpty && hits.Total > 0 && hits.Page > 1)
            return RedirectToAction(nameof(Search), new { q = text, page = hits.Pages });
        return View(new PlayerSearchVm(text, hits, tooShort, s.SearchMinChars, s.SearchMaxResults));
    }

    /// <summary>Suggestions while the visitor types in a player search field: an id shortcut and stored name matches.</summary>
    [HttpGet("suggest"), RequireFeature("player.lookup")]
    [EnableRateLimiting(LiveApiRateLimiting.SuggestionsPolicyName)]
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public async Task<IActionResult> Suggest(string? q, CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        var text = SearchSuggestVm.Clean(q);
        SuggestShortcut? shortcut = IdParsing.TryParseGovernorId(text, out var gid)
            ? new SuggestShortcut("/players/" + gid, "Search.Suggest.OpenPlayer", gid)
            : null;
        var tooShort = shortcut is null && (text.Length < s.SearchMinChars || !text.Any(char.IsLetter));
        IReadOnlyList<PlayerHit> hits =
            shortcut is not null || tooShort ? [] : await search.SearchPlayersAsync(text, s.SearchSuggestResults, ct);
        return PartialView(
            "_SearchSuggest",
            new SearchSuggestVm(
                "players",
                text,
                shortcut,
                hits,
                [],
                tooShort,
                s.SearchMinChars,
                "/players/search?q=" + Uri.EscapeDataString(text)
            )
        );
    }

    [HttpGet("compare"), RequireFeature("player.compare")]
    public async Task<IActionResult> Compare(string? ids, CancellationToken ct)
    {
        var list = new List<string>();
        foreach (var gid in IdParsing.ParseGovernorIdList(ids))
        {
            // Players on the removal list are not looked up (or saved again through the batch copy).
            if (!await privacy.IsOptedOutAsync(gid, gid, ct))
                list.Add(gid);
        }

        if (list.Count == 0)
        {
            return await InvalidAsync(new PlayersIndexVm { CompareInput = ids, CompareInvalid = true }, ct);
        }

        var page = await players.CompareAsync(list, ct);
        return View(new PlayerCompareRequestVm(list, ids, page));
    }

    [HttpGet("{id}"), RequireFeature("player.lookup"), Previewable("player.lookup")]
    public async Task<IActionResult> Profile(string id, string? open, CancellationToken ct)
    {
        if (!IdParsing.TryParseGovernorId(id, out var governorId))
        {
            return await InvalidAsync(new PlayersIndexVm { LookupInput = id, LookupInvalid = true }, ct);
        }

        if (governorId != id)
        {
            return RedirectToAction(nameof(Profile), new { id = governorId });
        }

        // A player on the removal list: no lookup, no saved copy. The digits are checked as a uid too, since the same
        // number may be the uid the list recorded for them.
        if (await privacy.IsOptedOutAsync(governorId, governorId, ct))
        {
            Response.StatusCode = StatusCodes.Status410Gone;
            return View("Removed");
        }

        // A signed-out visitor at the preview level gets the small stored-only page: the filter already made every look-up stored-only.
        if (Kingshot_Utils.Features.Access.Preview.PreviewMode.IsOn(HttpContext))
        {
            var stored = await players.GetProfileAsync(governorId, ct);
            return View(
                "~/Views/Shared/PreviewPage.cshtml",
                stored.Model is { } found ? preview.Player(found) : preview.PlayerNotStored(governorId)
            );
        }

        var grants = await sensitive.GrantsAsync("player.shield-burn", ct);
        var page = await players.GetProfileAsync(governorId, ct, grants);
        if (page.Status == MightPulseStatus.NotFound)
        {
            Response.StatusCode = StatusCodes.Status404NotFound;
        }

        // Gated data is removed here, before the view exists, so it can never reach the HTML.
        // Location and shield or burn were removed by ISensitiveData inside the builder; the gates below only pick the notice.
        var location = grants.Location ? new FeatureGate.Allowed() : await access.GateAsync("player.location", ct);
        var shieldGate = grants.ShieldBurn ? new FeatureGate.Allowed() : await access.GateAsync("player.shield-burn", ct);
        var heroes = await access.GateAsync("player.heroes-gear", ct);
        if (page.Model is { } model)
        {
            if (heroes is not FeatureGate.Allowed)
                model = model with { Heroes = [], GovGear = null };
            page = page with { Model = model };
        }

        return View(
            new PlayerProfilePageVm(governorId, page)
            {
                LocationGate = location is FeatureGate.Allowed ? null : location,
                ShieldGate = shieldGate is FeatureGate.Allowed ? null : shieldGate,
                HeroesGate = heroes is FeatureGate.Allowed ? null : heroes,
                FullImageAllowed = await access.CanAsync("player.full-image", ct),
                // The history query runs only when the fold is asked for (?open=history).
                OpenHistory = string.Equals(open, "history", StringComparison.Ordinal),
            }
        );
    }

    /// <summary>The scout hub with the failed form echoed back and its validation shown.</summary>
    private async Task<IActionResult> InvalidAsync(PlayersIndexVm vm, CancellationToken ct) =>
        View("~/Features/Scout/Views/Scout/Index.cshtml", await hub.BuildAsync("players", vm, ct: ct));
}

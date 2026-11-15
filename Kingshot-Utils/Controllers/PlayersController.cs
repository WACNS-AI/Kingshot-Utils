using Kingshot_Utils.Access;
using Kingshot_Utils.Features.Input;
using Kingshot_Utils.Features.Players;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.Search;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Kingshot_Utils.Controllers;

[Route("players")]
[EnableRateLimiting(LiveApiRateLimiting.PolicyName)]
public sealed class PlayersController(
    PlayerService players,
    IAccessService access,
    SearchIndex search,
    ISiteSettingsService settings,
    Kingshot_Utils.Privacy.PlayerRemovals removals
) : Controller
{
    [HttpGet(""), RequireFeature("player.lookup")]
    public IActionResult Index() => View(new PlayersIndexVm());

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
        return View(nameof(Index), new PlayersIndexVm { LookupInput = id, LookupInvalid = true });
    }

    [HttpGet("search"), RequireFeature("player.lookup")]
    public async Task<IActionResult> Search(string? q, CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        var text = (q ?? "").Trim();
        if (text.Length > 100)
            text = text[..100];
        var tooShort = text.Length < s.SearchMinChars;
        IReadOnlyList<PlayerHit> hits = tooShort ? [] : await search.SearchPlayersAsync(text, s.SearchMaxResults, ct);
        return View(new PlayerSearchVm(text, hits, tooShort, s.SearchMinChars, s.SearchMaxResults));
    }

    /// <summary>Suggestions while the visitor types in a player search field: an id shortcut and stored name matches.</summary>
    [HttpGet("suggest"), RequireFeature("player.lookup")]
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public async Task<IActionResult> Suggest(string? q, CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        var text = SearchSuggestVm.Clean(q);
        SuggestShortcut? shortcut = IdParsing.TryParseGovernorId(text, out var gid)
            ? new SuggestShortcut("/players/" + gid, "Search.Suggest.OpenPlayer", gid)
            : null;
        var tooShort = shortcut is null && (text.Length < s.SearchMinChars || !text.Any(char.IsLetter));
        IReadOnlyList<PlayerHit> hits = shortcut is not null || tooShort ? [] : await search.SearchPlayersAsync(text, s.SearchSuggestResults, ct);
        return PartialView(
            "_SearchSuggest",
            new SearchSuggestVm("players", text, shortcut, hits, [], tooShort, s.SearchMinChars, "/players/search?q=" + Uri.EscapeDataString(text))
        );
    }
    [HttpGet("compare"), RequireFeature("player.compare")]
    public async Task<IActionResult> Compare(string? ids, CancellationToken ct)
    {
        var list = new List<string>();
        foreach (var gid in IdParsing.ParseGovernorIdList(ids))
        {
            // Players on the removal list are not looked up (or saved again through the batch copy).
            if (!await removals.IsRemovedAsync(gid, gid, ct))
                list.Add(gid);
        }

        if (list.Count == 0)
        {
            return View(nameof(Index), new PlayersIndexVm { CompareInput = ids, CompareInvalid = true });
        }

        var page = await players.CompareAsync(list, ct);
        return View(new PlayerCompareRequestVm(list, ids, page));
    }

    [HttpGet("{id}"), RequireFeature("player.lookup")]
    public async Task<IActionResult> Profile(string id, CancellationToken ct)
    {
        if (!IdParsing.TryParseGovernorId(id, out var governorId))
        {
            return View(nameof(Index), new PlayersIndexVm { LookupInput = id, LookupInvalid = true });
        }

        if (governorId != id)
        {
            return RedirectToAction(nameof(Profile), new { id = governorId });
        }

        // A player on the removal list: no lookup, no saved copy. The digits are checked as a uid too, since the same
        // number may be the uid the list recorded for them.
        if (await removals.IsRemovedAsync(governorId, governorId, ct))
        {
            Response.StatusCode = StatusCodes.Status410Gone;
            return View("Removed");
        }

        var page = await players.GetProfileAsync(governorId, ct);
        if (page.Status == MightPulseStatus.NotFound)
        {
            Response.StatusCode = StatusCodes.Status404NotFound;
        }

        // Gated data is removed here, before the view exists, so it can never reach the HTML.
        var location = await access.GateAsync("player.location", ct);
        var heroes = await access.GateAsync("player.heroes-gear", ct);
        if (page.Model is { } model)
        {
            if (location is not FeatureGate.Allowed)
                model = model with { X = null, Y = null };
            if (heroes is not FeatureGate.Allowed)
                model = model with { Heroes = [], GovGear = null };
            page = page with { Model = model };
        }

        return View(
            new PlayerProfilePageVm(governorId, page)
            {
                LocationGate = location is FeatureGate.Allowed ? null : location,
                HeroesGate = heroes is FeatureGate.Allowed ? null : heroes,
                FullImageAllowed = await access.CanAsync("player.full-image", ct),
            }
        );
    }
}

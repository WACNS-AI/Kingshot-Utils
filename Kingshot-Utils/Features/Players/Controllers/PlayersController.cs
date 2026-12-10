using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Input;
using Kingshot_Utils.Features.Players;
using Kingshot_Utils.Features.Privacy;
using Kingshot_Utils.MightPulse;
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
    Kingshot_Utils.Features.Privacy.IPlayerPrivacy privacy,
    Kingshot_Utils.Features.Sensitive.ISensitiveData sensitive,
    Kingshot_Utils.Features.Access.Preview.PreviewBuilder preview,
    Kingshot_Utils.Features.Insights.IInsightEngine insights
) : Controller
{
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
            return Redirect("/intel/compare?type=players&bad=1&ids=" + Uri.EscapeDataString(ids ?? "") + "#compare-ids");
        }

        var page = await players.CompareAsync(list, ct);
        return View(new PlayerCompareRequestVm(list, ids, page));
    }

    [HttpGet("{id}"), RequireFeature("player.lookup"), Previewable("player.lookup")]
    public async Task<IActionResult> Profile(string id, string? open, CancellationToken ct)
    {
        if (!IdParsing.TryParseGovernorId(id, out var governorId))
        {
            // Not a governor id: the Intel page searches it as text.
            return Redirect("/intel?type=players&q=" + Uri.EscapeDataString(id));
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
            if (stored.Model is not { } found)
                return View("~/Views/Shared/PreviewPage.cshtml", preview.PlayerNotStored(governorId));
            // The best stored verdict lines for this player (stored data only; the engine makes no MightPulse call).
            var insight = await insights.PlayerAsync(
                new Kingshot_Utils.Features.Insights.PlayerInsightRequest(
                    null,
                    long.Parse(governorId, System.Globalization.CultureInfo.InvariantCulture),
                    (int?)found.Kid
                ),
                ct
            );
            var lines = await preview.VerdictsAsync(Kingshot_Utils.Features.Access.Preview.PreviewBuilder.PlayerLines(insight), access, ct);
            return View("~/Views/Shared/PreviewPage.cshtml", preview.Player(found, lines));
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
}

using Kingshot_Utils.Access;
using Kingshot_Utils.Accounts;
using Kingshot_Utils.Admin;
using Kingshot_Utils.Audit;
using Kingshot_Utils.History;
using Kingshot_Utils.Localization;
using Kingshot_Utils.Paging;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Controllers;

/// <summary>One row of the watchlist page.</summary>
public sealed record WatchRowVm(WatchEntry Entry, string? Name, long? Power, long? Change7d);

/// <summary>The two paged lists: each kind has its own page and its own <c>ap</c> / <c>pp</c> parameter.</summary>
public sealed record WatchlistPageVm(Paged<WatchRowVm> Alliances, Paged<WatchRowVm> Players, bool CanManage);

/// <summary>The site-wide watchlist: anyone may view it (Feature access), only the history manager (the owner) adds or removes.</summary>
[Route("watchlist")]
public sealed class WatchlistController(
    WatchlistStore watchlist,
    HistoryService history,
    IAuthorizationService authorization,
    CurrentVisitor visitor,
    SafeSiteSettings settings
) : Controller
{
    [HttpGet(""), RequireFeature(HistoryFeatures.Watchlist)]
    public async Task<IActionResult> Index(int? ap, int? pp, CancellationToken ct)
    {
        var size = (await settings.GetAsync(ct)).ListPageSize;
        var alliancePage = await watchlist.ListPagedAsync(WatchKind.Alliance, PageRequest.From(ap, size), ct);
        var playerPage = await watchlist.ListPagedAsync(WatchKind.Player, PageRequest.From(pp, size), ct);

        // Only the rows on the two visible pages cost a history lookup.
        var alliances = new List<WatchRowVm>();
        foreach (var e in alliancePage.Items)
        {
            if (e.Kid is { } kid && e.Tag is { } tag)
            {
                var (name, power, change) = await history.WatchedAllianceAsync(kid, tag, e.Aid, ct);
                alliances.Add(new WatchRowVm(e, name, power, change));
            }
        }

        var players = new List<WatchRowVm>();
        foreach (var e in playerPage.Items)
        {
            if (e.GovernorId is { } gid)
            {
                var (member, power, change) = await history.WatchedPlayerAsync(gid, e.Uid, ct);
                players.Add(new WatchRowVm(e, member?.Name, power, change));
            }
        }

        var canManage = (await authorization.AuthorizeAsync(User, AdminAuth.HistoryManagerPolicy)).Succeeded;
        return View(
            new WatchlistPageVm(
                new Paged<WatchRowVm>(alliances, alliancePage.Page, alliancePage.Size, alliancePage.Total),
                new Paged<WatchRowVm>(players, playerPage.Page, playerPage.Size, playerPage.Total),
                canManage
            )
        );
    }

    [HttpPost("add"), ValidateAntiForgeryToken, Authorize(Policy = AdminAuth.HistoryManagerPolicy), Audit("watchlist.add")]
    public async Task<IActionResult> Add(
        string? kind,
        long? governorId,
        long? uid,
        int? kid,
        string? tag,
        long? aid,
        string? returnUrl,
        CancellationToken ct
    )
    {
        if (kind == WatchKind.Player && governorId is > 0)
            await watchlist.AddPlayerAsync(governorId.Value, uid, visitor.UserId, ct);
        else if (kind == WatchKind.Alliance && kid is > 0 && !string.IsNullOrWhiteSpace(tag) && tag.Length <= 20)
            await watchlist.AddAllianceAsync(kid.Value, tag.Trim(), aid, visitor.UserId, ct);
        else
            return BadRequest();
        return Back(returnUrl);
    }

    [HttpPost("remove"), ValidateAntiForgeryToken, Authorize(Policy = AdminAuth.HistoryManagerPolicy), Audit("watchlist.remove")]
    public async Task<IActionResult> Remove(int id, string? returnUrl, CancellationToken ct)
    {
        await watchlist.RemoveAsync(id, ct);
        return Back(returnUrl);
    }

    private IActionResult Back(string? returnUrl) =>
        !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) ? Redirect(returnUrl) : Redirect("/watchlist");
}

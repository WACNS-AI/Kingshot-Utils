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

        // Only the rows on the two visible pages cost a history lookup, and each page takes one batch of queries, not one per row.
        var allianceEntries = alliancePage.Items.Where(e => e.Kid is not null && e.Tag is not null).ToList();
        var allianceHistory = await history.WatchedAlliancesAsync(allianceEntries.Select(e => (e.Kid!.Value, e.Tag!, e.Aid)).ToList(), ct);
        var alliances = allianceEntries
            .Select(e =>
            {
                var (name, power, change) = allianceHistory[(e.Kid!.Value, e.Tag!.ToUpperInvariant())];
                return new WatchRowVm(e, name, power, change);
            })
            .ToList();

        var playerEntries = playerPage.Items.Where(e => e.GovernorId is not null).ToList();
        var playerHistory = await history.WatchedPlayersAsync(playerEntries.Select(e => (e.GovernorId!.Value, e.Uid)).ToList(), ct);
        var players = playerEntries
            .Select(e =>
            {
                var (member, power, change) = playerHistory[e.GovernorId!.Value];
                return new WatchRowVm(e, member?.Name, power, change);
            })
            .ToList();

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

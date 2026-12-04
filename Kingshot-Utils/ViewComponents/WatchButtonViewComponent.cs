using Kingshot_Utils.Admin;
using Microsoft.AspNetCore.Authorization;
using Kingshot_Utils.Features.History;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.ViewComponents;

/// <param name="QuietLink">Watched alliances link to their quiet-members list (off when every alliance page already does).</param>
public sealed record WatchButtonVm(string Kind, long? GovernorId, long? Uid, int? Kid, string? Tag, long? Aid, int? WatchId, string ReturnUrl, bool QuietLink = true);

/// <summary>"Add to watchlist" / "Remove from watchlist" on a profile or alliance page, for those who may manage the watchlist.</summary>
public sealed class WatchButtonViewComponent(WatchlistStore watchlist, IAuthorizationService authorization, Localization.SafeSiteSettings settings) : ViewComponent
{
    public async Task<IViewComponentResult> InvokeAsync(string kind, long? governorId = null, long? uid = null, int? kid = null, string? tag = null, long? aid = null)
    {
        if (!(await authorization.AuthorizeAsync(HttpContext.User, AdminAuth.HistoryManagerPolicy)).Succeeded)
            return Content("");
        var entries = await watchlist.ListAsync(HttpContext.RequestAborted);
        var existing = kind == WatchKind.Player
            ? entries.FirstOrDefault(e => e.Kind == kind && e.GovernorId == governorId)
            : entries.FirstOrDefault(e => e.Kind == kind && aid is not null && e.Aid == aid)
                ?? entries.FirstOrDefault(e =>
                    e.Kind == kind && (aid is null || e.Aid is null) && e.Kid == kid && string.Equals(e.Tag, tag, StringComparison.Ordinal)
                );
        var returnUrl = HttpContext.Request.Path + HttpContext.Request.QueryString;
        var anyQuiet = (await settings.GetAsync(HttpContext.RequestAborted)).QuietMembersAnyAlliance;
        return View(new WatchButtonVm(kind, governorId, uid, kid, tag, aid, existing?.Id, returnUrl, !anyQuiet));
    }
}

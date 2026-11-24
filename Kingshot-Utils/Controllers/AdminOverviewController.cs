using Kingshot_Utils.Accounts;
using Kingshot_Utils.Admin;
using Kingshot_Utils.Features.Admin;
using Kingshot_Utils.Localization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;

namespace Kingshot_Utils.Controllers;

/// <summary>The owner area's home page. The old tabbed <c>/admin</c> addresses redirect to their new pages.</summary>
[Route("admin")]
[Authorize(Policy = AdminAuth.OwnerPolicy)]
public sealed class AdminOverviewController(
    AccountService accounts,
    CurrentVisitor visitor,
    AdminOverviewService overview,
    IStringLocalizer<SharedResource> localizer
) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(string? tab, string? done, string? conn, CancellationToken ct)
    {
        // Runs only after the Owner policy has admitted the request, so an anonymous visitor never reaches a redirect.
        if (AdminLegacyRoutes.TargetFor(tab, done, conn) is { } target)
            return RedirectPermanent(target);

        // A signed-in account that is not the owner, while no owner exists (e.g. someone upgrading with an old break-glass cookie): offer the claim.
        ViewData["ClaimPrompt"] =
            visitor.UserId is { } uid && !await accounts.IsOwnerAsync(uid, ct) && !await accounts.OwnerExistsAsync(ct);

        var model = await overview.GetAsync(ct);
        ViewData[AdminHeadStatus.ViewDataKey] = HeadStatus(model);
        return View(model);
    }

    private AdminHeadStatus HeadStatus(AdminOverview model)
    {
        var attention = model.Attention;
        if (attention.Count == 0)
            return new AdminHeadStatus(localizer["Admin.Overview.HeaderClear"].Value, "ok");

        var tone = attention.Any(i => i.Level == AttentionLevel.Bad) ? "bad" : "warn";
        return new AdminHeadStatus(string.Format(localizer["Admin.Overview.HeaderNeeds"].Value, attention.Count), tone);
    }
}

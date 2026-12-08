using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Admin;
using Kingshot_Utils.Features.AdminSite;
using Kingshot_Utils.Localization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;

namespace Kingshot_Utils.Features.AdminSite.Controllers;

/// <summary>The owner area's home page. The old tabbed <c>/admin</c> addresses redirect to their new pages.</summary>
[Route("admin")]
[Authorize(Policy = AdminAuth.StaffPolicy)]
public sealed class AdminOverviewController(
    AccountService accounts,
    CurrentVisitor visitor,
    AdminOverviewService overview,
    JobControl jobs,
    IAuthorizationService authorization,
    IStringLocalizer<SharedResource> localizer
) : Controller
{
    private static readonly string[] DoneCodes = ["job-paused", "job-resumed", "queue-snoozed"];

    [HttpGet("")]
    public async Task<IActionResult> Index(string? tab, string? done, string? conn, CancellationToken ct)
    {
        // Runs only after the Owner policy has admitted the request, so an anonymous visitor never reaches a redirect.
        if (AdminLegacyRoutes.TargetFor(tab, done, conn) is { } target)
            return RedirectPermanent(target);

        // A signed-in account that is not the owner, while no owner exists (e.g. someone upgrading with an old break-glass cookie): offer the claim.
        ViewData["ClaimPrompt"] =
            visitor.UserId is { } uid && !await accounts.IsOwnerAsync(uid, ct) && !await accounts.OwnerExistsAsync(ct);

        ViewData["JobDone"] = DoneCodes.FirstOrDefault(c => string.Equals(c, done, StringComparison.Ordinal));
        var model = await overview.GetAsync(ct);
        var isOwner = (await authorization.AuthorizeAsync(User, AdminAuth.OwnerPolicy)).Succeeded;
        model = model with { Queue = model.Queue?.For(isOwner) };
        ViewData[AdminHeadStatus.ViewDataKey] = HeadStatus(model);
        return View(model);
    }

    /// <summary>
    /// The owner pauses a background job. The job name must be one of the pausable jobs (anything else is a 404 and changes
    /// nothing). Owner policy, antiforgery, and the global audit filter (which logs the posted job) apply like any owner POST.
    /// </summary>
    [HttpPost("jobs/{job}/pause")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> PauseJob(string job, CancellationToken ct) =>
        await jobs.PauseAsync(job, ct) ? Redirect("/admin?done=job-paused") : NotFound();

    /// <summary>The owner resumes a paused background job. See <see cref="PauseJob"/>.</summary>
    [HttpPost("jobs/{job}/resume")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ResumeJob(string job, CancellationToken ct) =>
        await jobs.ResumeAsync(job, ct) ? Redirect("/admin?done=job-resumed") : NotFound();

    private AdminHeadStatus HeadStatus(AdminOverview model)
    {
        var attention = model.Attention;
        var queueItems = model.Queue?.Items.Where(i => i.Severity >= QueueSeverity.Warn).ToList() ?? [];
        var total = attention.Count + queueItems.Count;
        if (total == 0)
            return new AdminHeadStatus(localizer["Admin.Overview.HeaderClear"].Value, "ok");

        var bad = attention.Any(i => i.Level == AttentionLevel.Bad) || queueItems.Any(i => i.Severity == QueueSeverity.Bad);
        return new AdminHeadStatus(string.Format(localizer["Admin.Overview.HeaderNeeds"].Value, total), bad ? "bad" : "warn");
    }
}

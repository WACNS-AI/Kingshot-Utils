using Kingshot_Utils.Features.Plans;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Admin;
using Kingshot_Utils.Features.AdminMembers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Features.AdminMembers.Controllers;

/// <summary>Owner-only plan editor: names, prices, refresh limits, the default plan, adding and removing plans.</summary>
[Route("admin/plans")]
[Authorize(Policy = AdminAuth.OwnerPolicy)]
public sealed class AdminPlansController(PlanService plans) : Controller
{
    private static readonly string[] DoneCodes = ["saved", "added", "deleted"];

    [HttpGet("")]
    public async Task<IActionResult> Index(string? done, string? error, CancellationToken ct) =>
        View(
            await PageAsync(
                error is null ? [] : [error],
                DoneCodes.FirstOrDefault(c => string.Equals(c, done, StringComparison.Ordinal)),
                null,
                ct
            )
        );

    private async Task<AdminPlansPageModel> PageAsync(IReadOnlyList<string> errors, string? done, Plan? attempted, CancellationToken ct)
    {
        var list = (await plans.ListAsync(ct)).Select(p => attempted is not null && attempted.Id == p.Id ? attempted : p).ToList();
        // Error codes come from this controller only, but a query string can carry anything: render known codes only.
        var known = errors.Where(e => PlanErrorCodes.Contains(e)).ToList();
        return new AdminPlansPageModel(list, known, attempted?.Id, attempted is { Id: 0 } ? attempted : null, done);
    }

    private static readonly string[] PlanErrorCodes = ["Key", "KeyTaken", "Name", "Price", "MinAge", "PerHour", "RateMultiplier", "PlanMissing", "InUse"];

    [HttpPost("{id:int}/save")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Save(
        int id,
        [FromForm] string? name,
        [FromForm] string? displayPrice,
        [FromForm] int? minAge,
        [FromForm] int? perHour,
        [FromForm] int? rateMultiplier,
        [FromForm] int? rank,
        [FromForm] string? enabled,
        [FromForm] string? isDefault,
        CancellationToken ct
    )
    {
        var existing = await plans.GetAsync(id, ct);
        if (existing is null)
            return NotFound();

        var attempt = existing with
        {
            Name = name ?? "",
            DisplayPrice = displayPrice,
            RefreshMinAgeMinutes = minAge ?? -1,
            RefreshesPerHour = perHour ?? -1,
            RateMultiplierPercent = rateMultiplier ?? -1,
            Rank = rank ?? existing.Rank,
            Enabled = enabled == "true",
            IsDefault = isDefault == "true",
        };
        return await TrySaveAsync(attempt, "saved", ct);
    }

    [HttpPost("add")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Add(
        [FromForm] string? key,
        [FromForm] string? name,
        [FromForm] string? displayPrice,
        [FromForm] int? minAge,
        [FromForm] int? perHour,
        [FromForm] int? rateMultiplier,
        [FromForm] int? rank,
        [FromForm] string? enabled,
        [FromForm] string? isDefault,
        CancellationToken ct
    )
    {
        var attempt = new Plan(
            0,
            key ?? "",
            name ?? "",
            displayPrice,
            minAge ?? -1,
            perHour ?? -1,
            rank ?? 0,
            isDefault == "true",
            enabled == "true",
            rateMultiplier ?? -1
        );
        return await TrySaveAsync(attempt, "added", ct);
    }

    private async Task<IActionResult> TrySaveAsync(Plan attempt, string done, CancellationToken ct)
    {
        try
        {
            await plans.SaveAsync(attempt, ct);
        }
        catch (PlanValidationException ex)
        {
            if (ex.Code == "PlanMissing")
                return NotFound();
            // Show the form again with what was typed, so nothing is lost.
            return View("Index", await PageAsync([ex.Code], null, attempt, ct));
        }

        return Redirect($"/admin/plans?done={done}");
    }

    [HttpPost("{id:int}/delete")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id, CancellationToken ct) =>
        Redirect(await plans.DeleteAsync(id, ct) ? "/admin/plans?done=deleted" : "/admin/plans?error=InUse");
}

using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Admin;
using Kingshot_Utils.Features.AdminMembers;
using Kingshot_Utils.Features.Input;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Features.AdminMembers.Controllers;

/// <summary>
/// Owner-only: claims on linked governor IDs. Each open claim shows the screenshot and the code the claimant should have
/// sent in-game; the owner approves (the ID moves to the claimant) or rejects. Also the claim settings. Screenshots of
/// decided claims are deleted after the configured number of days, checked whenever this page opens.
/// </summary>
[Route("admin/claims")]
[Authorize(Policy = AdminAuth.StaffPolicy)]
public sealed class AdminClaimsController(GovernorClaimStore claims, ISiteSettingsService settings, TimeProvider time) : Controller
{
    public const int DecidedShown = 20;
    private static readonly string[] DoneCodes = ["approved", "rejected", "saved"];
    private static readonly string[] ErrorCodes = ["missing"];

    [HttpGet("")]
    public async Task<IActionResult> Index(string? done, string? error, CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        return View(
            await PageAsync(
                ClaimSettingsForm.From(s),
                [],
                DoneCodes.FirstOrDefault(c => c == done),
                ErrorCodes.FirstOrDefault(c => c == error),
                ct
            )
        );
    }

    private async Task<AdminClaimsPageModel> PageAsync(
        ClaimSettingsForm form,
        IReadOnlyList<string> errors,
        string? done,
        string? error,
        CancellationToken ct
    )
    {
        var s = await settings.GetAsync(ct);
        await claims.PruneScreenshotsAsync(time.GetUtcNow().UtcDateTime.AddDays(-s.ClaimScreenshotKeepDays), ct);
        return new(await claims.OpenAsync(ct), await claims.RecentDecidedAsync(DecidedShown, ct), form, errors, done, error);
    }

    /// <summary>The claim's screenshot, for the owner only. Never cached.</summary>
    [HttpGet("{id:long}/screenshot")]
    public async Task<IActionResult> Screenshot(long id, CancellationToken ct)
    {
        if (await claims.ScreenshotAsync(id, ct) is not { } shot)
            return NotFound();
        Response.Headers.CacheControl = "private, no-store";
        return File(shot.Bytes, shot.Type);
    }

    [HttpPost("{id:long}/approve")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Approve(long id, [FromForm] string? note, CancellationToken ct) =>
        Redirect(
            await claims.ApproveAsync(id, note, ct) == ClaimDecisionResult.Done
                ? "/admin/claims?done=approved"
                : "/admin/claims?error=missing"
        );

    [HttpPost("{id:long}/reject")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Reject(long id, [FromForm] string? note, CancellationToken ct) =>
        Redirect(
            await claims.RejectAsync(id, note, ct) == ClaimDecisionResult.Done
                ? "/admin/claims?done=rejected"
                : "/admin/claims?error=missing"
        );

    [HttpPost("settings")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Save([FromForm] ClaimSettingsForm form, CancellationToken ct)
    {
        var errors = ClaimSettingsForm
            .Ranges.Where(r => form.Value(r.Key) is not { } v || v < r.Value.Min || v > r.Value.Max)
            .Select(r => r.Key)
            .ToList();
        string? contact = null;
        if (!string.IsNullOrWhiteSpace(form.ClaimContactGovernorId))
        {
            if (IdParsing.TryParseGovernorId(form.ClaimContactGovernorId, out var gid))
                contact = gid;
            else
                errors.Add(nameof(ClaimSettingsForm.ClaimContactGovernorId));
        }

        if (errors.Count > 0)
            return View("Index", await PageAsync(form, errors, null, null, ct));

        var current = await settings.GetAsync(ct);
        await settings.SaveAsync(
            current with
            {
                ClaimsEnabled = form.ClaimsEnabled,
                ClaimContactGovernorId = contact,
                ClaimScreenshotMaxKb = form.ClaimScreenshotMaxKb!.Value,
                ClaimMaxOpenPerAccount = form.ClaimMaxOpenPerAccount!.Value,
                ClaimScreenshotKeepDays = form.ClaimScreenshotKeepDays!.Value,
                ClaimNoticeDays = form.ClaimNoticeDays!.Value,
            },
            ct
        );
        return Redirect("/admin/claims?done=saved");
    }
}

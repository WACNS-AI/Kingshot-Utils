using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Admin;
using Kingshot_Utils.Features.AdminMembers;
using Kingshot_Utils.Features.Input;
using Kingshot_Utils.Features.Me;
using Kingshot_Utils.Features.Privacy;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Features.SitePages;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Features.AdminMembers.Controllers;

/// <summary>
/// Owner-only: removal requests from tracked players. Accept puts the player on the removal list and deletes their stored
/// copies; Reject closes the request; Undo takes a player off the list. Every POST is audited by the global audit filter.
/// </summary>
[Route("admin/removals")]
[Authorize(Policy = AdminAuth.OwnerPolicy)]
public sealed class AdminRemovalsController(PlayerRemovals removals, CurrentVisitor visitor, ISiteSettingsService settings) : Controller
{
    private static readonly string[] DoneCodes = ["accepted", "rejected", "undone", "saved"];
    private static readonly string[] ErrorCodes = ["missing", "invalid"];

    [HttpGet("")]
    public async Task<IActionResult> Index(string? done, string? error, CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        return View(
            new AdminRemovalsPageModel(
                await removals.PendingAsync(ct),
                await removals.RemovedAsync(ct),
                DoneCodes.FirstOrDefault(c => c == done),
                ErrorCodes.FirstOrDefault(c => c == error),
                new AdminPrivacyRules(
                    s.PrivacyAutoAcceptVerified,
                    s.PrivacyAutoAcceptMethods,
                    PrivacyModes.Normalize(s.PrivacySurfaceBoard),
                    PrivacyModes.Normalize(s.PrivacySurfaceRoster)
                )
            )
        );
    }

    /// <summary>Saves the opt-out rules. Only known verification methods and the two editable surfaces' modes are accepted.</summary>
    [HttpPost("settings")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveRules(
        [FromForm] string? autoAccept,
        [FromForm] string[]? methods,
        [FromForm] string? board,
        [FromForm] string? roster,
        CancellationToken ct
    )
    {
        var chosen = (methods ?? []).Distinct(StringComparer.Ordinal).ToList();
        if (
            chosen.Any(m => !VerificationMethods.IsKnown(m))
            || board is not (PrivacyModes.Drop or PrivacyModes.Mask)
            || roster is not (PrivacyModes.Drop or PrivacyModes.Mask)
        )
            return Redirect("/admin/removals?error=invalid");
        var current = await settings.GetAsync(ct);
        await settings.SaveAsync(
            current with
            {
                PrivacyAutoAcceptVerified = autoAccept == "true",
                PrivacyAutoAcceptMethods = VerificationMethods.All.Where(chosen.Contains).ToList(),
                PrivacySurfaceBoard = board,
                PrivacySurfaceRoster = roster,
            },
            ct
        );
        return Redirect("/admin/removals?done=saved");
    }

    [HttpPost("{id:long}/accept")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Accept(long id, CancellationToken ct) =>
        Redirect(await removals.AcceptAsync(id, visitor.UserId, ct) ? "/admin/removals?done=accepted" : "/admin/removals?error=missing");

    [HttpPost("{id:long}/reject")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Reject(long id, CancellationToken ct) =>
        Redirect(await removals.RejectAsync(id, visitor.UserId, ct) ? "/admin/removals?done=rejected" : "/admin/removals?error=missing");

    [HttpPost("undo")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Undo([FromForm] string? governorId, CancellationToken ct)
    {
        if (!IdParsing.TryParseGovernorId(governorId, out var gid) || !await removals.UndoAsync(gid, ct))
            return Redirect("/admin/removals?error=missing");
        return Redirect("/admin/removals?done=undone");
    }
}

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
public sealed class AdminRemovalsController(PlayerRemovals removals, CurrentVisitor visitor, ISiteSettingsService settings, ISettings catalog, RemovalReceiptSweep receipts) : Controller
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
                ),
                await removals.DecidedAsync(DecidedShown, ct),
                await NoteMaxAsync(ct)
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

    /// <summary>How many decided requests the page lists (the sweep deletes old ones after <c>privacy.removal.receipt_keep_days</c>).</summary>
    private const int DecidedShown = 100;

    /// <summary>The optional note is cut to <c>privacy.removal.note_max_length</c> characters; it is shown to the requester on the private status page.</summary>
    private async Task<int> NoteMaxAsync(CancellationToken ct) =>
        Math.Clamp(await catalog.GetAsync(PrivacySettings.DecisionNoteMaxLength, ct), 1, PlayerRemovals.MaxNote);

    private async Task<string?> NoteAsync(string? note, CancellationToken ct)
    {
        var max = await NoteMaxAsync(ct);
        var trimmed = note?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed.Length > max ? trimmed[..max] : trimmed;
    }

    [HttpPost("{id:long}/accept")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Accept(long id, [FromForm] string? note, CancellationToken ct)
    {
        if (!await removals.AcceptAsync(id, visitor.UserId, RemovalSources.Owner, await NoteAsync(note, ct), ct))
            return Redirect("/admin/removals?error=missing");
        await receipts.AfterDecisionAsync(ct);
        return Redirect("/admin/removals?done=accepted");
    }

    [HttpPost("{id:long}/reject")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Reject(long id, [FromForm] string? note, CancellationToken ct)
    {
        if (!await removals.RejectAsync(id, visitor.UserId, await NoteAsync(note, ct), ct))
            return Redirect("/admin/removals?error=missing");
        await receipts.AfterDecisionAsync(ct);
        return Redirect("/admin/removals?done=rejected");
    }

    [HttpPost("undo")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Undo([FromForm] string? governorId, CancellationToken ct)
    {
        if (!IdParsing.TryParseGovernorId(governorId, out var gid) || !await removals.UndoAsync(gid, ct))
            return Redirect("/admin/removals?error=missing");
        return Redirect("/admin/removals?done=undone");
    }
}

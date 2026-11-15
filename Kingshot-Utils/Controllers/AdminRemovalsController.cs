using Kingshot_Utils.Accounts;
using Kingshot_Utils.Admin;
using Kingshot_Utils.Features.Input;
using Kingshot_Utils.Privacy;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Controllers;

public sealed record AdminRemovalsPageModel(
    IReadOnlyList<RemovalRequest> Pending,
    IReadOnlyList<PlayerRemoval> Removed,
    string? Done,
    string? Error
);

/// <summary>
/// Owner-only: removal requests from tracked players. Accept puts the player on the removal list and deletes their stored
/// copies; Reject closes the request; Undo takes a player off the list. Every POST is audited by the global audit filter.
/// </summary>
[Route("admin/removals")]
[Authorize(Policy = AdminAuth.OwnerPolicy)]
public sealed class AdminRemovalsController(PlayerRemovals removals, CurrentVisitor visitor) : Controller
{
    private static readonly string[] DoneCodes = ["accepted", "rejected", "undone"];
    private static readonly string[] ErrorCodes = ["missing"];

    [HttpGet("")]
    public async Task<IActionResult> Index(string? done, string? error, CancellationToken ct) =>
        View(
            new AdminRemovalsPageModel(
                await removals.PendingAsync(ct),
                await removals.RemovedAsync(ct),
                DoneCodes.FirstOrDefault(c => c == done),
                ErrorCodes.FirstOrDefault(c => c == error)
            )
        );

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

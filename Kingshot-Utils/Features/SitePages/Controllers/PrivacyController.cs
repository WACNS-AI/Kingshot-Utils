using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.Privacy;
using Kingshot_Utils.Features.Input;
using Kingshot_Utils.Features.SitePages;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Kingshot_Utils.Features.SitePages.Controllers;

/// <summary>
/// The privacy policy and data-deletion instructions that Google and Facebook require sign-in apps to publish, and the
/// removal request form for players the site tracks. The form is always on (not behind Feature access): it is the only
/// way for a tracked player to ask to be removed.
/// </summary>
[AllowAnonymous]
public sealed class PrivacyController(IOptOutService optOut, PlayerRemovals removals, CurrentVisitor visitor) : Controller
{
    [HttpGet("privacy")]
    public IActionResult Index() => View();

    [HttpGet("privacy/delete-data")]
    public IActionResult DeleteData() => View();

    [HttpGet("privacy/remove-player")]
    public IActionResult RemovePlayer(string? sent) => View(new RemovePlayerFormVm(Sent: sent is "1" or "done", Done: sent == "done"));

    [HttpPost("privacy/remove-player")]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting(LiveApiRateLimiting.PolicyName)]
    public async Task<IActionResult> RemovePlayer(
        [FromForm] string? governorId,
        [FromForm] string? contact,
        [FromForm] string? reason,
        CancellationToken ct
    )
    {
        var idOk = IdParsing.TryParseGovernorId(governorId, out var gid);
        var trimmedReason = reason?.Trim() ?? "";
        var trimmedContact = string.IsNullOrWhiteSpace(contact) ? null : contact.Trim();
        var reasonOk = trimmedReason.Length is > 0 and <= PlayerRemovals.MaxReason;
        var contactOk = trimmedContact is null || trimmedContact.Length <= PlayerRemovals.MaxContact;
        if (!idOk || !reasonOk || !contactOk)
        {
            Response.StatusCode = StatusCodes.Status400BadRequest;
            return View(
                new RemovePlayerFormVm(
                    governorId,
                    contact,
                    reason,
                    GovernorIdInvalid: !idOk,
                    ReasonInvalid: !reasonOk,
                    ContactInvalid: !contactOk
                )
            );
        }

        // A signed-in verified holder is removed at once; anyone else waits for the owner. The receipt token is for the status page (S8).
        var receipt = await optOut.RequestAsync(visitor.UserId, gid, trimmedReason, trimmedContact, ClientIp.Of(HttpContext), ct);
        var instant = await removals.StatusAsync(receipt.RequestId, ct) == "accepted";
        return Redirect(instant ? "/privacy/remove-player?sent=done" : "/privacy/remove-player?sent=1");
    }
}

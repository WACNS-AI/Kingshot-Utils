using Kingshot_Utils.Access;
using Kingshot_Utils.Features.Input;
using Kingshot_Utils.Privacy;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Kingshot_Utils.Controllers;

/// <summary>The form a tracked player uses to ask to be removed. Invalid fields come back flagged; values are kept.</summary>
public sealed record RemovePlayerFormVm(
    string? GovernorId = null,
    string? Contact = null,
    string? Reason = null,
    bool Sent = false,
    bool GovernorIdInvalid = false,
    bool ReasonInvalid = false,
    bool ContactInvalid = false
);

/// <summary>
/// The privacy policy and data-deletion instructions that Google and Facebook require sign-in apps to publish, and the
/// removal request form for players the site tracks. The form is always on (not behind Feature access): it is the only
/// way for a tracked player to ask to be removed.
/// </summary>
[AllowAnonymous]
public sealed class PrivacyController(PlayerRemovals removals) : Controller
{
    [HttpGet("privacy")]
    public IActionResult Index() => View();

    [HttpGet("privacy/delete-data")]
    public IActionResult DeleteData() => View();

    [HttpGet("privacy/remove-player")]
    public IActionResult RemovePlayer(string? sent) => View(new RemovePlayerFormVm(Sent: sent == "1"));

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

        await removals.RequestAsync(gid, trimmedContact, trimmedReason, ClientIp.Of(HttpContext), ct);
        return Redirect("/privacy/remove-player?sent=1");
    }
}

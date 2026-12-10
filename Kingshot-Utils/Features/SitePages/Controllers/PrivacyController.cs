using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.Privacy;
using Kingshot_Utils.Features.Input;
using Kingshot_Utils.Features.SitePages;
using Kingshot_Utils.Settings;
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
public sealed class PrivacyController(IOptOutService optOut, PlayerRemovals removals, CurrentVisitor visitor, PrivacyService privacy, ISettings settings, RemovalReceiptSweep receipts) : Controller
{
    /// <summary>The public page: the summary and the stores, generated from the privacy catalog with retention text from the live settings. No per-user data.</summary>
    [HttpGet("privacy")]
    public async Task<IActionResult> Index(CancellationToken ct) => View(await privacy.GroupsAsync(ct));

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

        // A signed-in verified holder is removed at once; anyone else waits for the owner. The receipt token is shown once, here, in this response:
        // not a redirect (so it never travels in a Location header or a query string) and never cached. Only its hash is stored.
        var receipt = await optOut.RequestAsync(visitor.UserId, gid, trimmedReason, trimmedContact, ClientIp.Of(HttpContext), ct);
        var instant = await removals.StatusAsync(receipt.RequestId, ct) == "accepted";
        if (instant)
            await receipts.AfterDecisionAsync(ct);
        PrivateHeaders();
        return View(new RemovePlayerFormVm(Sent: true, Done: instant, Link: new PrivateLinkVm(RemovalStatusPage.PathFor(receipt.Token), instant)));
    }

    /// <summary>
    /// The private status page of one request. A token that is not a token and one that matches nothing get the same plain 404. It is not indexed, sends no
    /// referrer, is never cached, and has its own limit per address.
    /// </summary>
    [HttpGet("privacy/removal/{token}")]
    [EnableRateLimiting(LiveApiRateLimiting.RemovalStatusPolicyName)]
    public async Task<IActionResult> Removal(string token, CancellationToken ct)
    {
        PrivateHeaders();
        var status = await removals.StatusByTokenAsync(token, ct);
        if (status is null)
        {
            Response.StatusCode = StatusCodes.Status404NotFound;
            return View("RemovalNotFound");
        }

        return View(
            "Removal",
            new RemovalStatusVm(
                status.Status,
                status.CreatedUtc,
                status.DecidedUtc,
                status.Note,
                status.Cleared.OrderBy(c => c.Key, StringComparer.Ordinal).ToList(),
                await settings.GetAsync(PrivacySettings.RemovalReviewTargetDays, ct)
            )
        );
    }

    private void PrivateHeaders()
    {
        Response.Headers["Cache-Control"] = "no-store";
        Response.Headers["X-Robots-Tag"] = "noindex, nofollow";
        Response.Headers["Referrer-Policy"] = "no-referrer";
    }
}

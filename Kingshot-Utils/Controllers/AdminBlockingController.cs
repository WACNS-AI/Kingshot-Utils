using Kingshot_Utils.Access;
using Kingshot_Utils.Accounts;
using Kingshot_Utils.Admin;
using Kingshot_Utils.Data;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Controllers;

public sealed record BannedAccount(long Id, string DisplayName, DateTime BannedUtc);

public sealed record AdminBlockingPageModel(
    IReadOnlyList<IpBlock> Blocks,
    IReadOnlyList<BannedAccount> Banned,
    string? Message,
    string? YourIp,
    string? Prefill,
    string? Done,
    string? Error
);

/// <summary>Owner-only blocking: IP addresses and ranges, the blocked-page message, and the list of banned accounts.</summary>
[Route("admin/blocking")]
[Authorize(Policy = AdminAuth.OwnerPolicy)]
public sealed class AdminBlockingController(
    IpBlockList blocks,
    IMySqlDb db,
    ISiteSettingsService settings,
    CurrentVisitor visitor,
    TimeProvider time
) : Controller
{
    public const int MaxMessage = 280;
    private static readonly string[] DoneCodes = ["added", "removed", "saved"];
    private static readonly string[] ErrorCodes =
    [
        "Invalid",
        "Loopback",
        "OwnAddress",
        "Duplicate",
        "ReasonTooLong",
        "ExpiryInPast",
        "date",
        "message",
    ];

    [HttpGet("")]
    public async Task<IActionResult> Index(string? ip, string? done, string? error, CancellationToken ct)
    {
        var banned = await db.QueryAsync<BannedRow>(
            "SELECT id AS Id, display_name AS DisplayName, banned_utc AS BannedUtc FROM users WHERE banned_utc IS NOT NULL ORDER BY banned_utc DESC",
            readOnly: true,
            ct: ct
        );
        return View(
            new AdminBlockingPageModel(
                await blocks.ListAsync(ct),
                banned.Select(b => new BannedAccount(b.Id, b.DisplayName, DateTime.SpecifyKind(b.BannedUtc, DateTimeKind.Utc))).ToList(),
                (await settings.GetAsync(ct)).IpBlockMessage,
                ClientIp.Of(HttpContext),
                IpBlockList.TryParse(ip, out _) ? ip!.Trim() : null,
                DoneCodes.FirstOrDefault(c => c == done),
                ErrorCodes.FirstOrDefault(c => c == error)
            )
        );
    }

    [HttpPost("add")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Add(
        [FromForm] string? network,
        [FromForm] string? reason,
        [FromForm] string? expires,
        CancellationToken ct
    )
    {
        DateTime? until = null;
        if (!string.IsNullOrWhiteSpace(expires))
        {
            // The picked date is the last blocked day (UTC).
            if (AdminAuditController.Date(expires) is not { } d)
                return Redirect("/admin/blocking?error=date");
            until = d.AddDays(1);
        }

        var result = await blocks.AddAsync(network, reason, until, visitor.UserId, ClientIp.Address(HttpContext), ct);
        return Redirect(
            result == IpBlockError.None
                ? "/admin/blocking?done=added"
                : $"/admin/blocking?error={result}"
                    + (IpBlockList.TryParse(network, out _) ? "&ip=" + Uri.EscapeDataString(network!.Trim()) : "")
        );
    }

    [HttpPost("{id:int}/remove")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Remove(int id, CancellationToken ct)
    {
        await blocks.RemoveAsync(id, ct);
        return Redirect("/admin/blocking?done=removed");
    }

    [HttpPost("message")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveMessage([FromForm] string? message, CancellationToken ct)
    {
        message = string.IsNullOrWhiteSpace(message) ? null : message.Trim();
        if (message is { Length: > MaxMessage })
            return Redirect("/admin/blocking?error=message");
        var s = await settings.GetAsync(ct);
        await settings.SaveAsync(s with { IpBlockMessage = message }, ct);
        return Redirect("/admin/blocking?done=saved");
    }

    private sealed class BannedRow
    {
        public long Id { get; set; }
        public string DisplayName { get; set; } = "";
        public DateTime BannedUtc { get; set; }
    }
}

using Kingshot_Utils.Admin;
using Kingshot_Utils.Audit;
using Kingshot_Utils.Features.Accounts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Features.AdminSite.Controllers;

/// <summary>Snoozing an item of the "Needs you" queue. Owner only: it changes what the owner sees, and a manager only reads.</summary>
[Route("admin/queue")]
[Authorize(Policy = AdminAuth.OwnerPolicy)]
public sealed class AdminQueueController(INeedsYouService queue, CurrentVisitor visitor) : Controller
{
    /// <summary>Snoozes one item for one of the offered hours. An item that is gone or hours that are not offered change nothing.</summary>
    [HttpPost("snooze")]
    [ValidateAntiForgeryToken]
    [Audit("admin.queue-snooze")]
    public async Task<IActionResult> Snooze([FromForm] string? key, [FromForm] int hours, CancellationToken ct)
    {
        var ok = !string.IsNullOrWhiteSpace(key) && key.Length <= AdminQueueSnoozeStore.MaxKey && await queue.SnoozeAsync(key, hours, visitor.DisplayName ?? "owner", ct);
        return Redirect(ok ? "/admin?done=queue-snoozed" : "/admin");
    }
}

using Kingshot_Utils.Access;
using Kingshot_Utils.History;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Controllers;

/// <summary>History pages that are not part of a player, alliance or kingdom page.</summary>
[Route("history")]
public sealed class HistoryController(HistoryService history) : Controller
{
    /// <summary>The quiet-members review list for the home alliance or a watched one (<paramref name="a"/> = "kid/TAG").</summary>
    [HttpGet("quiet"), RequireFeature(HistoryFeatures.Quiet)]
    public async Task<IActionResult> Quiet(string? a, CancellationToken ct) => View(await history.QuietMembersAsync(a, ct));
}

using Kingshot_Utils.Access;
using Kingshot_Utils.History;
using Kingshot_Utils.Localization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Controllers;

/// <summary>History pages that are not part of a player, alliance or kingdom page.</summary>
[Route("history")]
public sealed class HistoryController(HistoryService history, SafeSiteSettings settings) : Controller
{
    /// <summary>The groups on the alliance-page fold that may be opened with <c>open=</c> (the Quiet group is always loaded).</summary>
    private static readonly string[] OpenableGroups = ["signals", "nodata"];

    /// <summary>
    /// The quiet-members review list (<paramref name="a"/> = "kid/TAG"); see <see cref="HistoryService.QuietMembersAsync"/>.
    /// <paramref name="open"/> is a comma-separated list of the closed folds to load; <paramref name="qp"/>, <paramref name="sp"/>
    /// and <paramref name="np"/> are the group pages (a group with a page is loaded too).
    /// </summary>
    [HttpGet("quiet"), RequireFeature(HistoryFeatures.Quiet)]
    public async Task<IActionResult> Quiet(string? a, int? qp, int? sp, int? np, string? open, CancellationToken ct)
    {
        var size = (await settings.GetAsync(ct)).ListPageSize;
        var asked = (open ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(name => OpenableGroups.Contains(name, StringComparer.Ordinal))
            .ToHashSet(StringComparer.Ordinal);
        var paging = new QuietPaging(qp, sp, np, asked, size);
        return View(await history.QuietMembersAsync(a, paging, ct));
    }
}

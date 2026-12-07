using System.Globalization;
using Kingshot_Utils.Admin;
using Kingshot_Utils.Features.AllianceAccents;
using Kingshot_Utils.Paging;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Features.AdminData.Controllers;

/// <summary>
/// The alliance colours list in front of the per-alliance page: every alliance that has a colour, and a "Kingdom + Tag + Open" form.
/// Staff policy like the per-alliance page it leads to (a manager can read it; the method rule keeps a read-only manager from saving).
/// </summary>
[Route("admin/alliances")]
[Authorize(Policy = AdminAuth.StaffPolicy)]
public sealed class AdminAllianceAccentListController(AllianceAccentStore accents, Localization.SafeSiteSettings settings) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index([FromQuery] int? page, CancellationToken ct) =>
        View(new AdminAllianceAccentListModel(await PageAsync(page, ct), null, null, false, false));

    [HttpPost("open")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Open([FromForm] string? kingdom, [FromForm] string? tag, CancellationToken ct)
    {
        var typedKingdom = kingdom?.Trim();
        var typedTag = tag?.Trim();
        if (!int.TryParse(typedKingdom, NumberStyles.None, CultureInfo.InvariantCulture, out var kid)
            || kid < 1
            || string.IsNullOrEmpty(typedTag)
            || typedTag.Length > AllianceAccentStore.MaxTagLength)
            return View("Index", new AdminAllianceAccentListModel(await PageAsync(null, ct), typedKingdom, typedTag, false, true));
        if (!await accents.AllianceExistsAsync(kid, typedTag, ct))
            return View("Index", new AdminAllianceAccentListModel(await PageAsync(null, ct), typedKingdom, typedTag, true, false));
        return Redirect($"/admin/alliances/{kid.ToString(CultureInfo.InvariantCulture)}/{Uri.EscapeDataString(typedTag)}/accent");
    }

    private async Task<Paged<AllianceAccentRow>> PageAsync(int? page, CancellationToken ct)
    {
        var size = (await settings.GetAsync(ct)).AdminListPageSize;
        var total = await accents.CountAsync(ct);
        var request = PageRequest.From(page, size).ClampTo(total);
        return Paged<AllianceAccentRow>.Of(await accents.ListAsync(request, ct), total, request);
    }
}

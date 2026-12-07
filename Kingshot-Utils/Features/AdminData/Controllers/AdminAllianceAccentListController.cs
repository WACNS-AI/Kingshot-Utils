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
    public async Task<IActionResult> Index([FromQuery] int? page, [FromQuery] string? error, [FromQuery] string? kid, [FromQuery] string? tag, CancellationToken ct) =>
        View(new AdminAllianceAccentListModel(await PageAsync(page, ct), kid, tag, error == "unknown", error == "invalid"));

    /// <summary>
    /// A plain GET lookup, so a read-only manager can use it (it changes nothing). Goes to the alliance's colour page, or back to the
    /// list (the canonical address, so the pager links stay right) with what was typed and what went wrong.
    /// </summary>
    [HttpGet("open")]
    public async Task<IActionResult> Open([FromQuery] string? kid, [FromQuery] string? tag, CancellationToken ct)
    {
        var typedKingdom = kid?.Trim();
        var typedTag = tag?.Trim();
        if (!int.TryParse(typedKingdom, NumberStyles.None, CultureInfo.InvariantCulture, out var id)
            || id < 1
            || string.IsNullOrEmpty(typedTag)
            || typedTag.Length > AllianceAccentStore.MaxTagLength)
            return Back("invalid", typedKingdom, typedTag);
        if (!await accents.AllianceExistsAsync(id, typedTag, ct))
            return Back("unknown", typedKingdom, typedTag);
        return Redirect($"/admin/alliances/{id.ToString(CultureInfo.InvariantCulture)}/{Uri.EscapeDataString(typedTag)}/accent");
    }

    private RedirectResult Back(string error, string? kid, string? tag) =>
        Redirect($"/admin/alliances?error={error}&kid={Uri.EscapeDataString(kid ?? "")}&tag={Uri.EscapeDataString(tag ?? "")}");

    private async Task<Paged<AllianceAccentRow>> PageAsync(int? page, CancellationToken ct)
    {
        var size = (await settings.GetAsync(ct)).AdminListPageSize;
        var total = await accents.CountAsync(ct);
        var request = PageRequest.From(page, size).ClampTo(total);
        return Paged<AllianceAccentRow>.Of(await accents.ListAsync(request, ct), total, request);
    }
}

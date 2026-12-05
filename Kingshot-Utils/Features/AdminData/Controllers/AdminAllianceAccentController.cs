using System.Globalization;
using Kingshot_Utils.Admin;
using Kingshot_Utils.Features.AdminData;
using Kingshot_Utils.Features.AllianceAccents;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Features.AdminData.Controllers;

/// <summary>Owner-only: the colour (a hue, 0-359) an alliance's pages wear. An empty hue clears it. Only alliances the search index knows can be coloured (anything else is a 404).</summary>
[Route("admin/alliances/{kid:int}/{tag}/accent")]
[Authorize(Policy = AdminAuth.OwnerPolicy)]
public sealed class AdminAllianceAccentController(AllianceAccentStore accents) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(int kid, string tag, bool saved, CancellationToken ct)
    {
        if (!ValidTag(tag) || !await accents.AllianceExistsAsync(kid, tag, ct))
            return NotFound();
        var hue = await accents.GetHueAsync(kid, tag, ct);
        return View(new AdminAllianceAccentPageModel(kid, tag, hue?.ToString(CultureInfo.InvariantCulture), false, saved));
    }

    [HttpPost("")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Save(int kid, string tag, [FromForm] string? hue, CancellationToken ct)
    {
        if (!ValidTag(tag) || !await accents.AllianceExistsAsync(kid, tag, ct))
            return NotFound();
        var typed = hue?.Trim();
        int? value = null;
        if (!string.IsNullOrEmpty(typed))
        {
            if (!int.TryParse(typed, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) || !AccentColour.IsHue(parsed))
                return View("Index", new AdminAllianceAccentPageModel(kid, tag, typed, true, false));
            value = parsed;
        }

        await accents.SetAsync(kid, tag, value, ct);
        return RedirectToAction(nameof(Index), new { kid, tag, saved = true });
    }

    private static bool ValidTag(string tag) => !string.IsNullOrWhiteSpace(tag) && tag.Length <= AllianceAccentStore.MaxTagLength;
}

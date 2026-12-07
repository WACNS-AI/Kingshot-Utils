using System.Text.Json;
using Kingshot_Utils.Admin;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Features.AdminSite.Controllers;

/// <summary>
/// The one endpoint behind every <c>&lt;settings-group&gt;</c> form: saves every field of a group together or none, and goes back to the page
/// that holds the form. Errors and the posted text travel in TempData so the form shows every problem at once. Owner only.
/// </summary>
[Route("admin/settings/group")]
[Authorize(Policy = AdminAuth.OwnerPolicy)]
public sealed class AdminSettingsGroupController(SettingsGroupService groups, CurrentVisitor visitor) : Controller
{
    public const string SavedKey = "settings.group.saved";
    public const string ErrorsKey = "settings.group.errors";
    public const string PostedKey = "settings.group.posted";

    [HttpPost("{group}")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Save(string group, [FromForm] string? returnUrl, CancellationToken ct)
    {
        var target = !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) ? returnUrl : "/admin/settings";
        var defs = groups.Defs(group);
        if (defs.Count == 0)
            return NotFound();

        var posted = new Dictionary<string, string>();
        foreach (var def in defs)
            if (Request.Form.TryGetValue(SettingsGroupService.FieldPrefix + def.Key, out var values) && values.Count > 0)
                posted[def.Key] = values[^1] ?? "";

        var result = await groups.SaveAsync(group, posted, visitor.DisplayName ?? "owner", ct);
        TempData[group + ":" + SavedKey] = result.Ok ? result.Saved.ToString() : null;
        if (!result.Ok)
        {
            TempData[group + ":" + ErrorsKey] = JsonSerializer.Serialize(result.Errors.ToDictionary(e => e.Key, e => new[] { e.Value.ErrorKey ?? "" }.Concat(e.Value.ErrorArgs ?? []).ToArray()));
            TempData[group + ":" + PostedKey] = JsonSerializer.Serialize(
                posted.Where(p => !defs.First(d => d.Key == p.Key).Sensitive).ToDictionary(p => p.Key, p => p.Value)
            );
        }

        return LocalRedirect(target);
    }
}

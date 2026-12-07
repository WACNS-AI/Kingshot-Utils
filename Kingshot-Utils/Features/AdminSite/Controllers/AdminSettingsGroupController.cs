using System.Text.Json;
using Kingshot_Utils.Admin;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.Quota;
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
public sealed class AdminSettingsGroupController(SettingsGroupService groups, ISettings settings, CurrentVisitor visitor, IQuotaGate gate) : Controller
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

        // A change that adds MightPulse calls (a feature switched on, an interval lowered) is checked against the quota plan first (§4.2).
        var pending = new Dictionary<string, object>();
        foreach (var def in defs.Where(d => !d.Sensitive && posted.ContainsKey(d.Key)))
        {
            var (json, error) = SettingFormCodec.ToJson(def, posted[def.Key]);
            if (error is null && SettingValues.Parse(def, json!) is { Error: null, Value: { } value })
                pending[def.Key] = value;
        }

        if (pending.Count > 0 && await gate.GuardAsync(HttpContext, new SettingsChange(Settings: pending), ct) is { } check)
            return this.QuotaCheckPage(check, target);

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

    /// <summary>Deletes one setting's override, so the default applies again. Changes nothing else on the page; the store audits it.</summary>
    [HttpPost("{group}/reset/{key}")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Reset(string group, string key, [FromForm] string? returnUrl, CancellationToken ct)
    {
        if (groups.Defs(group).All(d => d.Key != key))
            return NotFound();
        await settings.ResetAsync(key, visitor.DisplayName ?? "owner", ct);
        TempData[group + ":" + SavedKey] = "1";
        return LocalRedirect(!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) ? returnUrl : "/admin/settings");
    }
}

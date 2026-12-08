using Kingshot_Utils.Admin;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;

namespace Kingshot_Utils.Features.AdminSite.Controllers;

/// <summary>
/// Every catalog setting on one page: grouped, searchable (key, label and help in the visitor's language), with a "changed only" filter.
/// Staff may look; saving and resetting go through the owner-only group endpoint.
/// </summary>
[Route("admin/settings/all")]
[Authorize(Policy = AdminAuth.StaffPolicy)]
public sealed class AdminAllSettingsController(ISettings settings, IStringLocalizer<SharedResource> l) : Controller
{
    public const int MaxQueryLength = 80;

    [HttpGet("")]
    public async Task<IActionResult> Index(string? q, bool modified, CancellationToken ct)
    {
        var query = (q ?? "").Trim();
        if (query.Length > MaxQueryLength)
            query = query[..MaxQueryLength];

        var all = await settings.ListAsync(null, null, ct);
        var hits = all.Where(s => (!modified || s.Modified) && Matches(s.Def, query));
        var groups = hits
            .GroupBy(s => s.Def.Group, StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new AllSettingsGroupVm(g.Key, GroupTitle(g.Key), g.Select(s => s.Def.Key).ToList(), g.Count(s => s.Modified)))
            .ToList();
        return View(new AllSettingsVm(query, modified, all.Count, groups));
    }

    private bool Matches(SettingDef def, string query) =>
        query.Length == 0
        || def.Key.Contains(query, StringComparison.OrdinalIgnoreCase)
        || l[def.LabelKey].Value.Contains(query, StringComparison.CurrentCultureIgnoreCase)
        || l[def.HelpKey].Value.Contains(query, StringComparison.CurrentCultureIgnoreCase);

    /// <summary>The group's name: its resource <c>Settings.GroupName.{group}</c> when there is one, else the group id with a capital.</summary>
    private string GroupTitle(string group)
    {
        var text = l["Settings.GroupName." + group];
        return text.ResourceNotFound ? char.ToUpperInvariant(group[0]) + group[1..].Replace('_', ' ') : text.Value;
    }
}

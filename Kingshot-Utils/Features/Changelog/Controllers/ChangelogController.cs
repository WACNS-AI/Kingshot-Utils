using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Features.Changelog.Controllers;

/// <summary>What's new: the published entries, newest first, with a filter by kind. Visiting it clears the What's new dot (the shell does that).</summary>
[AllowAnonymous]
[RequireFeature(ChangelogFeatures.View)]
public sealed class ChangelogController(ChangelogService changelog, ISettings settings) : Controller
{
    [HttpGet("/changelog")]
    public async Task<IActionResult> Index(string? kind, string? before, string? after, CancellationToken ct)
    {
        if (!await settings.GetAsync(ChangelogSettings.Enabled, ct))
            return NotFound();
        var kinds = await settings.GetAsync(ChangelogSettings.Kinds, ct);
        var selected = kinds.FirstOrDefault(k => string.Equals(k, kind, StringComparison.Ordinal));
        return View(new ChangelogPageVm(await changelog.ListPublishedAsync(selected, before, after, ct), selected, kinds));
    }
}

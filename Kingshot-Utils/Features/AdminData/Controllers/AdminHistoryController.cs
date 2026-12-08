using Kingshot_Utils.Admin;
using Kingshot_Utils.Features.AdminData;
using Kingshot_Utils.Features.History;
using Kingshot_Utils.Features.Quota;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Features.AdminData.Controllers;

/// <summary>Owner-only: how much history the site holds, and every history setting.</summary>
[Route("admin/history")]
[Authorize(Policy = AdminAuth.StaffPolicy)]
public sealed class AdminHistoryController(HistoryStore history, ISiteSettingsService settings, Kingshot_Utils.Features.Quota.IQuotaGate gate, Intel.Changes.ChangeStore? changes = null) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(string? done, CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        return View(await PageAsync(HistorySettingsForm.From(s), [], done == "saved" ? done : null, ct));
    }

    private async Task<AdminHistoryPageModel> PageAsync(HistorySettingsForm form, IReadOnlyList<string> errors, string? done, CancellationToken ct) =>
        new(await history.CountsAsync(ct), await history.LastJobDayAsync(ct), form, errors, done, changes is null ? null : await changes.CaughtUpAsync(ct));

    [HttpPost("settings")]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = AdminAuth.OwnerPolicy)]
    public async Task<IActionResult> Save([FromForm] HistorySettingsForm form, CancellationToken ct)
    {
        var errors = HistorySettingsForm
            .Ranges.Where(r => form.Value(r.Key) is not { } v || v < r.Value.Min || v > r.Value.Max)
            .Select(r => r.Key)
            .ToList();
        if (errors.Count > 0)
            return View("Index", await PageAsync(form, errors, null, ct));

        var current = await settings.GetAsync(ct);
        var next = current with
        {
            SnapshotJobEnabled = form.SnapshotJobEnabled,
            SnapshotLinkedPlayers = form.SnapshotLinkedPlayers,
            QuietMembersAnyAlliance = form.QuietMembersAnyAlliance,
            SnapshotHourUtc = form.SnapshotHourUtc!.Value,
            SnapshotRetentionDays = form.SnapshotRetentionDays!.Value,
            DepartedTrackDays = form.DepartedTrackDays!.Value,
            InactiveDays = form.InactiveDays!.Value,
            HistoryBaselineToleranceDays = form.HistoryBaselineToleranceDays!.Value,
            QuietMembersDays = form.QuietMembersDays!.Value,
        };
        if (await gate.GuardAsync(HttpContext, new Kingshot_Utils.Features.Quota.SettingsChange(next), ct) is { } check)
            return this.QuotaCheckPage(check, "/admin/history");
        await settings.SaveAsync(next, ct);
        return Redirect("/admin/history?done=saved");
    }
}

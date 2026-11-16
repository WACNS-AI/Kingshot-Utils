using Kingshot_Utils.Admin;
using Kingshot_Utils.History;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Controllers;

/// <summary>Every history setting as typed on Admin → History.</summary>
public sealed class HistorySettingsForm
{
    public bool SnapshotJobEnabled { get; set; }
    public bool SnapshotLinkedPlayers { get; set; }
    public bool QuietMembersAnyAlliance { get; set; }
    public int? SnapshotHourUtc { get; set; }
    public int? SnapshotRetentionDays { get; set; }
    public int? DepartedTrackDays { get; set; }
    public int? InactiveDays { get; set; }
    public int? HistoryBaselineToleranceDays { get; set; }
    public int? QuietMembersDays { get; set; }

    public static HistorySettingsForm From(SiteSettings s) =>
        new()
        {
            SnapshotJobEnabled = s.SnapshotJobEnabled,
            SnapshotLinkedPlayers = s.SnapshotLinkedPlayers,
            QuietMembersAnyAlliance = s.QuietMembersAnyAlliance,
            SnapshotHourUtc = s.SnapshotHourUtc,
            SnapshotRetentionDays = s.SnapshotRetentionDays,
            DepartedTrackDays = s.DepartedTrackDays,
            InactiveDays = s.InactiveDays,
            HistoryBaselineToleranceDays = s.HistoryBaselineToleranceDays,
            QuietMembersDays = s.QuietMembersDays,
        };

    /// <summary>Field name → (min, max) for every number on the form.</summary>
    public static readonly IReadOnlyDictionary<string, (int Min, int Max)> Ranges = new Dictionary<string, (int, int)>
    {
        [nameof(SnapshotHourUtc)] = (0, 23),
        [nameof(SnapshotRetentionDays)] = (0, 3650),
        [nameof(DepartedTrackDays)] = (0, 90),
        [nameof(InactiveDays)] = (2, 60),
        [nameof(HistoryBaselineToleranceDays)] = (0, 14),
        [nameof(QuietMembersDays)] = (2, 90),
    };

    public int? Value(string name) => (int?)typeof(HistorySettingsForm).GetProperty(name)!.GetValue(this);
}

public sealed record AdminHistoryPageModel(HistoryCounts Counts, DateOnly? LastJobDay, HistorySettingsForm Form, IReadOnlyList<string> Errors, string? Done);

/// <summary>Owner-only: how much history the site holds, and every history setting.</summary>
[Route("admin/history")]
[Authorize(Policy = AdminAuth.OwnerPolicy)]
public sealed class AdminHistoryController(HistoryStore history, ISiteSettingsService settings) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(string? done, CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        return View(await PageAsync(HistorySettingsForm.From(s), [], done == "saved" ? done : null, ct));
    }

    private async Task<AdminHistoryPageModel> PageAsync(HistorySettingsForm form, IReadOnlyList<string> errors, string? done, CancellationToken ct) =>
        new(await history.CountsAsync(ct), await history.LastJobDayAsync(ct), form, errors, done);

    [HttpPost("settings")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Save([FromForm] HistorySettingsForm form, CancellationToken ct)
    {
        var errors = HistorySettingsForm
            .Ranges.Where(r => form.Value(r.Key) is not { } v || v < r.Value.Min || v > r.Value.Max)
            .Select(r => r.Key)
            .ToList();
        if (errors.Count > 0)
            return View("Index", await PageAsync(form, errors, null, ct));

        var current = await settings.GetAsync(ct);
        await settings.SaveAsync(
            current with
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
            },
            ct
        );
        return Redirect("/admin/history?done=saved");
    }
}

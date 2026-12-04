using Kingshot_Utils.Features.History;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.AdminData;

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

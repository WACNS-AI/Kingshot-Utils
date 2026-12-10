using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Alliances;

/// <summary>
/// Alliance page and compare settings (S2-2, S4-e). The roster tool, the pulse strip, the tabs and the exports hold no number of their own:
/// every limit below is read from the catalog, so the owner changes it in the admin.
/// </summary>
public static class AllianceSettings
{
    public const string Group = "alliance";

    public static readonly SettingKey<IReadOnlyList<int>> TcBucketBounds = new("alliance.tc_bucket_bounds");
    public static readonly SettingKey<int> PowerBandCount = new("alliance.power_band_count");

    public static readonly SettingKey<bool> PulseEnabled = new("alliance.pulse.enabled");
    public static readonly SettingKey<int> PulseWindowDays = new("alliance.pulse.window_days");
    public static readonly SettingKey<int> PulseMoversShown = new("alliance.pulse.movers_shown");
    public static readonly SettingKey<decimal> PulseStallPercent = new("alliance.pulse.stall_percent");
    public static readonly SettingKey<int> PulseMinDays = new("alliance.pulse.min_days");

    public static readonly SettingKey<int> RosterPageSize = new("alliance.roster_page_size");
    public static readonly SettingKey<int> JoinedBadgeDays = new("alliance.joined_badge_days");
    public static readonly SettingKey<int> TopNPower = new("alliance.top_n_power");
    public static readonly SettingKey<int> FilterTextMax = new("alliance.filter_text_max");
    public static readonly SettingKey<int> RosterTcLevelMax = new("alliance.roster_tc_level_max");
    public static readonly SettingKey<int> RosterTierMax = new("alliance.roster_tier_max");
    public static readonly SettingKey<int> SummaryTopMembers = new("alliance.summary_top_members");
    public static readonly SettingKey<int> ComparePickMax = new("alliance.compare_pick_max");
    public static readonly SettingKey<int> ChangesRows = new("alliance.changes_rows");

    [SettingDefinitions]
    public static IEnumerable<SettingDef> Definitions { get; } =
    [
        SweepDefs.IntList(TcBucketBounds.Key, [20, 24, 29], Group, 1, 60, SweepDefs.Ascending(1, 6)),
        SweepDefs.Int(PowerBandCount.Key, 10, Group, 4, 20),
        SweepDefs.Bool(PulseEnabled.Key, true, Group),
        SweepDefs.Int(PulseWindowDays.Key, 7, Group, 1, 90, "days"),
        SweepDefs.Int(PulseMoversShown.Key, 3, Group, 1, 10),
        new(
            PulseStallPercent.Key,
            SettingType.Decimal,
            0.5m,
            Group,
            "Settings.Def.alliance.pulse.stall_percent.Label",
            "Settings.Def.alliance.pulse.stall_percent.Help",
            Min: 0.01,
            Max: 20,
            Unit: "%"
        ),
        SweepDefs.Int(PulseMinDays.Key, 3, Group, 1, 30, "days"),
        SweepDefs.Int(RosterPageSize.Key, 50, Group, 10, 200, "rows"),
        SweepDefs.Int(JoinedBadgeDays.Key, 7, Group, 1, 60, "days"),
        SweepDefs.Int(TopNPower.Key, 20, Group, 5, 100),
        SweepDefs.Int(FilterTextMax.Key, 40, Group, 10, 100, "characters"),
        SweepDefs.Int(RosterTcLevelMax.Key, 40, Group, 1, 99),
        SweepDefs.Int(RosterTierMax.Key, 11, Group, 1, 30),
        SweepDefs.Int(SummaryTopMembers.Key, 5, Group, 1, 20),
        SweepDefs.Int(ComparePickMax.Key, 6, Group, 2, 12),
        SweepDefs.Int(ChangesRows.Key, 20, Group, 5, 100, "rows"),
    ];
}

/// <summary>The alliance settings the roster tool and the pulse strip need, read once from the in-memory snapshot.</summary>
public sealed record AllianceOptions(
    bool PulseEnabled,
    int PulseWindowDays,
    int PulseMoversShown,
    decimal PulseStallPercent,
    int PulseMinDays,
    int RosterPageSize,
    int JoinedBadgeDays,
    int TopNPower,
    int FilterTextMax,
    int TcLevelMax,
    int TierMax,
    int SummaryTopMembers,
    int ComparePickMax,
    int ChangesRows,
    IReadOnlyList<int> TcBucketBounds,
    int PowerBandCount
)
{
    public static AllianceOptions From(ISettings? s) =>
        new(
            s.ValueOf(AllianceSettings.PulseEnabled),
            s.ValueOf(AllianceSettings.PulseWindowDays),
            s.ValueOf(AllianceSettings.PulseMoversShown),
            s.ValueOf(AllianceSettings.PulseStallPercent),
            s.ValueOf(AllianceSettings.PulseMinDays),
            s.ValueOf(AllianceSettings.RosterPageSize),
            s.ValueOf(AllianceSettings.JoinedBadgeDays),
            s.ValueOf(AllianceSettings.TopNPower),
            s.ValueOf(AllianceSettings.FilterTextMax),
            s.ValueOf(AllianceSettings.RosterTcLevelMax),
            s.ValueOf(AllianceSettings.RosterTierMax),
            s.ValueOf(AllianceSettings.SummaryTopMembers),
            s.ValueOf(AllianceSettings.ComparePickMax),
            s.ValueOf(AllianceSettings.ChangesRows),
            s.ValueOf(AllianceSettings.TcBucketBounds),
            s.ValueOf(AllianceSettings.PowerBandCount)
        );
}

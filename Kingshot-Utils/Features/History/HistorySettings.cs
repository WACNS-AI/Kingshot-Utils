using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.History;

/// <summary>History view settings that were constants in <see cref="HistoryService"/> (S2-2).</summary>
public static class HistorySettings
{
    public const string Group = "history";

    public static readonly SettingKey<int> TrendDays = new("history.trend_days");
    public static readonly SettingKey<int> RosterDays = new("history.roster_days");
    public static readonly SettingKey<int> RankingSize = new("history.ranking_size");
    public static readonly SettingKey<IReadOnlyList<int>> WindowsDays = new("history.windows_days");

    [SettingDefinitions]
    public static IEnumerable<SettingDef> Definitions { get; } =
    [
        SweepDefs.Int(TrendDays.Key, 90, Group, 7, 730, "days"),
        SweepDefs.Int(RosterDays.Key, 30, Group, 7, 365, "days"),
        SweepDefs.Int(RankingSize.Key, 5, Group, 1, 25),
        SweepDefs.IntList(WindowsDays.Key, [7, 30], Group, 1, 365, SweepDefs.Ascending(1, 3)),
    ];
}

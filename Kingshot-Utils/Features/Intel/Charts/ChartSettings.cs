using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Intel.Charts;

/// <summary>The chart component's settings (spec S4 §8.1), one catalog group "chart". The component holds no number of its own.</summary>
public static class ChartSettings
{
    public const string Group = "chart";

    public static readonly SettingKey<IReadOnlyList<int>> RangesDays = new("chart.ranges_days");
    public static readonly SettingKey<int> DefaultRangeDays = new("chart.default_range_days");
    public static readonly SettingKey<int> MaxPoints = new("chart.max_points");
    public static readonly SettingKey<bool> ShowMarkers = new("chart.show_markers");

    [SettingDefinitions]
    public static IEnumerable<SettingDef> Definitions { get; } =
    [
        new("chart.ranges_days", SettingType.IntList, new[] { 7, 30, 90, 365 }, Group, "Chart.Setting.RangesDays", "Chart.Setting.RangesDaysHelp", Min: 2, Max: 3650, Unit: "days"),
        new("chart.default_range_days", SettingType.Int, 90, Group, "Chart.Setting.DefaultRangeDays", "Chart.Setting.DefaultRangeDaysHelp", Min: 2, Max: 3650, Unit: "days"),
        new("chart.max_points", SettingType.Int, 120, Group, "Chart.Setting.MaxPoints", "Chart.Setting.MaxPointsHelp", Min: 30, Max: 400, Unit: "points"),
        new("chart.show_markers", SettingType.Bool, true, Group, "Chart.Setting.ShowMarkers", "Chart.Setting.ShowMarkersHelp"),
    ];

    /// <summary>The settings a chart reads, from the in-memory snapshot.</summary>
    public static ChartOptions Options(ISettings s, int minPoints, int gapNoteDays) =>
        new(s.Current(MaxPoints), minPoints, gapNoteDays, false);
}

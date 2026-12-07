using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Insights;

/// <summary>
/// The insight engine's settings (spec S2 §8.1), one catalog group "insights". Every number in the formulas of §5 is one of these;
/// nothing in <see cref="InsightMath"/> or the engine carries a threshold of its own. Generated once from the spec table, then maintained by hand.
/// </summary>
public static class InsightSettings
{
    public const string Group = "insights";

    public static readonly SettingKey<bool> Enabled = new("insights.enabled");
    public static readonly SettingKey<int> MinPoints = new("insights.min_points");
    public static readonly SettingKey<int> MinSpanDays = new("insights.min_span_days");
    public static readonly SettingKey<int> TrendWindowDays = new("insights.trend_window_days");
    public static readonly SettingKey<decimal> TrendPlayerSurge = new("insights.trend.player.surge");
    public static readonly SettingKey<decimal> TrendPlayerGrow = new("insights.trend.player.grow");
    public static readonly SettingKey<decimal> TrendPlayerDrop = new("insights.trend.player.drop");
    public static readonly SettingKey<decimal> TrendAllianceSurge = new("insights.trend.alliance.surge");
    public static readonly SettingKey<decimal> TrendAllianceGrow = new("insights.trend.alliance.grow");
    public static readonly SettingKey<decimal> TrendAllianceDrop = new("insights.trend.alliance.drop");
    public static readonly SettingKey<decimal> TrendKingdomSurge = new("insights.trend.kingdom.surge");
    public static readonly SettingKey<decimal> TrendKingdomGrow = new("insights.trend.kingdom.grow");
    public static readonly SettingKey<decimal> TrendKingdomDrop = new("insights.trend.kingdom.drop");
    public static readonly SettingKey<int> PercentileSampleDays = new("insights.percentile_sample_days");
    public static readonly SettingKey<decimal> RelativeMarginPoints = new("insights.relative_margin_points");
    public static readonly SettingKey<int> MedianMinSamples = new("insights.median_min_samples");
    public static readonly SettingKey<decimal> PercentileMinCoverage = new("insights.percentile_min_coverage");
    public static readonly SettingKey<int> PercentileMaxAgeDays = new("insights.percentile_max_age_days");
    public static readonly SettingKey<int> PercentileTopCutoff = new("insights.percentile_top_cutoff");
    public static readonly SettingKey<int> NeighbourCount = new("insights.neighbour_count");
    public static readonly SettingKey<int> ProjectionWindowDays = new("insights.projection_window_days");
    public static readonly SettingKey<int> ProjectionMaxDays = new("insights.projection_max_days");
    public static readonly SettingKey<decimal> AnomalyDropPercent = new("insights.anomaly_drop_percent");
    public static readonly SettingKey<decimal> AnomalyJumpPercent = new("insights.anomaly_jump_percent");
    public static readonly SettingKey<int> AnomalyMinPower = new("insights.anomaly_min_power");
    public static readonly SettingKey<int> AnomalyMinPowerJump = new("insights.anomaly_min_power_jump");
    public static readonly SettingKey<decimal> AnomalyMinZ = new("insights.anomaly_min_z");
    public static readonly SettingKey<int> AnomalyMaxGapDays = new("insights.anomaly_max_gap_days");
    public static readonly SettingKey<int> AnomalyShowDays = new("insights.anomaly_show_days");
    public static readonly SettingKey<decimal> AnomalyAlliancePercent = new("insights.anomaly_alliance_percent");
    public static readonly SettingKey<int> MaxVerdicts = new("insights.max_verdicts");
    public static readonly SettingKey<int> CacheMinutes = new("insights.cache_minutes");
    public static readonly SettingKey<int> BaselineHourUtc = new("insights.baseline_hour_utc");
    public static readonly SettingKey<int> BaselineKeepDays = new("insights.baseline_keep_days");
    public static readonly SettingKey<int> KvkMinElapsedPercent = new("insights.kvk_min_elapsed_percent");
    public static readonly SettingKey<decimal> EvenFightPercent = new("insights.even_fight_percent");

    [SettingDefinitions]
    public static IEnumerable<SettingDef> Definitions { get; } =
    [
        new("insights.enabled", SettingType.Bool, true, Group, "Insight.Setting.Enabled", "Insight.Setting.EnabledHelp"),
        new("insights.min_points", SettingType.Int, 4, Group, "Insight.Setting.MinPoints", "Insight.Setting.MinPointsHelp", Min: 2, Max: 30),
        new("insights.min_span_days", SettingType.Int, 7, Group, "Insight.Setting.MinSpanDays", "Insight.Setting.MinSpanDaysHelp", Min: 2, Max: 60, Unit: "days"),
        new("insights.trend_window_days", SettingType.Int, 14, Group, "Insight.Setting.TrendWindowDays", "Insight.Setting.TrendWindowDaysHelp", Min: 7, Max: 60, Unit: "days"),
        new("insights.trend.player.surge", SettingType.Decimal, 4.0m, Group, "Insight.Setting.TrendPlayerSurge", "Insight.Setting.TrendPlayerSurgeHelp", Min: -50, Max: 50, Unit: "% a week"),
        new("insights.trend.player.grow", SettingType.Decimal, 1.0m, Group, "Insight.Setting.TrendPlayerGrow", "Insight.Setting.TrendPlayerGrowHelp", Min: -50, Max: 50, Unit: "% a week"),
        new("insights.trend.player.drop", SettingType.Decimal, -2.0m, Group, "Insight.Setting.TrendPlayerDrop", "Insight.Setting.TrendPlayerDropHelp", Min: -50, Max: 50, Unit: "% a week"),
        new("insights.trend.alliance.surge", SettingType.Decimal, 2.5m, Group, "Insight.Setting.TrendAllianceSurge", "Insight.Setting.TrendAllianceSurgeHelp", Min: -50, Max: 50, Unit: "% a week"),
        new("insights.trend.alliance.grow", SettingType.Decimal, 0.5m, Group, "Insight.Setting.TrendAllianceGrow", "Insight.Setting.TrendAllianceGrowHelp", Min: -50, Max: 50, Unit: "% a week"),
        new("insights.trend.alliance.drop", SettingType.Decimal, -1.5m, Group, "Insight.Setting.TrendAllianceDrop", "Insight.Setting.TrendAllianceDropHelp", Min: -50, Max: 50, Unit: "% a week"),
        new("insights.trend.kingdom.surge", SettingType.Decimal, 1.5m, Group, "Insight.Setting.TrendKingdomSurge", "Insight.Setting.TrendKingdomSurgeHelp", Min: -50, Max: 50, Unit: "% a week"),
        new("insights.trend.kingdom.grow", SettingType.Decimal, 0.3m, Group, "Insight.Setting.TrendKingdomGrow", "Insight.Setting.TrendKingdomGrowHelp", Min: -50, Max: 50, Unit: "% a week"),
        new("insights.trend.kingdom.drop", SettingType.Decimal, -1.0m, Group, "Insight.Setting.TrendKingdomDrop", "Insight.Setting.TrendKingdomDropHelp", Min: -50, Max: 50, Unit: "% a week"),
        new("insights.percentile_sample_days", SettingType.Int, 7, Group, "Insight.Setting.PercentileSampleDays", "Insight.Setting.PercentileSampleDaysHelp", Min: 1, Max: 30, Unit: "days"),
        new("insights.relative_margin_points", SettingType.Decimal, 0.5m, Group, "Insight.Setting.RelativeMarginPoints", "Insight.Setting.RelativeMarginPointsHelp", Min: 0, Max: 10, Unit: "points"),
        new("insights.median_min_samples", SettingType.Int, 5, Group, "Insight.Setting.MedianMinSamples", "Insight.Setting.MedianMinSamplesHelp", Min: 2, Max: 100),
        new("insights.percentile_min_coverage", SettingType.Decimal, 0.6m, Group, "Insight.Setting.PercentileMinCoverage", "Insight.Setting.PercentileMinCoverageHelp", Min: 0.1, Max: 1, Unit: "share"),
        new("insights.percentile_max_age_days", SettingType.Int, 3, Group, "Insight.Setting.PercentileMaxAgeDays", "Insight.Setting.PercentileMaxAgeDaysHelp", Min: 1, Max: 30, Unit: "days"),
        new("insights.percentile_top_cutoff", SettingType.Int, 50, Group, "Insight.Setting.PercentileTopCutoff", "Insight.Setting.PercentileTopCutoffHelp", Min: 1, Max: 100, Unit: "%"),
        new("insights.neighbour_count", SettingType.Int, 2, Group, "Insight.Setting.NeighbourCount", "Insight.Setting.NeighbourCountHelp", Min: 0, Max: 5),
        new("insights.projection_window_days", SettingType.Int, 14, Group, "Insight.Setting.ProjectionWindowDays", "Insight.Setting.ProjectionWindowDaysHelp", Min: 7, Max: 60, Unit: "days"),
        new("insights.projection_max_days", SettingType.Int, 60, Group, "Insight.Setting.ProjectionMaxDays", "Insight.Setting.ProjectionMaxDaysHelp", Min: 3, Max: 365, Unit: "days"),
        new("insights.anomaly_drop_percent", SettingType.Decimal, 10m, Group, "Insight.Setting.AnomalyDropPercent", "Insight.Setting.AnomalyDropPercentHelp", Min: 1, Max: 90, Unit: "%"),
        new("insights.anomaly_jump_percent", SettingType.Decimal, 15m, Group, "Insight.Setting.AnomalyJumpPercent", "Insight.Setting.AnomalyJumpPercentHelp", Min: 1, Max: 500, Unit: "%"),
        new("insights.anomaly_min_power", SettingType.Int, 500000, Group, "Insight.Setting.AnomalyMinPower", "Insight.Setting.AnomalyMinPowerHelp", Min: 0, Max: 1000000000, Unit: "power"),
        new("insights.anomaly_min_power_jump", SettingType.Int, 1000000, Group, "Insight.Setting.AnomalyMinPowerJump", "Insight.Setting.AnomalyMinPowerJumpHelp", Min: 0, Max: 1000000000, Unit: "power"),
        new("insights.anomaly_min_z", SettingType.Decimal, 3m, Group, "Insight.Setting.AnomalyMinZ", "Insight.Setting.AnomalyMinZHelp", Min: 0, Max: 20),
        new("insights.anomaly_max_gap_days", SettingType.Int, 3, Group, "Insight.Setting.AnomalyMaxGapDays", "Insight.Setting.AnomalyMaxGapDaysHelp", Min: 1, Max: 14, Unit: "days"),
        new("insights.anomaly_show_days", SettingType.Int, 14, Group, "Insight.Setting.AnomalyShowDays", "Insight.Setting.AnomalyShowDaysHelp", Min: 1, Max: 60, Unit: "days"),
        new("insights.anomaly_alliance_percent", SettingType.Decimal, 8m, Group, "Insight.Setting.AnomalyAlliancePercent", "Insight.Setting.AnomalyAlliancePercentHelp", Min: 1, Max: 90, Unit: "%"),
        new("insights.max_verdicts", SettingType.Int, 3, Group, "Insight.Setting.MaxVerdicts", "Insight.Setting.MaxVerdictsHelp", Min: 1, Max: 6),
        new("insights.cache_minutes", SettingType.Int, 10, Group, "Insight.Setting.CacheMinutes", "Insight.Setting.CacheMinutesHelp", Min: 0, Max: 120, Unit: "minutes"),
        new("insights.baseline_hour_utc", SettingType.Int, 3, Group, "Insight.Setting.BaselineHourUtc", "Insight.Setting.BaselineHourUtcHelp", Min: 0, Max: 23, Unit: "hour (UTC)"),
        new("insights.baseline_keep_days", SettingType.Int, 120, Group, "Insight.Setting.BaselineKeepDays", "Insight.Setting.BaselineKeepDaysHelp", Min: 14, Max: 730, Unit: "days"),
        new("insights.kvk_min_elapsed_percent", SettingType.Int, 15, Group, "Insight.Setting.KvkMinElapsedPercent", "Insight.Setting.KvkMinElapsedPercentHelp", Min: 1, Max: 90, Unit: "%"),
        new("insights.even_fight_percent", SettingType.Decimal, 5m, Group, "Insight.Setting.EvenFightPercent", "Insight.Setting.EvenFightPercentHelp", Min: 0, Max: 50, Unit: "%"),
    ];
}

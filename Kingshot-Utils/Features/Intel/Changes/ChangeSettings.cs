using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Intel.Changes;

/// <summary>
/// The change feed's settings (spec S4 §8.2), one catalog group "changes". Every threshold the detector applies is one of these; the detector
/// itself holds no number. The power-move anomaly floors come from the insight settings (<c>insights.anomaly_*</c>).
/// </summary>
public static class ChangeSettings
{
    public const string Group = "changes";

    public static readonly SettingKey<bool> Enabled = new("changes.enabled");
    public static readonly SettingKey<int> JobMinutes = new("changes.job_minutes");
    public static readonly SettingKey<int> BatchRows = new("changes.batch_rows");
    public static readonly SettingKey<int> MaxGapDays = new("changes.max_gap_days");
    public static readonly SettingKey<decimal> PowerPct = new("changes.power_pct");
    public static readonly SettingKey<int> PowerMin = new("changes.power_min");
    public static readonly SettingKey<decimal> KillsPct = new("changes.kills_pct");
    public static readonly SettingKey<int> KillsMin = new("changes.kills_min");
    public static readonly SettingKey<decimal> AlliancePowerPct = new("changes.alliance_power_pct");
    public static readonly SettingKey<int> AlliancePowerMin = new("changes.alliance_power_min");
    public static readonly SettingKey<int> AllianceWindowDays = new("changes.alliance_window_days");
    public static readonly SettingKey<int> KeepDays = new("changes.keep_days");
    public static readonly SettingKey<int> OverlapMinutes = new("changes.overlap_minutes");
    public static readonly SettingKey<int> MaxChunksPerTick = new("changes.max_chunks_per_tick");

    [SettingDefinitions]
    public static IEnumerable<SettingDef> Definitions { get; } =
    [
        new("changes.enabled", SettingType.Bool, true, Group, "Change.Setting.Enabled", "Change.Setting.EnabledHelp"),
        new("changes.job_minutes", SettingType.Int, 30, Group, "Change.Setting.JobMinutes", "Change.Setting.JobMinutesHelp", Min: 5, Max: 1440, Unit: "minutes"),
        new("changes.batch_rows", SettingType.Int, 2000, Group, "Change.Setting.BatchRows", "Change.Setting.BatchRowsHelp", Min: 200, Max: 20000, Unit: "rows"),
        new("changes.max_gap_days", SettingType.Int, 7, Group, "Change.Setting.MaxGapDays", "Change.Setting.MaxGapDaysHelp", Min: 1, Max: 30, Unit: "days"),
        new("changes.power_pct", SettingType.Decimal, 5m, Group, "Change.Setting.PowerPct", "Change.Setting.PowerPctHelp", Min: 0.5, Max: 90, Unit: "%"),
        new("changes.power_min", SettingType.Int, 300000, Group, "Change.Setting.PowerMin", "Change.Setting.PowerMinHelp", Min: 0, Max: 1000000000, Unit: "power"),
        new("changes.kills_pct", SettingType.Decimal, 10m, Group, "Change.Setting.KillsPct", "Change.Setting.KillsPctHelp", Min: 0.5, Max: 500, Unit: "%"),
        new("changes.kills_min", SettingType.Int, 100000, Group, "Change.Setting.KillsMin", "Change.Setting.KillsMinHelp", Min: 0, Max: 1000000000, Unit: "kills"),
        new("changes.alliance_power_pct", SettingType.Decimal, 3m, Group, "Change.Setting.AlliancePowerPct", "Change.Setting.AlliancePowerPctHelp", Min: 0.5, Max: 90, Unit: "%"),
        new("changes.alliance_power_min", SettingType.Int, 5000000, Group, "Change.Setting.AlliancePowerMin", "Change.Setting.AlliancePowerMinHelp", Min: 0, Max: 2000000000, Unit: "power"),
        new("changes.alliance_window_days", SettingType.Int, 30, Group, "Change.Setting.AllianceWindowDays", "Change.Setting.AllianceWindowDaysHelp", Min: 7, Max: 365, Unit: "days"),
        new("changes.keep_days", SettingType.Int, 400, Group, "Change.Setting.KeepDays", "Change.Setting.KeepDaysHelp", Min: 30, Max: 1100, Unit: "days"),
        new("changes.overlap_minutes", SettingType.Int, 5, Group, "Change.Setting.OverlapMinutes", "Change.Setting.OverlapMinutesHelp", Min: 0, Max: 60, Unit: "minutes"),
        new("changes.max_chunks_per_tick", SettingType.Int, 50, Group, "Change.Setting.MaxChunksPerTick", "Change.Setting.MaxChunksPerTickHelp", Min: 1, Max: 500),
    ];
}

/// <summary>Every change-detection threshold read at once from the in-memory settings snapshot (never waits on the database).</summary>
public sealed record ChangeOptions(
    bool Enabled,
    int JobMinutes,
    int BatchRows,
    int MaxGapDays,
    decimal PowerPct,
    long PowerMin,
    decimal KillsPct,
    long KillsMin,
    decimal AlliancePowerPct,
    long AlliancePowerMin,
    int AllianceWindowDays,
    int KeepDays,
    int OverlapMinutes,
    int MaxChunksPerTick,
    Insights.AnomalyRules Anomaly
)
{
    public static ChangeOptions From(ISettings s) =>
        new(
            s.Current(ChangeSettings.Enabled),
            s.Current(ChangeSettings.JobMinutes),
            s.Current(ChangeSettings.BatchRows),
            s.Current(ChangeSettings.MaxGapDays),
            s.Current(ChangeSettings.PowerPct),
            s.Current(ChangeSettings.PowerMin),
            s.Current(ChangeSettings.KillsPct),
            s.Current(ChangeSettings.KillsMin),
            s.Current(ChangeSettings.AlliancePowerPct),
            s.Current(ChangeSettings.AlliancePowerMin),
            s.Current(ChangeSettings.AllianceWindowDays),
            s.Current(ChangeSettings.KeepDays),
            s.Current(ChangeSettings.OverlapMinutes),
            s.Current(ChangeSettings.MaxChunksPerTick),
            new Insights.AnomalyRules(
                (double)s.Current(Insights.InsightSettings.AnomalyDropPercent),
                (double)s.Current(Insights.InsightSettings.AnomalyJumpPercent),
                s.Current(Insights.InsightSettings.AnomalyMinPower),
                s.Current(Insights.InsightSettings.AnomalyMinPowerJump),
                (double)s.Current(Insights.InsightSettings.AnomalyMinZ),
                s.Current(Insights.InsightSettings.AnomalyMaxGapDays)
            )
        );
}

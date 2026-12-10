using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Kvk;

/// <summary>KvK page settings that were constants in code (S2-2).</summary>
public static class KvkSettings
{
    public const string Group = "kvk";

    public static readonly SettingKey<int> LiveRefreshSeconds = new("kvk.live_refresh_seconds");
    public static readonly SettingKey<IReadOnlyList<string>> HeadToHeadMetrics = new("kvk.head_to_head_metrics");

    public static readonly SettingKey<bool> VerdictShowTheme = new("kvk.verdict.show_theme");
    public static readonly SettingKey<bool> VerdictShowPace = new("kvk.verdict.show_pace");
    public static readonly SettingKey<int> VerdictStaleMinutes = new("kvk.verdict.stale_minutes");

    public static readonly SettingKey<bool> WarRoomEnabled = new("kvk.warroom.enabled");
    public static readonly SettingKey<bool> WarRoomChromeGlow = new("kvk.warroom.chrome_glow");
    public static readonly SettingKey<bool> WarRoomPageMood = new("kvk.warroom.page_mood");

    [SettingDefinitions]
    public static IEnumerable<SettingDef> Definitions { get; } =
    [
        SweepDefs.Int(LiveRefreshSeconds.Key, 300, Group, 30, 3600, "s"),
        SweepDefs.TextList(
            HeadToHeadMetrics.Key,
            ["active_players", "gov_power", "kills", "troop_power", "migrant_score", "mystic_trial"],
            Group,
            1,
            12,
            SweepDefs.OneOf(HeadToHead.MetricKeys)
        ),
        SweepDefs.Bool(VerdictShowTheme.Key, true, Group),
        SweepDefs.Bool(VerdictShowPace.Key, true, Group),
        SweepDefs.Int(VerdictStaleMinutes.Key, 30, Group, 5, 1440, "min"),
        SweepDefs.Bool(WarRoomEnabled.Key, true, Group),
        SweepDefs.Bool(WarRoomChromeGlow.Key, true, Group),
        SweepDefs.Bool(WarRoomPageMood.Key, true, Group),
    ];
}

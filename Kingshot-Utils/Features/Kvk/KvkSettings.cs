using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Kvk;

/// <summary>KvK page settings that were constants in code (S2-2).</summary>
public static class KvkSettings
{
    public const string Group = "kvk";

    public static readonly SettingKey<int> LiveRefreshSeconds = new("kvk.live_refresh_seconds");
    public static readonly SettingKey<IReadOnlyList<string>> HeadToHeadMetrics = new("kvk.head_to_head_metrics");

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
    ];
}

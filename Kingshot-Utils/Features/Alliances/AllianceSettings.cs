using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Alliances;

/// <summary>Alliance compare settings that were constants in code (S2-2).</summary>
public static class AllianceSettings
{
    public const string Group = "alliance";

    public static readonly SettingKey<IReadOnlyList<int>> TcBucketBounds = new("alliance.tc_bucket_bounds");
    public static readonly SettingKey<int> PowerBandCount = new("alliance.power_band_count");

    [SettingDefinitions]
    public static IEnumerable<SettingDef> Definitions { get; } =
    [
        SweepDefs.IntList(TcBucketBounds.Key, [20, 24, 29], Group, 1, 60, SweepDefs.Ascending(1, 6)),
        SweepDefs.Int(PowerBandCount.Key, 10, Group, 4, 20),
    ];
}

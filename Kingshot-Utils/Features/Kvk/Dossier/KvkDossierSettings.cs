using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Kvk.Dossier;

/// <summary>
/// The opponent dossier's rules and limits (spec S5 section 8, "Opponent dossier"). Every number the page and the who-to-hit list use is one of
/// these keys, so the owner changes them at All settings, group KvK; nothing is fixed in code. The refresh button and the background refresh of
/// the opponent (S5-d) add their own keys with their PR.
/// </summary>
public static class KvkDossierSettings
{
    public const string Group = KvkSettings.Group;

    public static readonly SettingKey<int> AlliancesShown = new("kvk.dossier.alliances_shown");
    public static readonly SettingKey<int> PlayersShown = new("kvk.dossier.players_shown");
    public static readonly SettingKey<int> GrowthDays = new("kvk.dossier.growth_days");
    public static readonly SettingKey<decimal> GrowthSimilarPoints = new("kvk.dossier.growth_similar_points");
    public static readonly SettingKey<int> GrowthMinDays = new("kvk.dossier.growth_min_days");
    public static readonly SettingKey<IReadOnlyList<int>> ConcentrationTops = new("kvk.dossier.concentration_tops");
    public static readonly SettingKey<int> SpreadAlliances = new("kvk.dossier.spread_alliances");
    public static readonly SettingKey<int> TcLevelsShown = new("kvk.dossier.tc_levels_shown");
    public static readonly SettingKey<int> TargetPool = new("kvk.dossier.target_pool");
    public static readonly SettingKey<decimal> TargetMinPower = new("kvk.dossier.target_min_power");
    public static readonly SettingKey<int> TargetMaxAgeMinutes = new("kvk.dossier.target_max_age_minutes");
    public static readonly SettingKey<int> TargetsShown = new("kvk.dossier.targets_shown");
    public static readonly SettingKey<bool> ShowBurning = new("kvk.dossier.show_burning");

    [SettingDefinitions]
    public static IEnumerable<SettingDef> Definitions { get; } =
    [
        SweepDefs.Int(AlliancesShown.Key, 5, Group, 1, 20),
        SweepDefs.Int(PlayersShown.Key, 20, Group, 5, 100),
        SweepDefs.Int(GrowthDays.Key, 30, Group, 7, 90, "days"),
        new(
            GrowthSimilarPoints.Key,
            SettingType.Decimal,
            1.0m,
            Group,
            $"Settings.Def.{GrowthSimilarPoints.Key}.Label",
            $"Settings.Def.{GrowthSimilarPoints.Key}.Help",
            Min: 0,
            Max: 10,
            Unit: "points"
        ),
        SweepDefs.Int(GrowthMinDays.Key, 7, Group, 2, 30, "days"),
        SweepDefs.IntList(ConcentrationTops.Key, [10, 50], Group, 1, 100, SweepDefs.Ascending(1, 4)),
        SweepDefs.Int(SpreadAlliances.Key, 3, Group, 1, 10),
        SweepDefs.Int(TcLevelsShown.Key, 6, Group, 3, 12),
        SweepDefs.Int(TargetPool.Key, 100, Group, 20, 100),
        new(
            TargetMinPower.Key,
            SettingType.Decimal,
            0m,
            Group,
            $"Settings.Def.{TargetMinPower.Key}.Label",
            $"Settings.Def.{TargetMinPower.Key}.Help",
            Min: 0,
            Max: 1_000_000_000_000,
            Unit: "power"
        ),
        SweepDefs.Int(TargetMaxAgeMinutes.Key, 240, Group, 5, 2880, "min"),
        SweepDefs.Int(TargetsShown.Key, 15, Group, 5, 50),
        SweepDefs.Bool(ShowBurning.Key, true, Group),
    ];
}

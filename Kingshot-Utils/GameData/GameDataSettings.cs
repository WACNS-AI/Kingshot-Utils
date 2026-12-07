using Kingshot_Utils.Settings;

namespace Kingshot_Utils.GameData;

/// <summary>Settings of the game-data tables (group <c>gamedata</c>).</summary>
public static class GameDataSettings
{
    public const string Group = "gamedata";

    public static readonly SettingKey<int> StaleAfterDays = new("gamedata.stale_after_days");
    public static readonly SettingKey<int> KvkPrepDays = new("game.kvk_prep_days");
    public static readonly SettingKey<int> HistoryKeepDays = new("gamedata.history_keep_days");

    [SettingDefinitions]
    public static IReadOnlyList<SettingDef> Definitions { get; } =
    [
        new(StaleAfterDays.Key, SettingType.Int, 90, Group, "Settings.GameData.StaleAfterDays", "Settings.GameData.StaleAfterDays.Help", Min: 7, Max: 730, Unit: "days"),
        new(KvkPrepDays.Key, SettingType.Int, 5, Group, "Settings.GameData.KvkPrepDays", "Settings.GameData.KvkPrepDays.Help", Min: 1, Max: 14, Unit: "days"),
        new(HistoryKeepDays.Key, SettingType.Int, 730, Group, "Settings.GameData.HistoryKeepDays", "Settings.GameData.HistoryKeepDays.Help", Min: 30, Max: 3650, Unit: "days"),
    ];
}

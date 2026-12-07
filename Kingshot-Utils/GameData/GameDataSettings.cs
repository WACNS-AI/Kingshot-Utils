using Kingshot_Utils.Settings;

namespace Kingshot_Utils.GameData;

/// <summary>Settings of the game-data tables (group <c>gamedata</c>).</summary>
public static class GameDataSettings
{
    public const string Group = "gamedata";

    public static readonly SettingKey<int> StaleAfterDays = new("gamedata.stale_after_days");
    public static readonly SettingKey<int> KvkPrepDays = new("game.kvk_prep_days");
    public static readonly SettingKey<int> HistoryKeepDays = new("gamedata.history_keep_days");
    public static readonly SettingKey<int> ImportMaxRows = new("gamedata.import_max_rows");
    public static readonly SettingKey<int> ImportMaxKb = new("gamedata.import_max_kb");
    public static readonly SettingKey<int> GridPageRows = new("gamedata.grid_page_rows");
    public static readonly SettingKey<int> HistoryShown = new("gamedata.history_shown");

    [SettingDefinitions]
    public static IReadOnlyList<SettingDef> Definitions { get; } =
    [
        new(StaleAfterDays.Key, SettingType.Int, 90, Group, "Settings.GameData.StaleAfterDays", "Settings.GameData.StaleAfterDays.Help", Min: 7, Max: 730, Unit: "days"),
        new(KvkPrepDays.Key, SettingType.Int, 5, Group, "Settings.GameData.KvkPrepDays", "Settings.GameData.KvkPrepDays.Help", Min: 1, Max: 14, Unit: "days"),
        new(HistoryKeepDays.Key, SettingType.Int, 730, Group, "Settings.GameData.HistoryKeepDays", "Settings.GameData.HistoryKeepDays.Help", Min: 30, Max: 3650, Unit: "days"),
        new(ImportMaxRows.Key, SettingType.Int, 5000, Group, "Settings.GameData.ImportMaxRows", "Settings.GameData.ImportMaxRows.Help", Min: 10, Max: 50000),
        new(ImportMaxKb.Key, SettingType.Int, 1024, Group, "Settings.GameData.ImportMaxKb", "Settings.GameData.ImportMaxKb.Help", Min: 16, Max: 10240, Unit: "KB"),
        new(GridPageRows.Key, SettingType.Int, 50, Group, "Settings.GameData.GridPageRows", "Settings.GameData.GridPageRows.Help", Min: 10, Max: 100),
        new(HistoryShown.Key, SettingType.Int, 20, Group, "Settings.GameData.HistoryShown", "Settings.GameData.HistoryShown.Help", Min: 5, Max: 200),
    ];
}

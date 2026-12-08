using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Home;

/// <summary>Home settings that were constants in code (S2-2). The War Room keys are retired with the War Room (S9-c).</summary>
public static class HomeSettings
{
    public const string Group = "home";

    public static readonly SettingKey<int> AllianceMemberCap = new("home.alliance_member_cap");
    public static readonly SettingKey<int> UpcomingEventsShown = new("home.upcoming_events_shown");
    public static readonly SettingKey<IReadOnlyList<string>> WarRoomModeOrder = new("home.war_room.mode_order");
    public static readonly SettingKey<IReadOnlyList<string>> WarRoomTileOrder = new("home.war_room.tile_order");
    public static readonly SettingKey<int> WarRoomKvkSoonHours = new("home.war_room.kvk_soon_hours");

    /// <summary>The War Room modes, as the mode-order list names them.</summary>
    public static readonly IReadOnlyList<string> Modes = ["kvk", "event", "quiet"];

    /// <summary>The three countdown tiles, as the tile-order list names them.</summary>
    public static readonly IReadOnlyList<string> Tiles = ["reset", "next", "then"];

    [SettingDefinitions]
    public static IEnumerable<SettingDef> Definitions { get; } =
    [
        SweepDefs.Int(AllianceMemberCap.Key, 100, Group, 10, 500),
        SweepDefs.Int(UpcomingEventsShown.Key, 5, Group, 1, 20),
        SweepDefs.TextList(WarRoomModeOrder.Key, Modes, Group, 1, 3, SweepDefs.OneOf(Modes)),
        SweepDefs.TextList(
            WarRoomTileOrder.Key,
            Tiles,
            Group,
            3,
            3,
            v => SweepDefs.OneOf(Tiles)(v) ?? (((IReadOnlyList<string>)v).Count == Tiles.Count ? null : "Settings.Error.ListLength")
        ),
        SweepDefs.Int(WarRoomKvkSoonHours.Key, 0, Group, 0, 720, "h"),
    ];
}

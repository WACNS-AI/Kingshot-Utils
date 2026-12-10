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

    // S9-a: the Home frame (my player, first run, the signed-out briefing). The brief, alerts, pulse and push keys come with their own parts.
    public static readonly SettingKey<int> MeMaxVerdicts = new("home.me.max_verdicts");
    public static readonly SettingKey<bool> MeShowRing = new("home.me.show_ring");
    public static readonly SettingKey<bool> MeShowAdvisor = new("home.me.show_advisor");

    // S9-d: the alerts from my targets and the "since your last visit" marker.
    public static readonly SettingKey<int> AlertsMaxRows = new("home.alerts.max_rows");
    public static readonly SettingKey<int> AlertsWindowDays = new("home.alerts.window_days");
    public static readonly SettingKey<int> AlertsFetchCap = new("home.alerts.fetch_cap");
    public static readonly SettingKey<int> VisitGapMinutes = new("home.visit.gap_minutes");
    public static readonly SettingKey<bool> FirstRunEnabled = new("home.first_run.enabled");
    public static readonly SettingKey<int> FirstRunNameMatches = new("home.first_run.name_matches");
    public static readonly SettingKey<int> FirstRunExpectedLinksPerDay = new("home.first_run.expected_links_per_day");
    public static readonly SettingKey<bool> SignedOutEnabled = new("home.signed_out.enabled");
    public static readonly SettingKey<int> SignedOutMaxVerdicts = new("home.signed_out.max_verdicts");
    public static readonly SettingKey<int> SignedOutComingUpDays = new("home.signed_out.coming_up_days");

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
        SweepDefs.Int(MeMaxVerdicts.Key, 2, Group, 0, 3),
        SweepDefs.Bool(MeShowRing.Key, true, Group),
        SweepDefs.Bool(MeShowAdvisor.Key, true, Group),
        SweepDefs.Int(AlertsMaxRows.Key, 6, Group, 1, 20),
        SweepDefs.Int(AlertsWindowDays.Key, 7, Group, 1, 30, "days"),
        SweepDefs.Int(AlertsFetchCap.Key, 100, Group, 20, 500),
        SweepDefs.Int(VisitGapMinutes.Key, 30, Group, 5, 1440, "min"),
        SweepDefs.Bool(FirstRunEnabled.Key, true, Group),
        SweepDefs.Int(FirstRunNameMatches.Key, 5, Group, 1, 10),
        SweepDefs.Int(FirstRunExpectedLinksPerDay.Key, 15, Group, 0, 5000),
        SweepDefs.Bool(SignedOutEnabled.Key, true, Group),
        SweepDefs.Int(SignedOutMaxVerdicts.Key, 2, Group, 0, 3),
        SweepDefs.Int(SignedOutComingUpDays.Key, 14, Group, 1, 60, "days"),
    ];
}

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

    // S9-b: the briefing cards, their ranking and the hero greeting. Every number of the ranking is a setting (section 6.3 / 8.1).
    public static readonly SettingKey<bool> BriefEnabled = new("home.brief.enabled");
    public static readonly SettingKey<int> BriefMaxCards = new("home.brief.max_cards");
    public static readonly SettingKey<int> BriefMaxPerKind = new("home.brief.max_per_kind");
    public static readonly SettingKey<decimal> BriefMinScore = new("home.brief.min_score");
    public static readonly SettingKey<decimal> BriefLiveUrgency = new("home.brief.live_urgency");
    public static readonly SettingKey<decimal> BriefUrgencyBoost = new("home.brief.urgency_boost");
    public static readonly SettingKey<decimal> BriefPersonalMultiplier = new("home.brief.personal_multiplier");
    public static readonly SettingKey<IReadOnlyList<string>> BriefKindOrder = new("home.brief.kind_order");
    public static readonly SettingKey<int> BriefPillNextHours = new("home.brief.pill_next_hours");
    public static readonly SettingKey<bool> GreetingEnabled = new("home.greeting.enabled");
    public static readonly SettingKey<int> GreetingMorningFrom = new("home.greeting.morning_from");
    public static readonly SettingKey<int> GreetingAfternoonFrom = new("home.greeting.afternoon_from");
    public static readonly SettingKey<int> GreetingEveningFrom = new("home.greeting.evening_from");

    /// <summary>Weight of each kind of card (0 turns the kind off). The verify card has no deadline, so it has no horizon key.</summary>
    public static readonly IReadOnlyDictionary<BriefKind, SettingKey<decimal>> BriefWeight = Enum.GetValues<BriefKind>()
        .ToDictionary(k => k, k => new SettingKey<decimal>("home.brief.weight." + Name(k)));

    public static readonly IReadOnlyDictionary<BriefKind, SettingKey<int>> BriefHorizon = Enum.GetValues<BriefKind>()
        .Where(k => k != BriefKind.Verify)
        .ToDictionary(k => k, k => new SettingKey<int>("home.brief.horizon_hours." + Name(k)));

    /// <summary>The lower-case name a kind has in setting keys and in the kind-order list.</summary>
    public static string Name(BriefKind kind) => kind.ToString().ToLowerInvariant();

    /// <summary>The kinds as the kind-order list names them.</summary>
    public static readonly IReadOnlyList<string> BriefKinds = Enum.GetValues<BriefKind>().Select(Name).ToList();

    private static SettingDef Dec(string key, decimal value, double min, double max, string? unit = null) =>
        new(key, SettingType.Decimal, value, Group, $"Settings.Def.{key}.Label", $"Settings.Def.{key}.Help", Min: min, Max: max, Unit: unit);

    private static readonly IReadOnlyDictionary<BriefKind, (decimal Weight, int Horizon, int HorizonMax)> BriefDefaults = new Dictionary<BriefKind, (decimal, int, int)>
    {
        [BriefKind.Kvk] = (90, 24, 168),
        [BriefKind.Lineup] = (80, 24, 168),
        [BriefKind.Codes] = (70, 72, 336),
        [BriefKind.Signup] = (60, 48, 336),
        [BriefKind.Event] = (50, 6, 72),
        [BriefKind.Target] = (35, 24, 168),
        [BriefKind.Verify] = (25, 0, 0),
    };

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
        SweepDefs.Bool(BriefEnabled.Key, true, Group),
        SweepDefs.Int(BriefMaxCards.Key, 4, Group, 1, 8),
        SweepDefs.Int(BriefMaxPerKind.Key, 2, Group, 1, 4),
        Dec(BriefMinScore.Key, 20, 0, 500),
        Dec(BriefLiveUrgency.Key, 2.5m, 1, 5),
        Dec(BriefUrgencyBoost.Key, 1.0m, 0, 3),
        Dec(BriefPersonalMultiplier.Key, 1.25m, 1, 3),
        SweepDefs.TextList(BriefKindOrder.Key, BriefKinds, Group, 1, 7, SweepDefs.OneOf(BriefKinds)),
        .. Enum.GetValues<BriefKind>().Select(k => Dec(BriefWeight[k].Key, BriefDefaults[k].Weight, 0, 100)),
        .. Enum.GetValues<BriefKind>()
            .Where(k => k != BriefKind.Verify)
            .Select(k => SweepDefs.Int(BriefHorizon[k].Key, BriefDefaults[k].Horizon, Group, 1, BriefDefaults[k].HorizonMax, "h")),
        SweepDefs.Int(BriefPillNextHours.Key, 12, Group, 0, 72, "h"),
        SweepDefs.Bool(GreetingEnabled.Key, true, Group),
        SweepDefs.Int(GreetingMorningFrom.Key, 5, Group, 0, 23, "h"),
        SweepDefs.Int(GreetingAfternoonFrom.Key, 12, Group, 0, 23, "h"),
        SweepDefs.Int(GreetingEveningFrom.Key, 18, Group, 0, 23, "h"),
    ];
}

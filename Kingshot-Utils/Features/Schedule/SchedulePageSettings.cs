using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Schedule;

/// <summary>
/// The catalog settings of the schedule page (S7-a, group <c>schedule</c>, edited with the other schedule settings in admin): which view opens,
/// what "Today" covers, every count and time limit of the lists, and the rules of the "Load it now" button. None of it is hardcoded.
/// </summary>
public static class SchedulePageSettings
{
    public const string Group = "schedule";

    public static readonly SettingKey<string> DefaultView = new("schedule.page.default_view");
    public static readonly SettingKey<string> TodayMode = new("schedule.page.today_mode");
    public static readonly SettingKey<int> WeekDays = new("schedule.page.week_days");
    public static readonly SettingKey<int> NowNextCount = new("schedule.page.now_next_count");
    public static readonly SettingKey<int> NowHorizonHours = new("schedule.page.now_horizon_hours");
    public static readonly SettingKey<int> ClosingSoonMinutes = new("schedule.page.closing_soon_minutes");
    public static readonly SettingKey<int> Limit = new("schedule.page.limit");
    public static readonly SettingKey<int> RefreshSeconds = new("schedule.page.refresh_seconds");
    public static readonly SettingKey<int> StaleWarnHours = new("schedule.page.stale_warn_hours");
    public static readonly SettingKey<IReadOnlyList<string>> KindChips = new("schedule.page.kind_chips");
    public static readonly SettingKey<bool> ShowUtc = new("schedule.page.show_utc");
    public static readonly SettingKey<bool> ShowMappingHint = new("schedule.page.show_mapping_hint");
    public static readonly SettingKey<bool> FetchEnabled = new("schedule.fetch_enabled");
    public static readonly SettingKey<int> FetchMaxPerDay = new("schedule.fetch_max_per_day");
    public static readonly SettingKey<int> FetchMaxPerUserPerDay = new("schedule.fetch_max_per_user_per_day");
    public static readonly SettingKey<int> FetchMinAgeMinutes = new("schedule.fetch_min_age_minutes");
    public static readonly SettingKey<int> FetchPlanPerDay = new("schedule.fetch_plan_per_day");

    public static readonly IReadOnlyList<string> Views = ["now", "today", "week"];
    public static readonly IReadOnlyList<string> TodayModes = ["game_day", "local_day"];

    /// <summary>The chip tokens, in the default order. The page shows the ones <see cref="KindChips"/> lists, in that order.</summary>
    public static readonly IReadOnlyList<string> ChipTokens = ["all", "kvk", "bear", "alliance", "kingdom", "mine"];

    [SettingDefinitions]
    public static IEnumerable<SettingDef> Definitions { get; } =
    [
        new(
            "schedule.page.default_view", SettingType.Enum, "now", Group,
            "Settings.Schedule.Page.DefaultView", "Settings.Schedule.Page.DefaultViewHelp", Allowed: Views
        ),
        new(
            "schedule.page.today_mode", SettingType.Enum, "game_day", Group,
            "Settings.Schedule.Page.TodayMode", "Settings.Schedule.Page.TodayModeHelp", Allowed: TodayModes
        ),
        new("schedule.page.week_days", SettingType.Int, 7, Group, "Settings.Schedule.Page.WeekDays", "Settings.Schedule.Page.WeekDaysHelp", Min: 3, Max: 14, Unit: "days"),
        new("schedule.page.now_next_count", SettingType.Int, 5, Group, "Settings.Schedule.Page.NowNextCount", "Settings.Schedule.Page.NowNextCountHelp", Min: 1, Max: 20),
        new(
            "schedule.page.now_horizon_hours", SettingType.Int, 24, Group,
            "Settings.Schedule.Page.NowHorizonHours", "Settings.Schedule.Page.NowHorizonHoursHelp", Min: 1, Max: 72, Unit: "hours"
        ),
        new(
            "schedule.page.closing_soon_minutes", SettingType.Int, 120, Group,
            "Settings.Schedule.Page.ClosingSoonMinutes", "Settings.Schedule.Page.ClosingSoonMinutesHelp", Min: 15, Max: 1440, Unit: "minutes"
        ),
        new("schedule.page.limit", SettingType.Int, 150, Group, "Settings.Schedule.Page.Limit", "Settings.Schedule.Page.LimitHelp", Min: 20, Max: 500),
        new(
            "schedule.page.refresh_seconds", SettingType.Int, 60, Group,
            "Settings.Schedule.Page.RefreshSeconds", "Settings.Schedule.Page.RefreshSecondsHelp", Min: 0, Max: 600, Unit: "seconds"
        ),
        new(
            "schedule.page.stale_warn_hours", SettingType.Int, 12, Group,
            "Settings.Schedule.Page.StaleWarnHours", "Settings.Schedule.Page.StaleWarnHoursHelp", Min: 1, Max: 72, Unit: "hours"
        ),
        new(
            "schedule.page.kind_chips", SettingType.TextList, new[] { "all", "kvk", "bear", "alliance", "kingdom", "mine" }, Group,
            "Settings.Schedule.Page.KindChips", "Settings.Schedule.Page.KindChipsHelp", Validate: ValidChips
        ),
        new("schedule.page.show_utc", SettingType.Bool, true, Group, "Settings.Schedule.Page.ShowUtc", "Settings.Schedule.Page.ShowUtcHelp"),
        new("schedule.page.show_mapping_hint", SettingType.Bool, true, Group, "Settings.Schedule.Page.ShowMappingHint", "Settings.Schedule.Page.ShowMappingHintHelp"),
        new("schedule.fetch_enabled", SettingType.Bool, true, Group, "Settings.Schedule.FetchEnabled", "Settings.Schedule.FetchEnabledHelp"),
        new("schedule.fetch_max_per_day", SettingType.Int, 300, Group, "Settings.Schedule.FetchMaxPerDay", "Settings.Schedule.FetchMaxPerDayHelp", Min: 0, Max: 5000),
        new("schedule.fetch_max_per_user_per_day", SettingType.Int, 10, Group, "Settings.Schedule.FetchMaxPerUserPerDay", "Settings.Schedule.FetchMaxPerUserPerDayHelp", Min: 0, Max: 5000),
        new(
            "schedule.fetch_min_age_minutes", SettingType.Int, 60, Group,
            "Settings.Schedule.FetchMinAgeMinutes", "Settings.Schedule.FetchMinAgeMinutesHelp", Min: 1, Max: 1440, Unit: "minutes"
        ),
        new("schedule.fetch_plan_per_day", SettingType.Int, 40, Group, "Settings.Schedule.FetchPlanPerDay", "Settings.Schedule.FetchPlanPerDayHelp", Min: 0, Max: 5000),
    ];

    /// <summary>Known tokens only, each once, at least one.</summary>
    private static string? ValidChips(object value) =>
        value is IReadOnlyList<string> list
        && list.Count > 0
        && list.Distinct(StringComparer.Ordinal).Count() == list.Count
        && list.All(ChipTokens.Contains)
            ? null
            : SettingValues.ErrInvalid;
}

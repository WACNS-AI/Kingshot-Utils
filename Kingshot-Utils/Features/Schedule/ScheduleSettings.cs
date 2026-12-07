using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Schedule;

/// <summary>The schedule's catalog settings (group <c>schedule</c>): every limit and rule of the merge, none hardcoded.</summary>
public static class ScheduleSettings
{
    public const string Group = "schedule";

    public static readonly SettingKey<int> MaxItems = new("schedule.max_items");
    public static readonly SettingKey<int> WindowDaysMax = new("schedule.window_days_max");
    public static readonly SettingKey<int> DefaultDurationMinutes = new("schedule.default_duration_minutes");
    public static readonly SettingKey<int> DedupeToleranceMinutes = new("schedule.dedupe_tolerance_minutes");
    public static readonly SettingKey<bool> ApiTimeWins = new("schedule.api_time_wins");
    public static readonly SettingKey<IReadOnlyList<string>> KindOrder = new("schedule.kind_order");
    public static readonly SettingKey<int> ResetItems = new("schedule.reset_items");
    public static readonly SettingKey<IReadOnlyList<int>> MappedKingdoms = new("schedule.mapped_kingdoms");
    public static readonly SettingKey<int> MappingTickMinutes = new("schedule.mapping_tick_minutes");
    public static readonly SettingKey<int> MappingAheadDays = new("schedule.mapping_ahead_days");
    public static readonly SettingKey<int> ReminderMinutesApi = new("schedule.reminder_minutes.api");
    public static readonly SettingKey<int> ReminderMinutesKvkDay = new("schedule.reminder_minutes.kvk_day");
    public static readonly SettingKey<int> UnmappedKeepDays = new("schedule.unmapped_keep_days");
    public static readonly SettingKey<int> RescheduleMatchHours = new("schedule.reschedule_match_hours");
    public static readonly SettingKey<int> UnmappedWindowDays = new("schedule.unmapped_window_days");
    public static readonly SettingKey<int> MappingCacheSeconds = new("schedule.mapping_cache_seconds");
    public static readonly SettingKey<int> RemindersKeepDays = new("schedule.reminders_keep_days");
    public static readonly SettingKey<int> KvkEndGraceHours = new("schedule.kvk_end_grace_hours");

    /// <summary>The tokens of <see cref="KindOrder"/> and the kind each names.</summary>
    public static readonly IReadOnlyDictionary<string, ScheduleKind> KindTokens = new Dictionary<string, ScheduleKind>(StringComparer.Ordinal)
    {
        ["kvk"] = ScheduleKind.KvkDay,
        ["api"] = ScheduleKind.ApiEvent,
        ["owner"] = ScheduleKind.OwnerEvent,
        ["hunt"] = ScheduleKind.BearHunt,
        ["reset"] = ScheduleKind.DailyReset,
    };

    [SettingDefinitions]
    public static IEnumerable<SettingDef> Definitions { get; } =
    [
        new("schedule.max_items", SettingType.Int, 30, Group, "Settings.Schedule.MaxItems", "Settings.Schedule.MaxItemsHelp", Min: 5, Max: 200),
        new("schedule.window_days_max", SettingType.Int, 60, Group, "Settings.Schedule.WindowDaysMax", "Settings.Schedule.WindowDaysMaxHelp", Min: 1, Max: 120, Unit: "days"),
        new(
            "schedule.default_duration_minutes", SettingType.Int, 60, Group,
            "Settings.Schedule.DefaultDurationMinutes", "Settings.Schedule.DefaultDurationMinutesHelp", Min: 5, Max: 1440, Unit: "minutes"
        ),
        new(
            "schedule.dedupe_tolerance_minutes", SettingType.Int, 5, Group,
            "Settings.Schedule.DedupeToleranceMinutes", "Settings.Schedule.DedupeToleranceMinutesHelp", Min: 0, Max: 120, Unit: "minutes"
        ),
        new("schedule.api_time_wins", SettingType.Bool, true, Group, "Settings.Schedule.ApiTimeWins", "Settings.Schedule.ApiTimeWinsHelp"),
        new(
            "schedule.kind_order", SettingType.TextList, new[] { "kvk", "api", "owner", "hunt", "reset" }, Group,
            "Settings.Schedule.KindOrder", "Settings.Schedule.KindOrderHelp", Validate: ValidKindOrder
        ),
        new("schedule.reset_items", SettingType.Int, 2, Group, "Settings.Schedule.ResetItems", "Settings.Schedule.ResetItemsHelp", Min: 0, Max: 7),
        new(
            "schedule.mapped_kingdoms", SettingType.IntList, Array.Empty<int>(), Group,
            "Settings.Schedule.MappedKingdoms", "Settings.Schedule.MappedKingdomsHelp", Min: 1, Max: 99999
        ),
        new(
            "schedule.mapping_tick_minutes", SettingType.Int, 5, Group,
            "Settings.Schedule.MappingTickMinutes", "Settings.Schedule.MappingTickMinutesHelp", Min: 1, Max: 60
        ),
        new("schedule.mapping_ahead_days", SettingType.Int, 14, Group, "Settings.Schedule.MappingAheadDays", "Settings.Schedule.MappingAheadDaysHelp", Min: 1, Max: 60),
        new(
            "schedule.reminder_minutes.api", SettingType.Int, 30, Group,
            "Settings.Schedule.ReminderMinutesApi", "Settings.Schedule.ReminderMinutesApiHelp", Min: 1, Max: 1440
        ),
        new(
            "schedule.reminder_minutes.kvk_day", SettingType.Int, 60, Group,
            "Settings.Schedule.ReminderMinutesKvkDay", "Settings.Schedule.ReminderMinutesKvkDayHelp", Min: 1, Max: 1440
        ),
        new("schedule.unmapped_keep_days", SettingType.Int, 90, Group, "Settings.Schedule.UnmappedKeepDays", "Settings.Schedule.UnmappedKeepDaysHelp", Min: 7, Max: 365),
        new(
            "schedule.reschedule_match_hours", SettingType.Int, 12, Group,
            "Settings.Schedule.RescheduleMatchHours", "Settings.Schedule.RescheduleMatchHoursHelp", Min: 1, Max: 72
        ),
        new(
            "schedule.unmapped_window_days", SettingType.Int, 30, Group,
            "Settings.Schedule.UnmappedWindowDays", "Settings.Schedule.UnmappedWindowDaysHelp", Min: 1, Max: 365
        ),
        new(
            "schedule.mapping_cache_seconds", SettingType.Int, 15, Group,
            "Settings.Schedule.MappingCacheSeconds", "Settings.Schedule.MappingCacheSecondsHelp", Min: 0, Max: 300
        ),
        new(
            "schedule.reminders_keep_days", SettingType.Int, 7, Group,
            "Settings.Schedule.RemindersKeepDays", "Settings.Schedule.RemindersKeepDaysHelp", Min: 2, Max: 90
        ),
        new(
            "schedule.kvk_end_grace_hours", SettingType.Int, 24, Group,
            "Settings.Schedule.KvkEndGraceHours", "Settings.Schedule.KvkEndGraceHoursHelp", Min: 1, Max: 168
        ),
    ];

    /// <summary>The order must name each kind once.</summary>
    private static string? ValidKindOrder(object value) =>
        value is IReadOnlyList<string> list
        && list.Count == KindTokens.Count
        && list.Distinct(StringComparer.Ordinal).Count() == list.Count
        && list.All(KindTokens.ContainsKey)
            ? null
            : SettingValues.ErrInvalid;

    /// <summary>Rank of each kind in the tie-break order; a kind the list forgot comes last.</summary>
    public static IReadOnlyDictionary<ScheduleKind, int> KindRanks(IReadOnlyList<string> order)
    {
        var ranks = new Dictionary<ScheduleKind, int>();
        foreach (var token in order)
            if (KindTokens.TryGetValue(token.Trim().ToLowerInvariant(), out var kind))
                ranks.TryAdd(kind, ranks.Count);
        foreach (var kind in Enum.GetValues<ScheduleKind>())
            ranks.TryAdd(kind, ranks.Count);
        return ranks;
    }
}

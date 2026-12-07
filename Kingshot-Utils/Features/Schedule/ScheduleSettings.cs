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

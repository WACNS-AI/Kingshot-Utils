using System.Text.Json;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Intel.Targets;

/// <summary>
/// The My targets settings (spec S4 §8.4), catalog group "targets". The per-user cap, the plan caps, the note length, the group names offered to
/// new users, the caps on what the daily job refreshes, the page size and the rate limit are all here; nothing is a constant in the feature.
/// The alert keys (<c>targets.alert_*</c>, <c>targets.alerts_per_user_per_day</c>, <c>targets.tracked_cache_seconds</c>) are added by S4-k with the code that reads them.
/// </summary>
public static class TargetSettings
{
    public const string Group = "targets";

    /// <summary>The longest note the <c>user_targets.note</c> column holds. The setting's range ends here.</summary>
    public const int NoteColumnChars = 300;

    public static readonly SettingKey<int> MaxPerUser = new("targets.max_per_user");
    public static readonly SettingKey<JsonElement> MaxPerUserByPlan = new("targets.max_per_user_by_plan");
    public static readonly SettingKey<int> NoteMaxChars = new("targets.note_max_chars");
    public static readonly SettingKey<int> NotePreviewChars = new("targets.note_preview_chars");
    public static readonly SettingKey<IReadOnlyList<string>> SuggestedGroups = new("targets.suggested_groups");
    public static readonly SettingKey<int> GroupsMaxPerUser = new("targets.groups_max_per_user");
    public static readonly SettingKey<int> PageSize = new("targets.page_size");
    public static readonly SettingKey<int> TrackedPlayersCap = new("targets.tracked_players_cap");
    public static readonly SettingKey<int> TrackedAlliancesCap = new("targets.tracked_alliances_cap");
    public static readonly SettingKey<int> TrackedKingdomsCap = new("targets.tracked_kingdoms_cap");
    public static readonly SettingKey<int> AddManyMax = new("targets.add_many_max");
    public static readonly SettingKey<int> DeadAfterDays = new("targets.dead_after_days");
    public static readonly SettingKey<int> AlertsKeepDays = new("targets.alerts_keep_days");
    public static readonly SettingKey<int> AlertsPanelRows = new("targets.alerts_panel_rows");
    public static readonly SettingKey<int> ChangesPerHour = new("targets.changes_per_hour");
    public static readonly SettingKey<int> CoverageCacheSeconds = new("targets.coverage_cache_seconds");
    public static readonly SettingKey<int> UnstoredGraceDays = new("targets.unstored_grace_days");

    // S4-k: target alerts.
    public static readonly SettingKey<decimal> AlertPctDefault = new("targets.alert_pct_default");
    public static readonly SettingKey<decimal> AlertPctMin = new("targets.alert_pct_min");
    public static readonly SettingKey<decimal> AlertPctMax = new("targets.alert_pct_max");
    public static readonly SettingKey<int> AlertMinPower = new("targets.alert_min_power");
    public static readonly SettingKey<int> AlertRosterMaxPerDay = new("targets.alert_roster_max_per_day");
    public static readonly SettingKey<int> AlertsPerUserPerDay = new("targets.alerts_per_user_per_day");
    public static readonly SettingKey<int> TrackedCacheSeconds = new("targets.tracked_cache_seconds");
    public static readonly SettingKey<int> AlertKingdomDays = new("targets.alert_kingdom_days");

    /// <summary>A suggested group name written as <c>res:Key</c> is shown in the visitor's language from that resource; any other text is shown as written.</summary>
    public const string ResourcePrefix = "res:";

    [SettingDefinitions]
    public static IReadOnlyList<SettingDef> Definitions { get; } =
    [
        new("targets.max_per_user", SettingType.Int, 50, Group, "Targets.Setting.MaxPerUser", "Targets.Setting.MaxPerUserHelp", Min: 1, Max: 1000),
        new(
            "targets.max_per_user_by_plan",
            SettingType.Json,
            JsonDocument.Parse("{\"supporter\":200}").RootElement.Clone(),
            Group,
            "Targets.Setting.MaxPerUserByPlan",
            "Targets.Setting.MaxPerUserByPlanHelp",
            Validate: ValidatePlanCaps
        ),
        new("targets.note_max_chars", SettingType.Int, 300, Group, "Targets.Setting.NoteMaxChars", "Targets.Setting.NoteMaxCharsHelp", Min: 0, Max: NoteColumnChars, Unit: "characters"),
        new("targets.note_preview_chars", SettingType.Int, 60, Group, "Targets.Setting.NotePreviewChars", "Targets.Setting.NotePreviewCharsHelp", Min: 20, Max: NoteColumnChars, Unit: "characters"),
        new(
            "targets.suggested_groups",
            SettingType.TextList,
            (IReadOnlyList<string>)["res:Targets.Group.KvkOpponent", "res:Targets.Group.Recruit", "res:Targets.Group.Rival"],
            Group,
            "Targets.Setting.SuggestedGroups",
            "Targets.Setting.SuggestedGroupsHelp",
            Min: 0,
            Max: 12,
            Validate: v => v is IReadOnlyList<string> list && list.All(g => TargetKeys.CleanGroupName(g) is not null && g.Length <= 80) ? null : "Targets.Setting.SuggestedGroupsInvalid"
        ),
        new("targets.groups_max_per_user", SettingType.Int, 20, Group, "Targets.Setting.GroupsMaxPerUser", "Targets.Setting.GroupsMaxPerUserHelp", Min: 1, Max: 100),
        new("targets.page_size", SettingType.Int, 25, Group, "Targets.Setting.PageSize", "Targets.Setting.PageSizeHelp", Min: 5, Max: 200, Unit: "rows"),
        new("targets.tracked_players_cap", SettingType.Int, 300, Group, "Targets.Setting.TrackedPlayersCap", "Targets.Setting.TrackedPlayersCapHelp", Min: 0, Max: 5000),
        new("targets.tracked_alliances_cap", SettingType.Int, 40, Group, "Targets.Setting.TrackedAlliancesCap", "Targets.Setting.TrackedAlliancesCapHelp", Min: 0, Max: 1000),
        new("targets.tracked_kingdoms_cap", SettingType.Int, 20, Group, "Targets.Setting.TrackedKingdomsCap", "Targets.Setting.TrackedKingdomsCapHelp", Min: 0, Max: 200),
        new("targets.add_many_max", SettingType.Int, 50, Group, "Targets.Setting.AddManyMax", "Targets.Setting.AddManyMaxHelp", Min: 1, Max: 200),
        new("targets.dead_after_days", SettingType.Int, 30, Group, "Targets.Setting.DeadAfterDays", "Targets.Setting.DeadAfterDaysHelp", Min: 7, Max: 365, Unit: "days"),
        new("targets.alerts_keep_days", SettingType.Int, 30, Group, "Targets.Setting.AlertsKeepDays", "Targets.Setting.AlertsKeepDaysHelp", Min: 1, Max: 365, Unit: "days"),
        new("targets.alerts_panel_rows", SettingType.Int, 10, Group, "Targets.Setting.AlertsPanelRows", "Targets.Setting.AlertsPanelRowsHelp", Min: 0, Max: 50, Unit: "rows"),
        new("targets.changes_per_hour", SettingType.Int, 120, Group, "Targets.Setting.ChangesPerHour", "Targets.Setting.ChangesPerHourHelp", Min: 5, Max: 2000),
        new("targets.coverage_cache_seconds", SettingType.Int, 300, Group, "Targets.Setting.CoverageCacheSeconds", "Targets.Setting.CoverageCacheSecondsHelp", Min: 10, Max: 3600, Unit: "seconds"),
        new("targets.unstored_grace_days", SettingType.Int, 7, Group, "Targets.Setting.UnstoredGraceDays", "Targets.Setting.UnstoredGraceDaysHelp", Min: 0, Max: 365, Unit: "days"),
        new("targets.alert_pct_default", SettingType.Decimal, 5.0m, Group, "Targets.Setting.AlertPctDefault", "Targets.Setting.AlertPctDefaultHelp", Min: 0.1, Max: 100, Unit: "%"),
        new("targets.alert_pct_min", SettingType.Decimal, 1.0m, Group, "Targets.Setting.AlertPctMin", "Targets.Setting.AlertPctMinHelp", Min: 0.1, Max: 100, Unit: "%"),
        new("targets.alert_pct_max", SettingType.Decimal, 100m, Group, "Targets.Setting.AlertPctMax", "Targets.Setting.AlertPctMaxHelp", Min: 1, Max: 999, Unit: "%"),
        new("targets.alert_min_power", SettingType.Int, 500_000, Group, "Targets.Setting.AlertMinPower", "Targets.Setting.AlertMinPowerHelp", Min: 0, Max: 1_000_000_000, Unit: "power"),
        new("targets.alert_roster_max_per_day", SettingType.Int, 10, Group, "Targets.Setting.AlertRosterMaxPerDay", "Targets.Setting.AlertRosterMaxPerDayHelp", Min: 1, Max: 200),
        new("targets.alerts_per_user_per_day", SettingType.Int, 30, Group, "Targets.Setting.AlertsPerUserPerDay", "Targets.Setting.AlertsPerUserPerDayHelp", Min: 1, Max: 1000),
        new("targets.tracked_cache_seconds", SettingType.Int, 60, Group, "Targets.Setting.TrackedCacheSeconds", "Targets.Setting.TrackedCacheSecondsHelp", Min: 5, Max: 3600, Unit: "seconds"),
        new("targets.alert_kingdom_days", SettingType.Int, 3, Group, "Targets.Setting.AlertKingdomDays", "Targets.Setting.AlertKingdomDaysHelp", Min: 1, Max: 14, Unit: "days"),
    ];

    /// <summary>The plan caps are an object of plan key to a whole number from 1 to 1000.</summary>
    private static string? ValidatePlanCaps(object value)
    {
        if (value is not JsonElement e || e.ValueKind != JsonValueKind.Object)
            return "Targets.Setting.MaxPerUserByPlanInvalid";
        foreach (var p in e.EnumerateObject())
        {
            if (p.Name.Length is < 1 or > 30 || p.Value.ValueKind != JsonValueKind.Number || !p.Value.TryGetInt32(out var n) || n is < 1 or > 1000)
                return "Targets.Setting.MaxPerUserByPlanInvalid";
        }

        return null;
    }

    /// <summary>
    /// The most targets a user may hold: the site cap, or the larger value the user's plan names in the plan map. A plan with no entry, a bad
    /// entry or no plan gives the site cap, so the map can only raise the limit.
    /// </summary>
    public static int CapFor(int siteCap, JsonElement byPlan, string? planKey)
    {
        if (planKey is null || byPlan.ValueKind != JsonValueKind.Object)
            return siteCap;
        foreach (var p in byPlan.EnumerateObject())
        {
            if (string.Equals(p.Name, planKey, StringComparison.OrdinalIgnoreCase) && p.Value.ValueKind == JsonValueKind.Number && p.Value.TryGetInt32(out var n))
                return Math.Max(siteCap, n);
        }

        return siteCap;
    }

    /// <summary>The group names offered to a new user, each in the reader's language when it is written as a resource key.</summary>
    public static IReadOnlyList<string> SuggestedNames(IEnumerable<string> configured, Func<string, string?> resource) =>
        configured
            .Select(g => g.StartsWith(ResourcePrefix, StringComparison.Ordinal) ? resource(g[ResourcePrefix.Length..]) ?? g[ResourcePrefix.Length..] : g)
            .Select(TargetKeys.CleanGroupName)
            .OfType<string>()
            .Distinct(StringComparer.CurrentCultureIgnoreCase)
            .ToList();
}

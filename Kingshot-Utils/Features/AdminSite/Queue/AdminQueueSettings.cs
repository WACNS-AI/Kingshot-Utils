using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.AdminSite;

/// <summary>The "Needs you" queue's settings (group <c>admin.queue</c>, shown on the Overview). Every threshold of every source is here.</summary>
public static class AdminQueueSettings
{
    public const string Group = "admin.queue";

    public static readonly SettingKey<bool> Enabled = new("admin.queue.enabled");
    public static readonly SettingKey<int> CacheSeconds = new("admin.queue.cache_seconds");
    public static readonly SettingKey<int> SourceTimeoutMs = new("admin.queue.source_timeout_ms");
    public static readonly SettingKey<bool> HeaderBadge = new("admin.queue.header_badge");
    public static readonly SettingKey<IReadOnlyList<int>> SnoozeHours = new("admin.queue.snooze_hours");
    public static readonly SettingKey<IReadOnlyList<string>> GroupsOff = new("admin.queue.groups_off");
    public static readonly SettingKey<int> ClaimBadHours = new("admin.queue.claim_bad_hours");
    public static readonly SettingKey<int> ReviewWarnHours = new("admin.queue.review_warn_hours");
    public static readonly SettingKey<int> SourceStaleHours = new("admin.queue.source_stale_hours");
    public static readonly SettingKey<int> ApiFailPercent = new("admin.queue.api_fail_percent");
    public static readonly SettingKey<int> ApiFailMinCalls = new("admin.queue.api_fail_min_calls");
    public static readonly SettingKey<int> ApiFailWindowMinutes = new("admin.queue.api_fail_window_minutes");
    public static readonly SettingKey<int> RedeemFailMin = new("admin.queue.redeem_fail_min");
    public static readonly SettingKey<int> RedeemFailPercent = new("admin.queue.redeem_fail_percent");
    public static readonly SettingKey<int> RedeemWindowHours = new("admin.queue.redeem_window_hours");
    public static readonly SettingKey<int> I18nWarnCount = new("admin.queue.i18n_warn_count");

    /// <summary>
    /// The privacy source reads the days the status page promises; it is not a queue setting. S8-e (privacy pages) owns the page that
    /// shows it; the definition lives here until that piece merges and takes it over (move it, do not duplicate it).
    /// </summary>
    public static readonly SettingKey<int> RemovalReviewTargetDays = new("privacy.removal.review_target_days");

    private static SettingDef Def(
        string key,
        SettingType type,
        object def,
        string name,
        double? min = null,
        double? max = null,
        string? unit = null
    ) => new(key, type, def, Group, $"Settings.AdminQueue.{name}", $"Settings.AdminQueue.{name}Help", min, max, Unit: unit);

    [SettingDefinitions]
    public static IEnumerable<SettingDef> Definitions { get; } =
    [
        Def("admin.queue.enabled", SettingType.Bool, true, "Enabled"),
        Def("admin.queue.cache_seconds", SettingType.Int, 30, "CacheSeconds", 0, 300, "s"),
        Def("admin.queue.source_timeout_ms", SettingType.Int, 2000, "SourceTimeoutMs", 200, 10000, "ms"),
        Def("admin.queue.header_badge", SettingType.Bool, true, "HeaderBadge"),
        Def("admin.queue.snooze_hours", SettingType.IntList, new[] { 24, 168 }, "SnoozeHours", 1, 8760, "h"),
        Def("admin.queue.groups_off", SettingType.TextList, Array.Empty<string>(), "GroupsOff", 0, 20),
        Def("admin.queue.claim_bad_hours", SettingType.Int, 72, "ClaimBadHours", 1, 720, "h"),
        Def("admin.queue.review_warn_hours", SettingType.Int, 24, "ReviewWarnHours", 1, 720, "h"),
        Def("admin.queue.source_stale_hours", SettingType.Int, 24, "SourceStaleHours", 1, 720, "h"),
        Def("admin.queue.api_fail_percent", SettingType.Int, 50, "ApiFailPercent", 1, 100, "%"),
        Def("admin.queue.api_fail_min_calls", SettingType.Int, 10, "ApiFailMinCalls", 1, 1000),
        Def("admin.queue.api_fail_window_minutes", SettingType.Int, 60, "ApiFailWindowMinutes", 5, 1440, "min"),
        Def("admin.queue.redeem_fail_min", SettingType.Int, 10, "RedeemFailMin", 1, 1000),
        Def("admin.queue.redeem_fail_percent", SettingType.Int, 30, "RedeemFailPercent", 1, 100, "%"),
        Def("admin.queue.redeem_window_hours", SettingType.Int, 24, "RedeemWindowHours", 1, 168, "h"),
        Def("admin.queue.i18n_warn_count", SettingType.Int, 20, "I18nWarnCount", 0, 10000),
        new SettingDef(
            "privacy.removal.review_target_days",
            SettingType.Int,
            7,
            "privacy.removal",
            "Settings.Privacy.RemovalReviewTargetDays",
            "Settings.Privacy.RemovalReviewTargetDaysHelp",
            1,
            90,
            Unit: "d"
        ),
    ];
}

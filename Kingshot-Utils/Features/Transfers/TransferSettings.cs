using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Transfers;

/// <summary>The kingdom transfer feed's settings (kingdom feeds spec §4), catalog group "transfers".</summary>
public static class TransferSettings
{
    public const string Group = "transfers";

    /// <summary><see cref="Groups"/>: every group.</summary>
    public const string GroupsAll = "all";

    /// <summary><see cref="Groups"/>: the groups of the home kingdom, the KvK opponent and kingdoms members track.</summary>
    public const string GroupsTracked = "tracked";

    /// <summary><see cref="Groups"/>: the home kingdom's group.</summary>
    public const string GroupsHome = "home";

    public static readonly SettingKey<bool> Enabled = new("transfers.enabled");
    public static readonly SettingKey<string> Groups = new("transfers.groups");
    public static readonly SettingKey<int> IndexHours = new("transfers.index_hours");
    public static readonly SettingKey<int> LiveMinutes = new("transfers.live_minutes");
    public static readonly SettingKey<int> SettleDays = new("transfers.settle_days");
    public static readonly SettingKey<int> BackfillMonths = new("transfers.backfill_months");
    public static readonly SettingKey<int> KeepMonths = new("transfers.keep_months");
    public static readonly SettingKey<bool> PageLoad = new("transfers.page_load");
    public static readonly SettingKey<int> PageLoadMaxPerDay = new("transfers.page_load_max_per_day");
    public static readonly SettingKey<int> PageLoadMaxPerVisitor = new("transfers.page_load_max_per_visitor");
    public static readonly SettingKey<int> PageReloadMinutes = new("transfers.page_reload_minutes");
    public static readonly SettingKey<int> PageRetryMinutes = new("transfers.page_retry_minutes");
    public static readonly SettingKey<int> TopShown = new("transfers.top_shown");

    [SettingDefinitions]
    public static IEnumerable<SettingDef> Definitions { get; } =
    [
        new(Enabled.Key, SettingType.Bool, false, Group, "Settings.Transfers.Enabled.Label", "Settings.Transfers.Enabled.Help"),
        new(Groups.Key, SettingType.Enum, GroupsAll, Group, "Settings.Transfers.Groups.Label", "Settings.Transfers.Groups.Help", Allowed: [GroupsAll, GroupsTracked, GroupsHome]),
        new(IndexHours.Key, SettingType.Int, 6, Group, "Settings.Transfers.IndexHours.Label", "Settings.Transfers.IndexHours.Help", Min: 1, Max: 168, Unit: "hours"),
        new(LiveMinutes.Key, SettingType.Int, 60, Group, "Settings.Transfers.LiveMinutes.Label", "Settings.Transfers.LiveMinutes.Help", Min: 10, Max: 1440, Unit: "minutes"),
        new(SettleDays.Key, SettingType.Int, 3, Group, "Settings.Transfers.SettleDays.Label", "Settings.Transfers.SettleDays.Help", Min: 0, Max: 30, Unit: "days"),
        new(BackfillMonths.Key, SettingType.Int, 3, Group, "Settings.Transfers.BackfillMonths.Label", "Settings.Transfers.BackfillMonths.Help", Min: 0, Max: 24, Unit: "months"),
        new(KeepMonths.Key, SettingType.Int, 12, Group, "Settings.Transfers.KeepMonths.Label", "Settings.Transfers.KeepMonths.Help", Min: 0, Max: 120, Unit: "months"),
        new(PageLoad.Key, SettingType.Bool, true, Group, "Settings.Transfers.PageLoad.Label", "Settings.Transfers.PageLoad.Help"),
        new(PageLoadMaxPerDay.Key, SettingType.Int, 100, Group, "Settings.Transfers.PageLoadMaxPerDay.Label", "Settings.Transfers.PageLoadMaxPerDay.Help", Min: 0, Max: 5000),
        new(PageLoadMaxPerVisitor.Key, SettingType.Int, 20, Group, "Settings.Transfers.PageLoadMaxPerVisitor.Label", "Settings.Transfers.PageLoadMaxPerVisitor.Help", Min: 0, Max: 5000),
        new(PageReloadMinutes.Key, SettingType.Int, 60, Group, "Settings.Transfers.PageReloadMinutes.Label", "Settings.Transfers.PageReloadMinutes.Help", Min: 10, Max: 10080, Unit: "minutes"),
        new(PageRetryMinutes.Key, SettingType.Int, 10, Group, "Settings.Transfers.PageRetryMinutes.Label", "Settings.Transfers.PageRetryMinutes.Help", Min: 1, Max: 1440, Unit: "minutes"),
        new(TopShown.Key, SettingType.Int, 5, Group, "Settings.Transfers.TopShown.Label", "Settings.Transfers.TopShown.Help", Min: 0, Max: 20),
    ];
}

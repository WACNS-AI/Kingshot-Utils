using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Search;

/// <summary>
/// The catalog settings of the unified search (S3 §8), group <c>search</c>, shown on admin Settings. The older search settings
/// (<c>SearchMinChars</c>, <c>SearchMaxResults</c>, <c>SearchSuggestResults</c>) keep living on the crawler page in <see cref="SiteSettings"/>.
/// </summary>
public static class SearchSettings
{
    public const string Group = "search";

    /// <summary>Rows per group in the "All" view of the search page.</summary>
    public static readonly SettingKey<int> AllGroupSize = new("search.all_group_size");

    /// <summary>Typing delay before a suggest request, in milliseconds; passed to the script.</summary>
    public static readonly SettingKey<int> DebounceMs = new("search.debounce_ms");

    /// <summary>Recent searches kept per signed-in visitor (and in the browser of a signed-out one); 0 turns recents off.</summary>
    public static readonly SettingKey<int> RecentsMax = new("search.recents_max");

    /// <summary>Recents older than this many days are deleted; 0 keeps them.</summary>
    public static readonly SettingKey<int> RecentsRetentionDays = new("search.recents_retention_days");

    public static readonly SettingKey<bool> FiltersEnabled = new("search.filters_enabled");

    /// <summary>The highest town-center level a filter field accepts.</summary>
    public static readonly SettingKey<int> FilterTcCeiling = new("search.filter_tc_ceiling");

    /// <summary>A search by filters alone needs a kingdom or an alliance tag, so the scan stays on an index.</summary>
    public static readonly SettingKey<bool> FilterOnlyNeedsScope = new("search.filter_only_needs_scope");

    /// <summary>Show the "look up ID live" row for a governor ID that is not stored.</summary>
    public static readonly SettingKey<bool> LiveLookupEnabled = new("search.live_lookup_enabled");

    /// <summary>A kingdom snapshot older than this many days shows "as of {date}".</summary>
    public static readonly SettingKey<int> KingdomPreviewMaxAgeDays = new("search.kingdom_preview_max_age_days");

    /// <summary>Wait before the skeleton rows show while a suggest request is out, in milliseconds.</summary>
    public static readonly SettingKey<int> SkeletonDelayMs = new("search.skeleton_delay_ms");

    [SettingDefinitions]
    public static IEnumerable<SettingDef> Definitions { get; } =
    [
        new(AllGroupSize.Key, SettingType.Int, 5, Group, "Settings.Search.AllGroupSize.Label", "Settings.Search.AllGroupSize.Help", Min: 1, Max: 20),
        new(DebounceMs.Key, SettingType.Int, 150, Group, "Settings.Search.DebounceMs.Label", "Settings.Search.DebounceMs.Help", Min: 50, Max: 1000, Unit: "ms"),
        new(RecentsMax.Key, SettingType.Int, 10, Group, "Settings.Search.RecentsMax.Label", "Settings.Search.RecentsMax.Help", Min: 0, Max: 50),
        new(RecentsRetentionDays.Key, SettingType.Int, 90, Group, "Settings.Search.RecentsRetentionDays.Label", "Settings.Search.RecentsRetentionDays.Help", Min: 0, Max: 365, Unit: "days"),
        new(FiltersEnabled.Key, SettingType.Bool, true, Group, "Settings.Search.FiltersEnabled.Label", "Settings.Search.FiltersEnabled.Help"),
        new(FilterTcCeiling.Key, SettingType.Int, 60, Group, "Settings.Search.FilterTcCeiling.Label", "Settings.Search.FilterTcCeiling.Help", Min: 1, Max: 200),
        new(FilterOnlyNeedsScope.Key, SettingType.Bool, true, Group, "Settings.Search.FilterOnlyNeedsScope.Label", "Settings.Search.FilterOnlyNeedsScope.Help"),
        new(LiveLookupEnabled.Key, SettingType.Bool, true, Group, "Settings.Search.LiveLookupEnabled.Label", "Settings.Search.LiveLookupEnabled.Help"),
        new(KingdomPreviewMaxAgeDays.Key, SettingType.Int, 3, Group, "Settings.Search.KingdomPreviewMaxAgeDays.Label", "Settings.Search.KingdomPreviewMaxAgeDays.Help", Min: 1, Max: 365, Unit: "days"),
        new(SkeletonDelayMs.Key, SettingType.Int, 200, Group, "Settings.Search.SkeletonDelayMs.Label", "Settings.Search.SkeletonDelayMs.Help", Min: 0, Max: 2000, Unit: "ms"),
    ];
}

/// <summary>The feature keys of the search (S3 §9). Name and description are resources <c>Feature.&lt;key&gt;.Name</c> / <c>.Description</c>.</summary>
public static class SearchFeatures
{
    /// <summary>Who may open <c>/intel</c> and its suggestions (the type results still follow <c>player.lookup</c> and <c>alliance.lookup</c>).</summary>
    public const string Intel = "intel.search";

    /// <summary>Who may see the live ID row.</summary>
    public const string LiveLookup = "search.live-lookup";
}

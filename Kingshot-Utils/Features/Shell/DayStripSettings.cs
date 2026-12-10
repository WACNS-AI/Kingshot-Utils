using Kingshot_Utils.Features.Schedule;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Shell;

/// <summary>
/// The catalog settings of the header strip (S7-b, group <c>nav</c>, shown on admin Settings &gt; Navigation): the reset countdown and
/// today's events under the header. None of it is hardcoded.
/// </summary>
public static class DayStripSettings
{
    public const string Group = "nav";

    /// <summary>The dismissal key of the strip, in the browser localStorage (js/k/strip.js). Listed in the privacy catalog by S8-e.</summary>
    public const string DismissKey = "ks_strip_hidden";

    public static readonly SettingKey<bool> Enabled = new("strip.enabled");
    public static readonly SettingKey<int> MaxItems = new("strip.max_items");
    public static readonly SettingKey<IReadOnlyList<string>> IncludeKinds = new("strip.include_kinds");
    public static readonly SettingKey<bool> ShowReset = new("strip.show_reset");
    public static readonly SettingKey<int> CacheSeconds = new("strip.cache_seconds");
    public static readonly SettingKey<IReadOnlyList<string>> HidePaths = new("strip.hide_paths");
    public static readonly SettingKey<int> DismissHours = new("strip.dismiss_hours");

    /// <summary>Extra items read beyond <c>strip.max_items</c>, so the "+N more" count is known.</summary>
    public const int MoreProbe = 5;

    [SettingDefinitions]
    public static IEnumerable<SettingDef> Definitions { get; } =
    [
        new("strip.enabled", SettingType.Bool, true, Group, "Settings.Nav.DayStrip.Enabled.Label", "Settings.Nav.DayStrip.Enabled.Help"),
        new("strip.max_items", SettingType.Int, 3, Group, "Settings.Nav.DayStrip.MaxItems.Label", "Settings.Nav.DayStrip.MaxItems.Help", Min: 1, Max: 8),
        new(
            "strip.include_kinds", SettingType.TextList, new[] { "kvk", "api", "owner", "hunt" }, Group,
            "Settings.Nav.DayStrip.IncludeKinds.Label", "Settings.Nav.DayStrip.IncludeKinds.Help", Validate: ValidKinds
        ),
        new("strip.show_reset", SettingType.Bool, true, Group, "Settings.Nav.DayStrip.ShowReset.Label", "Settings.Nav.DayStrip.ShowReset.Help"),
        new("strip.cache_seconds", SettingType.Int, 30, Group, "Settings.Nav.DayStrip.CacheSeconds.Label", "Settings.Nav.DayStrip.CacheSeconds.Help", Min: 5, Max: 300, Unit: "seconds"),
        new(
            "strip.hide_paths", SettingType.TextList, new[] { "/schedule", "/admin", "/signin" }, Group,
            "Settings.Nav.DayStrip.HidePaths.Label", "Settings.Nav.DayStrip.HidePaths.Help", Validate: ValidPaths
        ),
        new("strip.dismiss_hours", SettingType.Int, 24, Group, "Settings.Nav.DayStrip.DismissHours.Label", "Settings.Nav.DayStrip.DismissHours.Help", Min: 0, Max: 168, Unit: "hours"),
    ];

    /// <summary>Each entry names a schedule kind token (<see cref="ScheduleSettings.KindTokens"/>), once.</summary>
    private static string? ValidKinds(object value) =>
        value is IReadOnlyList<string> list
        && list.Distinct(StringComparer.OrdinalIgnoreCase).Count() == list.Count
        && list.All(t => ScheduleSettings.KindTokens.ContainsKey(t.Trim().ToLowerInvariant()))
            ? null
            : SettingValues.ErrInvalid;

    /// <summary>Each entry is a path that starts with a slash.</summary>
    private static string? ValidPaths(object value) =>
        value is IReadOnlyList<string> list && list.All(p => p.StartsWith('/')) ? null : SettingValues.ErrInvalid;
}

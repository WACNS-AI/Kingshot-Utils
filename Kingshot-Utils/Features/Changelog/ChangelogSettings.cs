using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Changelog;

/// <summary>The changelog's catalog settings (Admin &gt; Changelog, and All settings). Nothing here is hardcoded in the feature.</summary>
public static class ChangelogSettings
{
    public const string Group = "changelog";

    public static readonly SettingKey<bool> Enabled = new("changelog.enabled");
    public static readonly SettingKey<IReadOnlyList<string>> Kinds = new("changelog.kinds");
    public static readonly SettingKey<int> DotDays = new("changelog.dot_days");
    public static readonly SettingKey<int> PageSize = new("changelog.page_size");
    public static readonly SettingKey<int> CacheSeconds = new("changelog.cache_seconds");

    /// <summary>A kind is a short lower-case word: it names the label resource <c>Changelog.Kind.{kind}</c>.</summary>
    public static bool IsKind(string? kind) =>
        kind is { Length: > 0 and <= 16 } && char.IsAsciiLetterLower(kind[0]) && kind.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-');

    [SettingDefinitions]
    public static IReadOnlyList<SettingDef> Definitions { get; } =
    [
        new("changelog.enabled", SettingType.Bool, true, Group, "Settings.Changelog.Enabled", "Settings.Changelog.EnabledHelp"),
        new(
            "changelog.kinds",
            SettingType.TextList,
            (IReadOnlyList<string>)["new", "improved", "fixed", "removed"],
            Group,
            "Settings.Changelog.Kinds",
            "Settings.Changelog.KindsHelp",
            Min: 1,
            Max: 12,
            Validate: v => v is IReadOnlyList<string> list && list.All(IsKind) && list.Distinct().Count() == list.Count ? null : "Settings.Changelog.KindsInvalid"
        ),
        new("changelog.dot_days", SettingType.Int, 14, Group, "Settings.Changelog.DotDays", "Settings.Changelog.DotDaysHelp", Min: 0, Max: 90, Unit: "days"),
        new("changelog.page_size", SettingType.Int, 20, Group, "Settings.Changelog.PageSize", "Settings.Changelog.PageSizeHelp", Min: 5, Max: 100),
        new("changelog.cache_seconds", SettingType.Int, 60, Group, "Settings.Changelog.CacheSeconds", "Settings.Changelog.CacheSecondsHelp", Min: 0, Max: 600, Unit: "seconds"),
    ];
}

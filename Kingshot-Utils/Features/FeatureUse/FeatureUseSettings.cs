using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.FeatureUse;

/// <summary>The feature-use counters' catalog settings (Admin &gt; Feature use, and All settings). Nothing here is hardcoded in the feature.</summary>
public static class FeatureUseSettings
{
    public const string Group = "feature_use";

    public static readonly SettingKey<bool> Enabled = new("featureuse.enabled");
    public static readonly SettingKey<bool> CountOwner = new("featureuse.count_owner");
    public static readonly SettingKey<bool> CountBots = new("featureuse.count_bots");
    public static readonly SettingKey<int> FlushSeconds = new("featureuse.flush_seconds");
    public static readonly SettingKey<int> WeeksShown = new("featureuse.weeks_shown");
    public static readonly SettingKey<int> RetentionWeeks = new("featureuse.retention_weeks");

    [SettingDefinitions]
    public static IReadOnlyList<SettingDef> Definitions { get; } =
    [
        new("featureuse.enabled", SettingType.Bool, true, Group, "Settings.FeatureUse.Enabled", "Settings.FeatureUse.EnabledHelp"),
        new("featureuse.count_owner", SettingType.Bool, false, Group, "Settings.FeatureUse.CountOwner", "Settings.FeatureUse.CountOwnerHelp"),
        new("featureuse.count_bots", SettingType.Bool, false, Group, "Settings.FeatureUse.CountBots", "Settings.FeatureUse.CountBotsHelp"),
        new("featureuse.flush_seconds", SettingType.Int, 30, Group, "Settings.FeatureUse.FlushSeconds", "Settings.FeatureUse.FlushSecondsHelp", Min: 5, Max: 600, Unit: "seconds"),
        new("featureuse.weeks_shown", SettingType.Int, 8, Group, "Settings.FeatureUse.WeeksShown", "Settings.FeatureUse.WeeksShownHelp", Min: 1, Max: 52),
        new("featureuse.retention_weeks", SettingType.Int, 104, Group, "Settings.FeatureUse.RetentionWeeks", "Settings.FeatureUse.RetentionWeeksHelp", Min: 0, Max: 520),
    ];
}

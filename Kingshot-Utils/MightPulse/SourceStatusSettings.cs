using Kingshot_Utils.Settings;

namespace Kingshot_Utils.MightPulse;

/// <summary>Catalog settings of the site-wide data status line (group <c>status</c>, shown on the usage admin page).</summary>
public static class SourceStatusSettings
{
    public const string Group = "status";

    /// <summary>Show the "live updates are paused" line under the header of every page while live data cannot run.</summary>
    public static readonly SettingKey<bool> StripEnabled = new("status.strip_enabled");

    [SettingDefinitions]
    public static IEnumerable<SettingDef> Definitions { get; } =
    [
        new(StripEnabled.Key, SettingType.Bool, true, Group, "Setting.status.strip_enabled.Label", "Setting.status.strip_enabled.Help"),
    ];
}

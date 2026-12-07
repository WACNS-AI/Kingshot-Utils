using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Shell;

/// <summary>The settings of the legacy redirects (S3 §8), group <c>nav</c>, shown on admin Settings.</summary>
public static class LegacyRedirectSettings
{
    public const string Group = "nav";

    /// <summary><c>auto</c> = 301 for fixed targets and 302 for the rest; <c>temporary</c> = every legacy redirect that is not already a 302 or 308 becomes a 302.</summary>
    public static readonly SettingKey<string> Mode = new("nav.legacy_redirect_mode");

    /// <summary>While off, <c>/plans</c> goes to <c>/account</c> and the account page no longer links to it.</summary>
    public static readonly SettingKey<bool> PlansPageEnabled = new("nav.plans_page_enabled");

    [SettingDefinitions]
    public static IEnumerable<SettingDef> Definitions { get; } =
    [
        new(Mode.Key, SettingType.Enum, "auto", Group, "Settings.Nav.LegacyRedirectMode.Label", "Settings.Nav.LegacyRedirectMode.Help", Allowed: ["auto", "temporary"]),
        new(PlansPageEnabled.Key, SettingType.Bool, false, Group, "Settings.Nav.PlansPageEnabled.Label", "Settings.Nav.PlansPageEnabled.Help"),
    ];
}

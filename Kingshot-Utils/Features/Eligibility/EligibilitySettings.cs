using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Eligibility;

/// <summary>Catalog settings of the eligibility rule (group <c>eligibility</c>, edited on /admin/eligibility).</summary>
public static class EligibilitySettings
{
    public static readonly SettingKey<int> CacheSeconds = new("eligibility.cache_seconds");

    [SettingDefinitions]
    public static IEnumerable<SettingDef> Definitions =>
        [
            new SettingDef(
                CacheSeconds.Key,
                SettingType.Int,
                60,
                "eligibility",
                "Settings.Eligibility.CacheSeconds",
                "Settings.Eligibility.CacheSecondsHelp",
                Min: 0,
                Max: 600,
                Unit: "s"
            ),
        ];
}

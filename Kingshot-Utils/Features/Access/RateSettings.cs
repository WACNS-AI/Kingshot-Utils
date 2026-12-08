using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Access;

/// <summary>Catalog settings of the per-user rate keys (group <c>limits</c>, shown on Settings → Limits).</summary>
public static class RateSettings
{
    public const string Group = "limits";

    /// <summary>A signed-in user also counts against their address: the normal limit times this.</summary>
    public static readonly SettingKey<int> IpCeilingMultiplier = new("rate.ip_ceiling_multiplier");

    /// <summary>Requests per minute per address for an anonymous visitor on a preview page.</summary>
    public static readonly SettingKey<int> PreviewPerIpPerMinute = new("preview.per_ip_per_minute");

    [SettingDefinitions]
    public static IEnumerable<SettingDef> Definitions { get; } =
    [
        new(IpCeilingMultiplier.Key, SettingType.Int, 5, Group, "Setting.rate.ip_ceiling_multiplier.Label", "Setting.rate.ip_ceiling_multiplier.Help", Min: 1, Max: 20, Unit: "x"),
        new(PreviewPerIpPerMinute.Key, SettingType.Int, 30, Group, "Setting.preview.per_ip_per_minute.Label", "Setting.preview.per_ip_per_minute.Help", Min: 1, Max: 600),
    ];
}

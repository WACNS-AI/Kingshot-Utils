using Kingshot_Utils.Settings;

namespace Kingshot_Utils.GameData;

/// <summary>Settings of game art (group <c>gameart</c>): whether art shows at all and whether the site may fetch it from outside.</summary>
public static class GameArtSettings
{
    public const string Group = "gameart";

    public static readonly SettingKey<bool> Enabled = new("gameart.enabled");
    public static readonly SettingKey<bool> RemoteFetchEnabled = new("gameart.remote_fetch_enabled");

    [SettingDefinitions]
    public static IReadOnlyList<SettingDef> Definitions { get; } =
    [
        new(Enabled.Key, SettingType.Bool, true, Group, "Settings.GameArt.Enabled", "Settings.GameArt.Enabled.Help"),
        new(RemoteFetchEnabled.Key, SettingType.Bool, true, Group, "Settings.GameArt.RemoteFetchEnabled", "Settings.GameArt.RemoteFetchEnabled.Help"),
    ];
}

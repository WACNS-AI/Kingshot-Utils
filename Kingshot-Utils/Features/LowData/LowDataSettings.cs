using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.LowData;

/// <summary>Low-data mode's catalog settings (group <c>lowdata</c>; Admin &gt; All settings). Every cut is its own switch.</summary>
public static class LowDataSettings
{
    public const string Group = "lowdata";

    public static readonly SettingKey<bool> Enabled = new("lowdata.enabled");
    public static readonly SettingKey<string> DefaultMode = new("lowdata.default_mode");
    public static readonly SettingKey<bool> CutImages = new("lowdata.cut_images");
    public static readonly SettingKey<bool> CutFonts = new("lowdata.cut_fonts");
    public static readonly SettingKey<bool> CutMotion = new("lowdata.cut_motion");
    public static readonly SettingKey<int> PollMultiplier = new("lowdata.poll_multiplier");
    public static readonly SettingKey<bool> PauseHiddenPolling = new("lowdata.pause_hidden_polling");

    /// <summary>The allowed values of <c>lowdata.default_mode</c>.</summary>
    public static readonly IReadOnlyList<string> Modes = ["off", "auto", "on"];

    [SettingDefinitions]
    public static IEnumerable<SettingDef> Definitions =>
        [
            new SettingDef(Enabled.Key, SettingType.Bool, true, Group, "Settings.LowData.Enabled", "Settings.LowData.EnabledHelp"),
            new SettingDef(DefaultMode.Key, SettingType.Enum, "auto", Group, "Settings.LowData.DefaultMode", "Settings.LowData.DefaultModeHelp", Allowed: Modes),
            new SettingDef(CutImages.Key, SettingType.Bool, true, Group, "Settings.LowData.CutImages", "Settings.LowData.CutImagesHelp"),
            new SettingDef(CutFonts.Key, SettingType.Bool, true, Group, "Settings.LowData.CutFonts", "Settings.LowData.CutFontsHelp"),
            new SettingDef(CutMotion.Key, SettingType.Bool, true, Group, "Settings.LowData.CutMotion", "Settings.LowData.CutMotionHelp"),
            new SettingDef(PollMultiplier.Key, SettingType.Int, 3, Group, "Settings.LowData.PollMultiplier", "Settings.LowData.PollMultiplierHelp", Min: 1, Max: 10),
            new SettingDef(PauseHiddenPolling.Key, SettingType.Bool, true, Group, "Settings.LowData.PauseHiddenPolling", "Settings.LowData.PauseHiddenPollingHelp"),
        ];
}

using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Intel.Troops;

/// <summary>
/// The troop-tier settings (spec S4 §8.1), catalog group "troops". <c>api.include_troops</c> defaults OFF: the shape of <c>include=troops</c> is not recorded
/// yet and its call cost is not measured, so the owner switches it on only after a real response is saved as a fixture and the mapper is checked
/// against it (see <see cref="TroopsMapper"/>).
/// </summary>
public static class TroopSettings
{
    public const string Group = "troops";

    public static readonly SettingKey<bool> IncludeTroops = new("api.include_troops");

    [SettingDefinitions]
    public static IEnumerable<SettingDef> Definitions { get; } =
    [new("api.include_troops", SettingType.Bool, false, Group, "Troops.Setting.IncludeTroops", "Troops.Setting.IncludeTroopsHelp")];
}

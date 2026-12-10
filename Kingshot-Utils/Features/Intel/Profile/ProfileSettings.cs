using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Intel.Profile;

/// <summary>
/// The player profile's settings (spec S4 §8.1), one catalog group "profile". The lineup size, what counts as a finished gear piece, how many
/// feed rows and former names show and how many badges are drawn before the "+n" chip are all here; the page and <see cref="ProfileMath"/> hold
/// no number of their own. The office table slug is a setting too, so the owner can point the page at another table.
/// </summary>
public static class ProfileSettings
{
    public const string Group = "profile";

    public static readonly SettingKey<int> HeroLineupCount = new("profile.hero_lineup_count");
    public static readonly SettingKey<int> GearFullEnhancement = new("profile.gear_full_enhancement");
    public static readonly SettingKey<int> GearSlotsPerHero = new("profile.gear_slots_per_hero");
    public static readonly SettingKey<int> ChangesShown = new("profile.changes_shown");
    public static readonly SettingKey<int> AkaShown = new("profile.aka_shown");
    public static readonly SettingKey<int> VerdictLinesMax = new("profile.verdict_lines_max");
    public static readonly SettingKey<int> BadgeMax = new("profile.badge_max");
    public static readonly SettingKey<string> OfficeTable = new("intel.office_table");

    [SettingDefinitions]
    public static IEnumerable<SettingDef> Definitions { get; } =
    [
        new("profile.hero_lineup_count", SettingType.Int, 5, Group, "Profile.Setting.HeroLineupCount", "Profile.Setting.HeroLineupCountHelp", Min: 1, Max: 12, Unit: "heroes"),
        new("profile.gear_full_enhancement", SettingType.Int, 100, Group, "Profile.Setting.GearFullEnhancement", "Profile.Setting.GearFullEnhancementHelp", Min: 1, Max: 500),
        new("profile.gear_slots_per_hero", SettingType.Int, 4, Group, "Profile.Setting.GearSlotsPerHero", "Profile.Setting.GearSlotsPerHeroHelp", Min: 1, Max: 8, Unit: "slots"),
        new("profile.changes_shown", SettingType.Int, 10, Group, "Profile.Setting.ChangesShown", "Profile.Setting.ChangesShownHelp", Min: 3, Max: 50, Unit: "rows"),
        new("profile.aka_shown", SettingType.Int, 5, Group, "Profile.Setting.AkaShown", "Profile.Setting.AkaShownHelp", Min: 0, Max: 20, Unit: "names"),
        new("profile.verdict_lines_max", SettingType.Int, 3, Group, "Profile.Setting.VerdictLinesMax", "Profile.Setting.VerdictLinesMaxHelp", Min: 1, Max: 6, Unit: "lines"),
        new("profile.badge_max", SettingType.Int, 5, Group, "Profile.Setting.BadgeMax", "Profile.Setting.BadgeMaxHelp", Min: 1, Max: 12, Unit: "badges"),
        new("intel.office_table", SettingType.Text, "kingdom-offices", Group, "Profile.Setting.OfficeTable", "Profile.Setting.OfficeTableHelp", Min: 1, Max: 60),
    ];
}

/// <summary>The profile settings read once from the in-memory snapshot (never waits on the database).</summary>
public sealed record ProfileOptions(int HeroLineupCount, int GearFullEnhancement, int GearSlotsPerHero, int ChangesShown, int AkaShown, int VerdictLinesMax, int BadgeMax, string OfficeTable)
{
    public static ProfileOptions From(ISettings s) =>
        new(
            s.Current(ProfileSettings.HeroLineupCount),
            s.Current(ProfileSettings.GearFullEnhancement),
            s.Current(ProfileSettings.GearSlotsPerHero),
            s.Current(ProfileSettings.ChangesShown),
            s.Current(ProfileSettings.AkaShown),
            s.Current(ProfileSettings.VerdictLinesMax),
            s.Current(ProfileSettings.BadgeMax),
            s.Current(ProfileSettings.OfficeTable)
        );
}

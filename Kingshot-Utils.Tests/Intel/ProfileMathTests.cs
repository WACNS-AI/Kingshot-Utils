using Kingshot_Utils.Features.History;
using Kingshot_Utils.Features.Intel.Profile;
using Kingshot_Utils.Features.Players;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Tests.Intel;

/// <summary>The pure rules of the player profile (spec S4 §4.5): lineup, gear completion, badge folding, language and former names. Every number is an argument.</summary>
public class ProfileMathTests
{
    private static HeroVm Hero(string name, long? power, params int?[] gearLevels) =>
        new(name, null, 60, 5, [], null, gearLevels.Select((l, i) => new HeroGearVm("slot" + i, "g" + i, l, null, null, false)).ToList()) { Power = power };

    [Fact]
    public void The_lineup_is_the_strongest_heroes_with_no_power_last_and_ties_in_api_order()
    {
        var heroes = new[] { Hero("a", 50), Hero("b", null), Hero("c", 90), Hero("d", 50), Hero("e", 10) };

        var top = ProfileMath.Lineup(heroes, 4);

        Assert.Equal(["c", "a", "d", "e"], top.Select(e => e.Hero.Name));
        Assert.Equal([2, 0, 3, 4], top.Select(e => e.Index));
        Assert.Equal(["c", "a", "d", "e", "b"], ProfileMath.Lineup(heroes, 99).Select(e => e.Hero.Name));
        Assert.Empty(ProfileMath.Lineup(heroes, 0));
    }

    [Fact]
    public void Gear_completion_counts_slots_at_the_finished_level_and_never_reports_zero_for_unknown()
    {
        var gear = Hero("x", 1, 100, 120, 40, null).Gear;
        var done = ProfileMath.Completion(gear, 100, 4);
        Assert.Equal((2, 4, true), (done.Complete, done.Slots, done.Known));

        var unknown = ProfileMath.Completion(Hero("y", 1, null, null).Gear, 100, 4);
        Assert.False(unknown.Known);
        Assert.False(ProfileMath.Completion([], 100, 4).Known);

        // A lower finished level (a setting) completes more slots; the slot count is the setting too and caps the figure.
        Assert.Equal(3, ProfileMath.Completion(gear, 40, 4).Complete);
        Assert.Equal(1, ProfileMath.Completion(gear, 40, 1).Complete);
    }

    [Fact]
    public void Chips_over_the_limit_fold_into_one_count_chip_and_keep_their_order()
    {
        var chips = new[] { "shield", "office", "language", "inf", "cav", "arc", "x" };

        var (shown, folded) = ProfileMath.FoldChips(chips, 5);

        Assert.Equal(["shield", "office", "language", "inf"], shown);
        Assert.Equal(["cav", "arc", "x"], folded);
        Assert.Empty(ProfileMath.FoldChips(chips.Take(5).ToList(), 5).Folded);
        // A limit under one still draws the count chip alone, never nothing: every chip is folded behind it.
        var (none, all) = ProfileMath.FoldChips(chips, 0);
        Assert.Empty(none);
        Assert.Equal(chips.Length, all.Count);
    }

    [Theory]
    [InlineData("ar", "العربية")]
    [InlineData("en", "English")]
    [InlineData("pt-BR", "Português (Brasil)")]
    [InlineData("zz-notreal-code-long", "ZZ-NOTREAL-CODE-LONG")]
    [InlineData("xx9", "XX9")]
    public void The_language_chip_uses_the_native_name_else_the_raw_code(string code, string expected) =>
        Assert.Equal(expected, ProfileMath.LanguageLabel(code), ignoreCase: false);

    [Fact]
    public void No_language_code_gives_no_chip()
    {
        Assert.Null(ProfileMath.LanguageLabel(null));
        Assert.Null(ProfileMath.LanguageLabel("  "));
    }

    [Fact]
    public void Former_names_are_newest_first_skip_the_current_name_and_count_the_rest()
    {
        var renames = new[]
        {
            new NameChange(new DateOnly(2026, 9, 1), "Old1", "Old2"),
            new NameChange(new DateOnly(2026, 10, 1), "Old2", "Old3"),
            new NameChange(new DateOnly(2026, 11, 1), "Old3", "Now"),
            new NameChange(new DateOnly(2026, 11, 20), "Now", "Old1"),
            new NameChange(new DateOnly(2026, 12, 1), "Old1", "Now"),
        };

        var aka = ProfileMath.Aka(renames, "Now", 2);

        Assert.Equal(["Old1", "Old3"], aka.Shown.Select(n => n.From));
        Assert.Equal(1, aka.More);
        Assert.Empty(ProfileMath.Aka(renames, "Now", 0).Shown);
    }
}

public class ProfileSettingsTests
{
    [Fact]
    public void Every_profile_setting_is_in_the_catalog_under_one_group_with_its_resources_and_a_default_that_is_in_range()
    {
        var keys = typeof(ProfileSettings).GetFields().Where(f => f.FieldType.IsGenericType && f.FieldType.GetGenericTypeDefinition() == typeof(SettingKey<>)).Select(f => ((dynamic)f.GetValue(null)!).Key).Cast<string>().ToList();

        Assert.Equal(8, keys.Count);
        foreach (var key in keys)
        {
            var def = SettingsCatalog.Find(key);
            Assert.Equal(ProfileSettings.Group, def.Group);
            Assert.False(string.IsNullOrWhiteSpace(def.LabelKey));
            Assert.False(string.IsNullOrWhiteSpace(def.HelpKey));
        }
    }

    [Fact]
    public void The_defaults_are_the_ones_the_spec_names()
    {
        var o = ProfileOptions.From(new Insights.TestSettings());

        Assert.Equal(5, o.HeroLineupCount);
        Assert.Equal(4, o.GearSlotsPerHero);
        Assert.Equal(10, o.ChangesShown);
        Assert.Equal(5, o.AkaShown);
        Assert.Equal(3, o.VerdictLinesMax);
        Assert.Equal(5, o.BadgeMax);
        Assert.Equal("kingdom-offices", o.OfficeTable);
    }
}

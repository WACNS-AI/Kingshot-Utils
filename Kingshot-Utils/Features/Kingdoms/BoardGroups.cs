namespace Kingshot_Utils.Features.Kingdoms;

/// <summary>The 26 boards grouped for the kingdom page. Every board is in exactly one group.</summary>
public static class BoardGroups
{
    /// <param name="TitleKey">Resource key of the group title.</param>
    /// <param name="Tile">Icon tile colour (kc-tile-icon--{Tile}).</param>
    public sealed record Group(string Id, string TitleKey, string Tile, bool OpenByDefault, IReadOnlyList<string> Slugs);

    public static readonly IReadOnlyList<Group> All =
    [
        new("alliances", "Scout.Kingdom.Group.Alliances", "gold", true, ["alliance_power", "alliance_kills"]),
        new(
            "governors",
            "Scout.Kingdom.Group.Governors",
            "ember",
            true,
            ["personal_power", "kills", "troop_power", "building_power", "research_power", "pet_power", "master_power"]
        ),
        new(
            "heroes",
            "Scout.Kingdom.Group.Heroes",
            "violet",
            false,
            ["single_hero", "hero_total", "hero_no_equip", "hero_equip", "gov_gear", "gov_charm"]
        ),
        new(
            "trials",
            "Scout.Kingdom.Group.Trials",
            "teal",
            false,
            [
                "town_center",
                "rebel_conquest",
                "island_prosperity",
                "migrant_score",
                "mystic_trial",
                "coliseum",
                "forest_of_life",
                "crystal_cave",
                "knowledge_nexus",
                "molten_fort",
                "radiant_spire",
            ]
        ),
    ];
}

using System.Text.Json;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Kingdoms;

/// <summary>Kingdom page and ranking settings that were constants in code (S2-2).</summary>
public static class KingdomSettings
{
    public const string Group = "kingdom";
    public const string RankingGroup = "ranking";

    public static readonly SettingKey<int> BoardRowsShown = new("kingdom.board_rows_shown");
    public static readonly SettingKey<JsonElement> BoardGroups = new("kingdom.board_groups");
    public static readonly SettingKey<IReadOnlyList<int>> ConcentrationCutoffs = new("kingdom.concentration_cutoffs");
    public static readonly SettingKey<string> PowerBoardSlug = new("ranking.power_board_slug");
    public static readonly SettingKey<int> TopAlliancesShown = new("kingdom.top_alliances_shown");
    public static readonly SettingKey<int> TopPlayersShown = new("kingdom.top_players_shown");
    public static readonly SettingKey<IReadOnlyList<string>> CompositionParts = new("kingdom.composition_parts");
    public static readonly SettingKey<int> ConcentrationRingTop = new("kingdom.concentration_ring_top");
    public static readonly SettingKey<int> ListMinRows = new("kingdoms.list_min_rows");
    public static readonly SettingKey<int> ListCacheSeconds = new("kingdoms.list_cache_seconds");
    public static readonly SettingKey<string> GrowthBasis = new("kingdoms.growth_basis");

    /// <summary>The six parts of kingdom power the composition bar can show, in their default order.</summary>
    public static readonly IReadOnlyList<string> PowerParts = ["hero", "troop", "building", "research", "pet", "master"];

    private const string DefaultGroups = """
        [
          {"id":"alliances","titleKey":"Scout.Kingdom.Group.Alliances","tile":"gold","open":true,"slugs":["alliance_power","alliance_kills"]},
          {"id":"governors","titleKey":"Scout.Kingdom.Group.Governors","tile":"ember","open":true,"slugs":["personal_power","kills","troop_power","building_power","research_power","pet_power","master_power"]},
          {"id":"heroes","titleKey":"Scout.Kingdom.Group.Heroes","tile":"violet","open":false,"slugs":["single_hero","hero_total","hero_no_equip","hero_equip","gov_gear","gov_charm"]},
          {"id":"trials","titleKey":"Scout.Kingdom.Group.Trials","tile":"teal","open":false,"slugs":["town_center","rebel_conquest","island_prosperity","migrant_score","mystic_trial","coliseum","forest_of_life","crystal_cave","knowledge_nexus","molten_fort","radiant_spire"]}
        ]
        """;

    [SettingDefinitions]
    public static IEnumerable<SettingDef> Definitions { get; } =
    [
        SweepDefs.Int(BoardRowsShown.Key, 100, Group, 10, 100),
        SweepDefs.Json(BoardGroups.Key, JsonDocument.Parse(DefaultGroups).RootElement.Clone(), Group, v => Kingdoms.BoardGroups.Check((JsonElement)v)),
        SweepDefs.IntList(ConcentrationCutoffs.Key, [1, 10, 20], Group, 1, 100, SweepDefs.Ascending(1, 5)),
        SweepDefs.Int(TopAlliancesShown.Key, 5, Group, 3, 25),
        SweepDefs.Int(TopPlayersShown.Key, 10, Group, 3, 25),
        SweepDefs.TextList(CompositionParts.Key, PowerParts, Group, 1, 6, SweepDefs.OneOf(PowerParts)),
        SweepDefs.Int(ConcentrationRingTop.Key, 10, Group, 5, 50),
        SweepDefs.Int(ListMinRows.Key, 20, Group, 1, 500),
        SweepDefs.Int(ListCacheSeconds.Key, 300, Group, 30, 3600),
        SweepDefs.Text(
            GrowthBasis.Key,
            "snapshots",
            Group,
            16,
            v => (string)v is "snapshots" or "api" ? null : "Settings.Error.UnknownItem"
        ),
        SweepDefs.Text(
            PowerBoardSlug.Key,
            "personal_power",
            RankingGroup,
            40,
            v => LeaderboardCatalog.All.Any(b => b.Slug == (string)v && !b.IsAllianceBoard) ? null : "Settings.Error.UnknownBoard"
        ),
    ];
}

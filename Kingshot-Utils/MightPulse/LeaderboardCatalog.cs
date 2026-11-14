namespace Kingshot_Utils.MightPulse;

public record LeaderboardInfo(string Slug, bool IsAllianceBoard);

/// <summary>The 26 boards in the order the API returns them (verified against a recorded kingdom_boards response).</summary>
public static class LeaderboardCatalog
{
    public static readonly IReadOnlyList<LeaderboardInfo> All =
    [
        new("alliance_power", true),
        new("alliance_kills", true),
        new("personal_power", false),
        new("kills", false),
        new("town_center", false),
        new("rebel_conquest", false),
        new("single_hero", false),
        new("hero_total", false),
        new("troop_power", false),
        new("building_power", false),
        new("research_power", false),
        new("hero_no_equip", false),
        new("hero_equip", false),
        new("gov_gear", false),
        new("gov_charm", false),
        new("pet_power", false),
        new("island_prosperity", false),
        new("migrant_score", false),
        new("mystic_trial", false),
        new("coliseum", false),
        new("forest_of_life", false),
        new("crystal_cave", false),
        new("knowledge_nexus", false),
        new("molten_fort", false),
        new("radiant_spire", false),
        new("master_power", false),
    ];

    // The API's numeric board types for All, in the same order (17, 27 and 28 are not used).
    private static readonly int[] RankTypes =
    [
        1,
        2,
        3,
        4,
        5,
        6,
        7,
        8,
        9,
        10,
        11,
        12,
        13,
        14,
        15,
        16,
        18,
        19,
        20,
        21,
        22,
        23,
        24,
        25,
        26,
        29,
    ];

    /// <summary>The board slug for a player leaderboard entry's <c>rank_type</c>, or null when unknown.</summary>
    public static string? SlugForRankType(int? rankType)
    {
        if (rankType is not { } t)
            return null;
        var i = Array.IndexOf(RankTypes, t);
        return i >= 0 ? All[i].Slug : null;
    }
}

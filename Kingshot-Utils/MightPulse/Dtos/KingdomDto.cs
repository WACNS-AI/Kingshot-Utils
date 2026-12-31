namespace Kingshot_Utils.MightPulse.Dtos;

/// <summary>GET /kingdoms?page=&amp;size= : ok, count, filtered, page, size, pages, q, kingdoms[].</summary>
public record KingdomPage
{
    public bool? Ok { get; init; }
    public int? Count { get; init; }
    public int? Filtered { get; init; }
    public int? Page { get; init; }
    public int? Size { get; init; }
    public int? Pages { get; init; }
    public string? Q { get; init; }
    public IReadOnlyList<KingdomDto>? Kingdoms { get; init; }
}

/// <summary>
/// GET /kingdoms/{kid}?include=boards : ok, kid, fresh, kingdom (a <see cref="KingdomDto"/>), boards[].
/// </summary>
public record KingdomDetailDto
{
    public bool? Ok { get; init; }
    public long? Kid { get; init; }
    public bool? Fresh { get; init; }
    public KingdomDto? Kingdom { get; init; }
    public IReadOnlyList<RankBoardDto>? Boards { get; init; }
}

/// <summary>Kingdom stats. Name is null for kingdoms without one. API aliases (science_power etc.) are not mapped twice.</summary>
public record KingdomDto
{
    public long? Kid { get; init; }
    public string? Name { get; init; }
    public string? BannerUrl { get; init; }
    public long? PlayerCount { get; init; }
    public long? Located { get; init; }
    public long? ActivePlayers { get; init; }
    // The snake-case policy writes a name with a digit without its underscore (Active7d -> "active7d"), so these carry the API's names.
    [System.Text.Json.Serialization.JsonPropertyName("active_7d")]
    public long? Active7d { get; init; }
    [System.Text.Json.Serialization.JsonPropertyName("active_14d")]
    public long? Active14d { get; init; }
    [System.Text.Json.Serialization.JsonPropertyName("active_30d")]
    public long? Active30d { get; init; }
    public long? AllianceCount { get; init; }
    public long? GovPower { get; init; }
    public long? AlliancePower { get; init; }
    public long? AllianceKills { get; init; }
    public long? Kills { get; init; }
    public long? HeroPower { get; init; }
    public long? SingleHeroPower { get; init; }
    public long? HeroTotal { get; init; }
    public long? TroopPower { get; init; }
    public long? BuildingPower { get; init; }
    public long? ResearchPower { get; init; }
    public long? HeroNoEquip { get; init; }
    public long? HeroEquip { get; init; }
    public long? GovernorGearPower { get; init; }
    public long? GovernorCharmPower { get; init; }
    public long? PetPower { get; init; }
    public long? IslandProsperity { get; init; }
    public long? MigrantScore { get; init; }
    public long? MysticTrial { get; init; }
    public long? MasterPower { get; init; }
    [System.Text.Json.Serialization.JsonPropertyName("power_gain_7d")]
    public long? PowerGain7d { get; init; }
    [System.Text.Json.Serialization.JsonPropertyName("tc_pushers_7d")]
    public long? TcPushers7d { get; init; }
    public long? AgeDays { get; init; }
    public string? OpenedOn { get; init; }
    public long? Power { get; init; }
    public long? AvgPower { get; init; }
    public int? PowerRank { get; init; }
    public int? ActivityRank { get; init; }
    public string? Health { get; init; }
    public bool? StatsPending { get; init; }
    public IReadOnlyList<BoardTotalDto>? BoardTotals { get; init; }
}

public record BoardTotalDto
{
    public int? Type { get; init; }
    public string? Key { get; init; }
    public string? Label { get; init; }
    public long? Total { get; init; }
}

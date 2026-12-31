using System.Text.Json;
using System.Text.Json.Serialization;

namespace Kingshot_Utils.MightPulse.Dtos;

/// <summary>
/// Real shape of GET /players/{id}: an envelope with <c>uid, governor_id, id_type, include</c> at the top level,
/// the base stats NESTED under <c>player</c>, and <c>heroes</c>, <c>ranks</c>, <c>gov_gear</c> as siblings of it.
/// The convenience properties below read through <see cref="Player"/> so callers can use p.NickName directly.
/// Deliberately omitted (never shown as activity): online, last_active_at, last_login.
/// </summary>
public record PlayerDto : Envelope
{
    public long? Uid { get; init; }
    public long? GovernorId { get; init; }
    public string? IdType { get; init; }
    public IReadOnlyList<string>? Include { get; init; }
    public PlayerBaseDto? Player { get; init; }
    public IReadOnlyList<HeroDto>? Heroes { get; init; }
    public PlayerRanksDto? Ranks { get; init; }
    public GovGearDto? GovGear { get; init; }

    /// <summary>The <c>troops</c> block, kept raw (see <see cref="TroopsDto"/>).</summary>
    public TroopsDto? Troops { get; init; }

    [JsonIgnore]
    public string? NickName => Player?.NickName;

    [JsonIgnore]
    public long? Kid => Player?.Kid;

    [JsonIgnore]
    public long? Power => Player?.Power;

    [JsonIgnore]
    public long? Kills => Player?.Kills;

    [JsonIgnore]
    public int? TownCenterLevel => Player?.TownCenterLevel;

    [JsonIgnore]
    public string? AvatarUrl => Player?.AvatarUrl;

    [JsonIgnore]
    public PlayerAllianceDto? Alliance => Player?.Alliance;
}

public record PlayerBaseDto
{
    public long? Uid { get; init; }
    public long? GovernorId { get; init; }
    public long? Fid { get; init; }
    public string? NickName { get; init; }
    public long? Kid { get; init; }
    public long? Power { get; init; }
    public int? TownCenterLevel { get; init; }
    public int? Vip { get; init; }
    public int? X { get; init; }
    public int? Y { get; init; }
    public long? Kills { get; init; }
    public int? Office { get; init; }
    public string? AvatarUrl { get; init; }
    public PlayerAllianceDto? Alliance { get; init; }
    public long? ShieldEndtime { get; init; }
    public long? BurnEndtime { get; init; }
    public string? Language { get; init; }
}

public record PlayerAllianceDto
{
    public long? Aid { get; init; }
    public string? Abbr { get; init; }
    public string? Name { get; init; }
    public int? Rank { get; init; }
    public string? RankLabel { get; init; }
    public long? Power { get; init; }
    public int? Count { get; init; }
    public string? FlagUrl { get; init; }
    public string? LeaderName { get; init; }
}

public record HeroDto
{
    public long? Id { get; init; }
    public string? Name { get; init; }
    public int? Level { get; init; }
    public int? Star { get; init; }
    public int? Stars { get; init; }
    public string? StarLabel { get; init; }
    public int? Quality { get; init; }
    public long? Power { get; init; }
    public string? Icon { get; init; }
    public int? Position { get; init; }
    public IReadOnlyList<HeroSkillDto>? SkillLevels { get; init; }
    public int? ExclusiveGearLevel { get; init; }
    public HeroExclusiveGearDto? ExclusiveGear { get; init; }
    public IReadOnlyList<HeroGearDto>? Gear { get; init; }
}

public record HeroSkillDto
{
    public long? Id { get; init; }
    public int? Level { get; init; }
}

public record HeroExclusiveGearDto
{
    public long? Id { get; init; }
    public string? Name { get; init; }
    public int? Level { get; init; }
    public string? Slot { get; init; }
    public long? AtkRatio { get; init; }
    public long? HpRatio { get; init; }
    public long? DefRatio { get; init; }
    public long? PowerRatio { get; init; }
    public long? SlgSkillId { get; init; }
    public long? PveSkillId { get; init; }
    public IReadOnlyList<GearAttributeDto>? SlgAttr { get; init; }
}

public record GearAttributeDto
{
    public long? Id { get; init; }
    public long? Value { get; init; }
    public string? Label { get; init; }
}

public record HeroGearDto
{
    public long? Eid { get; init; }
    public int? Sid { get; init; }
    public string? Slot { get; init; }
    public string? Name { get; init; }
    public int? EnhancementLevel { get; init; }
    public int? RefineLevel { get; init; }
    public int? GearLevel { get; init; }
    public int? Quality { get; init; }
    public string? QualityKey { get; init; }
    public string? QualityLabel { get; init; }
    public bool? Red { get; init; }
    public int? Troop { get; init; }
    public string? TroopLabel { get; init; }
}

public record PlayerRanksDto
{
    public long? Power { get; init; }
    public int? PowerRank { get; init; }
    public long? Kills { get; init; }
    public int? KillsRank { get; init; }
    public int? TownCenterLevel { get; init; }
    public int? TownCenterRank { get; init; }
    public long? MigrantScore { get; init; }
    public int? MigrantRank { get; init; }
    public long? MysticTrial { get; init; }
    public int? MysticRank { get; init; }
    public IReadOnlyList<PlayerLeaderboardEntryDto>? Leaderboards { get; init; }
}

public record PlayerLeaderboardEntryDto
{
    public string? Name { get; init; }
    public long? Value { get; init; }
    public string? ValueLabel { get; init; }
    public int? KingdomRank { get; init; }
    public string? KingdomRankLabel { get; init; }
    public int? RankType { get; init; }
}

/// <summary>
/// gov_gear is <c>{hidden, message, items}</c>. Only the hidden form (items: []) was recorded, so item
/// contents are kept as raw JSON until a visible sample is seen.
/// </summary>
public record GovGearDto
{
    public bool? Hidden { get; init; }
    public string? Message { get; init; }
    public IReadOnlyList<JsonElement>? Items { get; init; }
}

/// <summary>
/// GET /players?ids=. Top-level keys: ok, id_type, include, requested, count, players[] (each a full
/// <see cref="PlayerDto"/>), not_found[], pending[], failed[], refresh (an OBJECT here, {"queued":n}, unlike
/// the string on a single player), retry_after. Therefore this is not an <see cref="Envelope"/>.
/// not_found: no such player. pending: new players still being looked up, call again after retry_after. failed: not looked up this
/// time. Every ID asked for costs one request.
/// </summary>
public record PlayersBatchDto
{
    public bool? Ok { get; init; }
    public string? IdType { get; init; }
    public IReadOnlyList<string>? Include { get; init; }
    public int? Requested { get; init; }
    public int? Count { get; init; }
    public IReadOnlyList<PlayerDto>? Players { get; init; }
    public IReadOnlyList<JsonElement>? NotFound { get; init; }
    public IReadOnlyList<JsonElement>? Pending { get; init; }
    public IReadOnlyList<JsonElement>? Failed { get; init; }
    public JsonElement? Refresh { get; init; }
    public int? RetryAfter { get; init; }

    /// <summary>The IDs in one of the lists above, as text. The docs show no example, so numbers, texts and objects naming the ID are read.</summary>
    public static IReadOnlySet<string> IdsOf(IReadOnlyList<JsonElement>? list)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in list ?? [])
        {
            var id = item.ValueKind == JsonValueKind.Object
                ? item.TryGetProperty("governor_id", out var governor) ? governor
                    : item.TryGetProperty("id", out var plain) ? plain
                    : default
                : item;
            if (id.ValueKind is JsonValueKind.Number or JsonValueKind.String)
                ids.Add(id.ToString());
        }

        return ids;
    }
}

namespace Kingshot_Utils.MightPulse.Dtos;

/// <summary>
/// GET /kingdoms/{kid}/ranks?board=slug : ok, kid, limit, boards[] (one element) and board (the same board again).
/// </summary>
public record RanksDto
{
    public bool? Ok { get; init; }
    public long? Kid { get; init; }
    public int? Limit { get; init; }
    public IReadOnlyList<RankBoardDto>? Boards { get; init; }
    public RankBoardDto? Board { get; init; }
}

/// <summary>Kind is "alliance" or "player". CapturedAt is a Unix epoch in fractional seconds.</summary>
public record RankBoardDto
{
    public int? Type { get; init; }
    public string? Key { get; init; }
    public string? Name { get; init; }
    public int? Limit { get; init; }
    public int? Count { get; init; }
    public double? CapturedAt { get; init; }
    public string? Kind { get; init; }
    public IReadOnlyList<RankRowDto>? Rows { get; init; }
}

/// <summary>Alliance rows carry aid/abbr/name/leader_name/member_count/flag_url; player rows carry uid/governor_id/nick_name/alliance_abbr/avatar_url.</summary>
public record RankRowDto
{
    public long? Aid { get; init; }
    public string? Abbr { get; init; }
    public string? Name { get; init; }
    public long? Uid { get; init; }
    public long? GovernorId { get; init; }
    public string? NickName { get; init; }
    public long Score { get; init; }
    public int Rank { get; init; }
    public long? Kid { get; init; }
    public string? LeaderName { get; init; }
    public int? MemberCount { get; init; }
    public string? FlagUrl { get; init; }
    public string? AllianceAbbr { get; init; }
    public string? AvatarUrl { get; init; }
}

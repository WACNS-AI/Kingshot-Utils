using System.Text.Json.Serialization;

namespace Kingshot_Utils.MightPulse.Dtos;

/// <summary>
/// Real shape of GET /alliances/{kid}/{tag}: envelope + <c>aid, kid, tag, include</c>, info NESTED under
/// <c>alliance</c>, and the roster returned under the top-level key <c>members</c> (there is no "roster" key),
/// plus <c>member_count</c>. With include=info,roster the member rows are the light roster form.
/// <see cref="Roster"/> is an alias of <see cref="Members"/>. members_base/members_full shapes were not recorded.
/// </summary>
public record AllianceDto : Envelope
{
    public long? Aid { get; init; }
    public long? Kid { get; init; }
    public string? Tag { get; init; }
    public IReadOnlyList<string>? Include { get; init; }

    [JsonPropertyName("alliance")]
    public AllianceInfoDto? Info { get; init; }
    public IReadOnlyList<RosterMemberDto>? Members { get; init; }
    public int? MemberCount { get; init; }

    [JsonIgnore]
    public IReadOnlyList<RosterMemberDto>? Roster => Members;
}

public record AllianceInfoDto
{
    public long? Aid { get; init; }
    public string? Name { get; init; }
    public string? Abbr { get; init; }
    public long? Kid { get; init; }
    public long? Power { get; init; }
    public int? Count { get; init; }
    public string? LeaderName { get; init; }
    public long? LeaderUid { get; init; }
    public long? LeaderGovernorId { get; init; }
    public string? FlagUrl { get; init; }
    public int? PowerRank { get; init; }
    public string? Permalink { get; init; }
}

public record RosterMemberDto
{
    public long? Uid { get; init; }
    public long? GovernorId { get; init; }
    public long? Fid { get; init; }
    public string? NickName { get; init; }
    public long? Power { get; init; }
    public int? TownCenterLevel { get; init; }
    public long? Kills { get; init; }
    public int? AllianceRank { get; init; }
    public string? AllianceRankLabel { get; init; }
    public long? Kid { get; init; }
    public string? AvatarUrl { get; init; }
}

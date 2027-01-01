using System.Text.Json;
using System.Text.Json.Serialization;

namespace Kingshot_Utils.MightPulse.Dtos;

/// <summary>GET /transfers : every recorded transfer with its groups. Times are Unix seconds.</summary>
public record TransferIndexDto
{
    public bool? Ok { get; init; }
    public int? Count { get; init; }
    public IReadOnlyList<TransferMonthDto>? Transfers { get; init; }

    /// <summary>Fields the API sent that this record does not name.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; init; }
}

public record TransferMonthDto
{
    public string? Month { get; init; }
    public string? Name { get; init; }
    public double? StartsAt { get; init; }
    public double? EndsAt { get; init; }
    public bool? Live { get; init; }
    public IReadOnlyList<TransferGroupRefDto>? Groups { get; init; }
    public double? UpdatedAt { get; init; }

    /// <summary>Fields the API sent that this record does not name.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; init; }
}

/// <summary>A transfer group: the kingdoms players could move between. The numbers change with every transfer.</summary>
public record TransferGroupRefDto
{
    public int? Group { get; init; }
    public int? FirstKingdom { get; init; }
    public int? LastKingdom { get; init; }

    /// <summary>Fields the API sent that this record does not name.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; init; }
}

/// <summary>GET /transfers/{month}/groups/{n} : everyone who moved in one group, strongest first.</summary>
public record TransferGroupDto
{
    public bool? Ok { get; init; }
    public string? Month { get; init; }
    public string? Name { get; init; }
    public double? StartsAt { get; init; }
    public double? EndsAt { get; init; }
    public bool? Live { get; init; }
    public TransferGroupRefDto? Group { get; init; }
    public double? UpdatedAt { get; init; }
    public int? Count { get; init; }
    public long? Power { get; init; }
    public IReadOnlyList<TransferMoveDto>? Transfers { get; init; }

    /// <summary>Fields the API sent that this record does not name.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; init; }
}

/// <summary>GET /kingdoms/{kid}/transfers/{month} : who moved into and out of one kingdom.</summary>
public record KingdomTransfersDto
{
    public bool? Ok { get; init; }
    public long? Kid { get; init; }
    public string? Month { get; init; }
    public string? Name { get; init; }
    public double? StartsAt { get; init; }
    public double? EndsAt { get; init; }
    public bool? Live { get; init; }
    public TransferGroupRefDto? Group { get; init; }
    public double? UpdatedAt { get; init; }
    public TransferTotalsDto? Totals { get; init; }
    public IReadOnlyList<TransferMoveDto>? In { get; init; }
    public IReadOnlyList<TransferMoveDto>? Out { get; init; }

    /// <summary>Fields the API sent that this record does not name.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; init; }
}

public record TransferTotalsDto
{
    public int? In { get; init; }
    public int? Out { get; init; }
    public int? Net { get; init; }
    public long? PowerIn { get; init; }
    public long? PowerOut { get; init; }

    /// <summary>Fields the API sent that this record does not name.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; init; }
}

/// <summary>
/// One player who moved. Power and Town Center are from the time of the move, name and alliance are current. <c>seen_at</c> is when the
/// move was noticed. Group reads have no <c>avatar_url</c>.
/// </summary>
public record TransferMoveDto
{
    public long? Uid { get; init; }
    public long? GovernorId { get; init; }
    public string? NickName { get; init; }
    public string? AllianceAbbr { get; init; }
    public long? Power { get; init; }
    public int? TownCenterLevel { get; init; }
    public int? FromKingdom { get; init; }
    public int? ToKingdom { get; init; }
    public double? SeenAt { get; init; }
    public string? AvatarUrl { get; init; }

    /// <summary>Fields the API sent that this record does not name.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; init; }
}

namespace Kingshot_Utils.MightPulse.Dtos;

/// <summary>GET /usage : ok, mighty, minute{...}, daily{...}.</summary>
public record UsageDto
{
    public bool? Ok { get; init; }
    public bool? Mighty { get; init; }
    public UsageWindowDto? Minute { get; init; }
    public UsageWindowDto? Daily { get; init; }
}

public record UsageWindowDto
{
    public int? Limit { get; init; }
    public int? Used { get; init; }
    public int? Remaining { get; init; }
    public DateTimeOffset? ResetsAt { get; init; }
}

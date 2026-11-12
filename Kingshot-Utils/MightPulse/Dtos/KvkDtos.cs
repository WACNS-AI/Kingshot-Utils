namespace Kingshot_Utils.MightPulse.Dtos;

/// <summary>GET /kingdoms/{kid}/events : ok, kid, date, count, categories[{name, events[]}].</summary>
public record KingdomEventsDto
{
    public bool? Ok { get; init; }
    public long? Kid { get; init; }
    public string? Date { get; init; }
    public int? Count { get; init; }
    public IReadOnlyList<EventCategoryDto>? Categories { get; init; }
}

public record EventCategoryDto
{
    public string? Name { get; init; }
    public IReadOnlyList<KingdomEventDto>? Events { get; init; }
}

/// <summary><c>when</c> is a display string; begin_ts/end_ts are Unix seconds.</summary>
public record KingdomEventDto
{
    public string? Name { get; init; }
    public string? Category { get; init; }
    public string? When { get; init; }
    public long? BeginTs { get; init; }
    public long? EndTs { get; init; }
}

/// <summary>GET /kingdoms/{kid}/kvk : ok, season, stage, bye, kingdom{kid,name}, opponent{kid,name}, previous_season.</summary>
public record KvkDto
{
    public bool? Ok { get; init; }
    public int? Season { get; init; }
    public string? Stage { get; init; }
    public bool? Bye { get; init; }
    public KvkPairDto? Kingdom { get; init; }
    public KvkPairDto? Opponent { get; init; }
    public int? PreviousSeason { get; init; }
}

public record KvkPairDto
{
    public long? Kid { get; init; }
    public string? Name { get; init; }
}

/// <summary>GET /kingdoms/{kid}/kvk/scores : here kingdom/opponent are plain kids (numbers), unlike /kvk.</summary>
public record KvkScoresDto
{
    public bool? Ok { get; init; }
    public int? Season { get; init; }
    public string? Stage { get; init; }
    public long? Kingdom { get; init; }
    public long? Opponent { get; init; }
    public long? Score { get; init; }
    public long? OpponentScore { get; init; }
    public DateTimeOffset? UpdatedAt { get; init; }
    public IReadOnlyList<KvkDayScoreDto>? Days { get; init; }
}

public record KvkDayScoreDto
{
    public int? Day { get; init; }
    public string? Name { get; init; }
    public string? Status { get; init; }
    public long? KingdomScore { get; init; }
    public long? OpponentScore { get; init; }
    public long? BeginTs { get; init; }
    public long? EndTs { get; init; }
}

/// <summary>GET /kvk/matchups : ok, season, stage, count, matchups[].</summary>
public record KvkMatchupsDto
{
    public bool? Ok { get; init; }
    public int? Season { get; init; }
    public string? Stage { get; init; }
    public int? Count { get; init; }
    public IReadOnlyList<KvkMatchupDto>? Matchups { get; init; }
}

public record KvkMatchupDto
{
    public long? Kingdom { get; init; }
    public string? KingdomName { get; init; }
    public long? Opponent { get; init; }
    public string? OpponentName { get; init; }
}

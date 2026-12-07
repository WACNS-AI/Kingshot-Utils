namespace Kingshot_Utils.Features.Players;

/// <summary>A player profile. Every stat is nullable: null renders as "not available", never as 0.</summary>
public sealed record PlayerProfileVm
{
    public required string GovernorId { get; init; }

    /// <summary>The player's stable id (history follows it); null when the API did not send it.</summary>
    public long? Uid { get; init; }
    public string? NickName { get; init; }
    public long? Kid { get; init; }
    public string? AvatarUrl { get; init; }
    public PlayerAllianceVm? Alliance { get; init; }
    public long? Power { get; init; }
    public long? Kills { get; init; }
    public int? TownCenterLevel { get; init; }
    public int? Vip { get; init; }
    public int? X { get; init; }
    public int? Y { get; init; }

    /// <summary>Shield or burn at the stored copy's time; null when the visitor may not see it.</summary>
    public Kingshot_Utils.Features.Sensitive.ShieldState? Shield { get; init; }

    public IReadOnlyList<PlayerRankRowVm> Ranks { get; init; } = [];
    public IReadOnlyList<HeroVm> Heroes { get; init; } = [];

    /// <summary>Null when the API sent no governor gear block.</summary>
    public GovGearVm? GovGear { get; init; }
}

public sealed record PlayerAllianceVm(string Tag, string? Name, string? RankLabel);

/// <summary>One kingdom leaderboard the player is on. <see cref="BoardSlug"/> is null for a board type the site doesn't know.</summary>
public sealed record PlayerRankRowVm(string? BoardSlug, string? ApiName, long? Value, string? ValueLabel, int? KingdomRank);

public sealed record HeroVm(
    string? Name,
    string? IconUrl,
    int? Level,
    int? Stars,
    IReadOnlyList<int?> SkillLevels,
    ExclusiveGearVm? ExclusiveGear,
    IReadOnlyList<HeroGearVm> Gear
);

public sealed record ExclusiveGearVm(string? Name, int? Level);

public sealed record HeroGearVm(string? Slot, string? Name, int? EnhancementLevel, int? RefineLevel, string? QualityLabel, bool Red);

public sealed record GovGearVm(bool Hidden, IReadOnlyList<GovGearItemVm> Items);

public sealed record GovGearItemVm(string? Name, string? Slot, int? Level, string? QualityLabel);

/// <summary>Side-by-side comparison of up to 50 players from one batch call.</summary>
public sealed record PlayerCompareVm(
    IReadOnlyList<PlayerCompareRowVm> Rows,
    IReadOnlyList<string> NotFound,
    IReadOnlyList<string> Pending,
    IReadOnlyList<string> Failed,
    long? TotalPower,
    long? TotalKills
);

public sealed record PlayerCompareRowVm(
    string GovernorId,
    string? NickName,
    long? Kid,
    string? AllianceTag,
    string? AllianceName,
    long? Power,
    long? Kills,
    int? TownCenterLevel,
    int? PowerRank,
    int? KillsRank
);

/// <summary>The /players page: lookup and compare forms, each echoing its input when it failed validation.</summary>
public sealed record PlayersIndexVm
{
    public string? LookupInput { get; init; }
    public bool LookupInvalid { get; init; }
    public string? CompareInput { get; init; }
    public bool CompareInvalid { get; init; }
}

/// <summary>The profile page. A gate is null when the visitor may see that part; X/Y, Shield and Heroes/GovGear are already removed from the model when it is not.</summary>
public sealed record PlayerProfilePageVm(string GovernorId, PageResult<PlayerProfileVm> Page)
{
    public Kingshot_Utils.Features.Access.FeatureGate? LocationGate { get; init; }

    public Kingshot_Utils.Features.Access.FeatureGate? ShieldGate { get; init; }

    public Kingshot_Utils.Features.Access.FeatureGate? HeroesGate { get; init; }

    /// <summary>Whether the avatar links to its original image (the thumbnail itself is always shown).</summary>
    public bool FullImageAllowed { get; init; }

    /// <summary>True when the history fold was asked for (?open=history); its query runs only then.</summary>
    public bool OpenHistory { get; init; }
}

public sealed record PlayerCompareRequestVm(IReadOnlyList<string> Ids, string? RawInput, PageResult<PlayerCompareVm> Page);

/// <summary>Model of Views/Players/_LookupForm: the entered text and whether it failed validation.</summary>
public sealed record LookupFormVm(string? Input = null, bool Invalid = false);

/// <summary>The player name search page: the text, its matches (best first) and whether the text was too short to search.</summary>
public sealed record PlayerSearchVm(
    string Query,
    Kingshot_Utils.Paging.Paged<Kingshot_Utils.Search.PlayerHit> Hits,
    bool TooShort,
    int MinChars,
    int MaxResults
);

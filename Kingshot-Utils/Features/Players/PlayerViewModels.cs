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

    /// <summary>The kingdom office id the API sent; the page names it from the office game table.</summary>
    public int? Office { get; init; }

    /// <summary>The language code the API sent (shown as a chip).</summary>
    public string? Language { get; init; }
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
)
{
    /// <summary>The hero's power; null when the API sent none (the lineup sorts it last and shows "Not available").</summary>
    public long? Power { get; init; }

    /// <summary>Quality tier 1 to 5 from the API; null when unknown (the game-art ring then falls back to the heroes table).</summary>
    public int? Quality { get; init; }

    /// <summary>The API's own icon link (not our /img copy): the first source for the portrait.</summary>
    public string? SourceIconUrl { get; init; }

    /// <summary>True when this hero's detail card starts open (a lineup link, <c>?hero=n</c>).</summary>
    public bool Open { get; init; }

    /// <summary>The anchor of the detail card (<c>hero-n</c>).</summary>
    public string? Anchor { get; init; }
}

public sealed record ExclusiveGearVm(string? Name, int? Level);

public sealed record HeroGearVm(string? Slot, string? Name, int? EnhancementLevel, int? RefineLevel, string? QualityLabel, bool Red)
{
    /// <summary>Quality tier 1 to 5 of the piece; null when unknown.</summary>
    public int? Quality { get; init; }
}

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

/// <summary>The profile page. A gate is null when the visitor may see that part; X/Y, Shield and Heroes/GovGear are already removed from the model when it is not.</summary>
public sealed record PlayerProfilePageVm(string GovernorId, PageResult<PlayerProfileVm> Page)
{
    public Kingshot_Utils.Features.Access.FeatureGate? LocationGate { get; init; }

    public Kingshot_Utils.Features.Access.FeatureGate? ShieldGate { get; init; }

    public Kingshot_Utils.Features.Access.FeatureGate? HeroesGate { get; init; }

    /// <summary>Whether the avatar links to its original image (the thumbnail itself is always shown).</summary>
    public bool FullImageAllowed { get; init; }

    /// <summary>What the profile adds to the live read: verdicts, rank chips, lineup, badges, chart, feed (spec S4-d). Empty parts hide themselves.</summary>
    public Kingshot_Utils.Features.Intel.Profile.ProfileExtrasVm Extras { get; init; } = new();

    /// <summary>Whether the visitor may see the history chart (feature <c>history.view</c>).</summary>
    public bool HistoryAllowed { get; init; }

    /// <summary>The notice shown in place of the history section when <c>history.view</c> is gated for this visitor (null when allowed or off).</summary>
    public Kingshot_Utils.Features.Access.FeatureGate? HistoryGate { get; init; }
}

public sealed record PlayerCompareRequestVm(IReadOnlyList<string> Ids, string? RawInput, PageResult<PlayerCompareVm> Page);

/// <summary>Model of the compare form (Views/Players/_CompareForm): the entered text and whether it failed validation.</summary>
public sealed record LookupFormVm(string? Input = null, bool Invalid = false);

/// <summary>The older rows of a player change feed (the Show more page).</summary>
public sealed record PlayerChangesPageVm(string GovernorId, Kingshot_Utils.Features.Intel.Profile.ChangeFeedVm Feed);

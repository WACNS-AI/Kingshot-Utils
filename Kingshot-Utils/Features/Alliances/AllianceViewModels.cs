using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Alliances;

/// <summary>One roster row. Stats are nullable: null renders as "not available", never as 0.</summary>
public sealed record AllianceMemberVm(
    string GovernorId,
    string? NickName,
    long? Power,
    int? TownCenterLevel,
    long? Kills,
    int? AllianceRank,
    string? AllianceRankLabel,
    string? AvatarUrl
);

/// <summary>An alliance with its roster. <see cref="Tag"/> is the tag as the game spells it (case kept).</summary>
public sealed record AllianceDetailsVm
{
    public int Kid { get; init; }
    public required string Tag { get; init; }
    public long? Aid { get; init; }
    public string? Name { get; init; }
    public long? Power { get; init; }
    public int? MemberCount { get; init; }
    public string? LeaderName { get; init; }
    public string? LeaderGovernorId { get; init; }
    public string? FlagUrl { get; init; }
    public int? PowerRank { get; init; }

    /// <summary>1..7 wool colour, see <see cref="AllianceColour"/>.</summary>
    public int ColourIndex { get; init; } = 1;

    public IReadOnlyList<AllianceMemberVm> Roster { get; init; } = [];
}

/// <summary>Everything the compare page shows for one side, computed from the roster.</summary>
public sealed record AllianceSideVm
{
    public int Kid { get; init; }
    public required string Tag { get; init; }
    public long? Aid { get; init; }
    public string? Name { get; init; }
    public string? FlagUrl { get; init; }
    public int ColourIndex { get; init; } = 1;

    /// <summary>Roster size.</summary>
    public int MemberCount { get; init; }

    public long? TotalPower { get; init; }

    /// <summary>Total over members with a known power, rounded to a whole number.</summary>
    public long? AveragePower { get; init; }

    public long? MaxPower { get; init; }

    /// <summary>Members per Town Center bucket, keyed by the bucket labels of <see cref="AllianceCompareVm.TcBucketLabels"/>.</summary>
    public IReadOnlyDictionary<string, int> TcBuckets { get; init; } = new Dictionary<string, int>();

    /// <summary>Ten counts: band i holds members whose power is in [i*10%, (i+1)*10%) of this alliance's max.</summary>
    public IReadOnlyList<int> PowerBands { get; init; } = [];
}

/// <param name="SplitPercentForA">A's share of the two combined powers (0 to 100); null unless both totals are known and above 0.</param>
public sealed record AllianceCompareVm(AllianceSideVm A, AllianceSideVm B, double? SplitPercentForA = null)
{
    /// <summary>The Town Center bucket labels in display order (the keys of each side's <see cref="AllianceSideVm.TcBuckets"/>).</summary>
    public IReadOnlyList<string> TcBucketLabels { get; init; } = AllianceCompare.TcBucketLabels();

    /// <summary>How many power bands each side's <see cref="AllianceSideVm.PowerBands"/> has.</summary>
    public int PowerBandCount { get; init; } = AllianceSettings.PowerBandCount.DefaultOf();
}

/// <summary>The route parameters of a details page.</summary>
/// <param name="RemovedIds">Governor IDs on the removal list: their roster rows stay (totals) but show no name or link.</param>
public sealed record AllianceDetailsPageVm(
    int Kid,
    string Tag,
    PageResult<AllianceDetailsVm> Page,
    bool FullImageAllowed = false,
    IReadOnlySet<string>? RemovedIds = null,
    /// <summary>The one page of the roster shown, sorted; null when there is no alliance to show.</summary>
    Kingshot_Utils.Paging.Paged<AllianceMemberVm>? Members = null,
    RosterSort Sort = RosterSort.Power,
    bool Descending = true,
    /// <summary>True when the history fold was asked for (?open=history); its query runs only then.</summary>
    bool OpenHistory = false
) : Kingshot_Utils.Features.Entry.IRememberVisit
{
    public int? RememberKid => Page.Model is null ? null : Kid;
    public (int Kid, string Tag)? RememberAlliance => Page.Model is null ? null : (Kid, Tag);

    public bool IsRemoved(string? governorId) => governorId is not null && RemovedIds?.Contains(governorId) == true;
}

/// <summary>The inputs of a compare page.</summary>
public sealed record AllianceComparePageVm(string A, string B, PageResult<AllianceCompareVm> Page);

/// <summary>Index page state: the entered values and which form failed validation.</summary>
public sealed record AlliancesIndexVm
{
    public string? Kid { get; init; }
    public string? Tag { get; init; }
    public bool LookupInvalid { get; init; }
    public string? CompareA { get; init; }
    public string? CompareB { get; init; }
    public bool CompareInvalid { get; init; }
}

/// <summary>The alliance name/tag search page.</summary>
public sealed record AllianceSearchVm(
    string Query,
    Kingshot_Utils.Paging.Paged<Kingshot_Utils.Search.AllianceHit> Hits,
    bool Empty,
    int MaxResults
);

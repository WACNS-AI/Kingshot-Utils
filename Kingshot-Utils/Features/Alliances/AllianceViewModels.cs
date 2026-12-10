using Kingshot_Utils.Features.Alliances.Roster;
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
    string? AvatarUrl,
    /// <summary>Power change over 7 days from the stored history; null (not 0) when there is no baseline.</summary>
    long? Delta7 = null,
    /// <summary>The same change as a percent of the baseline; null with <see cref="Delta7"/>.</summary>
    double? Delta7Pct = null,
    /// <summary>The best troop tier stored for the member; null when none is stored or the visitor may not see tiers.</summary>
    int? BestTier = null,
    bool Joined = false,
    bool IsNew = false,
    /// <summary>Quiet per the stored history; always false for a visitor who may not see the quiet list.</summary>
    bool Quiet = false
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

    /// <summary>The tab shown (<see cref="AllianceTabs"/>); the roster by default.</summary>
    public string Tab { get; init; } = AllianceTabs.Roster;

    /// <summary>The tabs this visitor may open, in display order: gated tabs whose feature is hidden are left out.</summary>
    public IReadOnlyList<AllianceTabDef> VisibleTabs { get; init; } = [];

    /// <summary>The roster's filters and sort as parsed (and gated for this visitor).</summary>
    public RosterQuery Query { get; init; } = RosterQuery.Default;

    /// <summary>The filtered roster in order with the bar scale, for the roster tab.</summary>
    public RosterView? RosterView { get; init; }

    /// <summary>The roster with its extras, the pulse strip and the quiet count.</summary>
    public AllianceToolData? Tool { get; init; }

    public RosterAccess Access { get; init; } = new(false, false, false);

    public AllianceOptions Options { get; init; } = AllianceOptions.From(null);

    /// <summary>True when the roster CSV may be downloaded by this visitor.</summary>
    public bool ExportAllowed { get; init; }

    /// <summary>True when the player compare is not hidden for this visitor: only then does the roster draw its pick boxes and the selection bar.</summary>
    public bool PickCompareAllowed { get; init; }

    public QuietTab? QuietTab { get; init; }
    public GrowthTab? GrowthTab { get; init; }
    public ChangesTab? ChangesTab { get; init; }
    public HistoryTab? HistoryTab { get; init; }

    /// <summary>The notice shown in place of a gated tab (sign in, link a player...); null when the tab is allowed.</summary>
    public Kingshot_Utils.Features.Access.FeatureGate? TabGate { get; init; }

    /// <summary>The copy-summary text for the "Copy roster summary" button; null when no roster.</summary>
    public string? SummaryText { get; init; }
}

/// <summary>The inputs of a compare page.</summary>
public sealed record AllianceComparePageVm(string A, string B, PageResult<AllianceCompareVm> Page);

/// <summary>The alliance compare form's state: the entered sides and whether they failed validation.</summary>
public sealed record AlliancesIndexVm
{
    public string? CompareA { get; init; }
    public string? CompareB { get; init; }
    public bool CompareInvalid { get; init; }
}

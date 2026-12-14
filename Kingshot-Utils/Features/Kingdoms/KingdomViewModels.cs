using Kingshot_Utils.Features.Insights;
using Kingshot_Utils.Features.Kvk.Dossier;
using Kingshot_Utils.Paging;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Kingdoms;

/// <summary>One row of the kingdoms browser. Name is null for kingdoms without one.</summary>
public sealed record KingdomListItemVm(
    int Kid,
    string? Name,
    string? BannerUrl,
    long? Power,
    long? PlayerCount,
    long? AllianceCount,
    int? PowerRank
);

/// <summary>The share of one concentration cut-off: what the strongest <paramref name="Top"/> governors hold of the kingdom power (0..1).</summary>
public sealed record ConcentrationShare(int Top, double Share);

/// <summary>Shares of the kingdom governor power held by its strongest N governors, one per cut-off of <c>kingdom.concentration_cutoffs</c> (default 1, 10, 20).</summary>
public sealed record PowerConcentration(IReadOnlyList<ConcentrationShare> Shares)
{
    public double Top1 => ShareOf(1);
    public double Top10 => ShareOf(10);
    public double Top20 => ShareOf(20);

    private double ShareOf(int top) => Shares.FirstOrDefault(s => s.Top == top)?.Share ?? 0;

    /// <summary>
    /// The share of <paramref name="totalPower"/> held by the strongest <paramref name="top"/> scores (any N, not only a cut-off), or null
    /// under the same conditions as <see cref="Compute"/>.
    /// </summary>
    public static double? TopShare(long? totalPower, IReadOnlyList<long>? scores, int top)
    {
        if (totalPower is not > 0 || scores is null || scores.Count == 0)
            return null;
        return Math.Min(1, scores.OrderByDescending(s => s).Take(top).Sum() / (double)totalPower.Value);
    }

    /// <summary>
    /// Top-N power over <paramref name="totalPower"/> (the kingdom total power, API field <c>power</c>). Scores are sorted here, so
    /// the board order does not matter; a board shorter than N counts what it has. Null when the total is
    /// missing or not positive, or when there are no scores.
    /// </summary>
    public static PowerConcentration? Compute(long? totalPower, IReadOnlyList<long>? scores, IReadOnlyList<int>? cutoffs = null)
    {
        if (totalPower is not > 0 || scores is null || scores.Count == 0)
            return null;

        var sorted = scores.OrderByDescending(s => s).ToList();
        double Share(int n) => sorted.Take(n).Sum() / (double)totalPower.Value;
        return new PowerConcentration((cutoffs ?? KingdomSettings.ConcentrationCutoffs.DefaultOf()).Select(n => new ConcentrationShare(n, Share(n))).ToList());
    }
}

/// <summary>The top-N share of kingdom power drawn as the page's ring (<c>kingdom.concentration_ring_top</c>).</summary>
public sealed record ConcentrationRing(int Top, double Share);

/// <summary>One part of kingdom power in the composition bar: its setting key (hero, troop, ...), its value and its share of the parts' sum.</summary>
public sealed record CompositionPartVm(string Key, long Value, double Share);

/// <summary>A board total on the kingdom page, keyed by the board slug.</summary>
public sealed record BoardTotalVm(string Slug, long? Total);

public sealed record KingdomDetailsVm
{
    public int Kid { get; init; }
    public string? Name { get; init; }
    public string? BannerUrl { get; init; }
    public long? Power { get; init; }
    public int? PowerRank { get; init; }
    public int? ActivityRank { get; init; }
    public long? PlayerCount { get; init; }
    public long? Located { get; init; }
    public long? Active7d { get; init; }
    public long? Active30d { get; init; }
    public long? AllianceCount { get; init; }

    /// <summary>Governor power total (API field gov_power, the top-100 personal_power board total); shown as a fact only.</summary>
    public long? GovPower { get; init; }

    public long? AlliancePower { get; init; }
    public long? AvgPower { get; init; }
    public long? Kills { get; init; }
    public long? AllianceKills { get; init; }
    public long? PowerGain7d { get; init; }
    public long? TcPushers7d { get; init; }
    public long? AgeDays { get; init; }
    public string? OpenedOn { get; init; }
    public string? Health { get; init; }

    /// <summary>Null when either the total or the personal_power board is missing.</summary>
    public PowerConcentration? Concentration { get; init; }

    /// <summary>The board groups of the page (the <c>kingdom.board_groups</c> setting, plus "Other" for any board in none).</summary>
    public IReadOnlyList<BoardGroups.Group> Groups { get; init; } = BoardGroups.All;

    /// <summary>The ring figure (top <c>kingdom.concentration_ring_top</c> share); null when the concentration is unknown.</summary>
    public ConcentrationRing? Ring { get; init; }

    public IReadOnlyList<BoardTotalVm> BoardTotals { get; init; } = [];

    /// <summary>The top alliances (<c>kingdom.top_alliances_shown</c>) from the alliance_power board of the kingdom read.</summary>
    public IReadOnlyList<BoardRowVm> TopAlliances { get; init; } = [];

    /// <summary>The top players (<c>kingdom.top_players_shown</c>) from the personal_power board of the kingdom read.</summary>
    public IReadOnlyList<BoardRowVm> TopPlayers { get; init; } = [];

    /// <summary>The composition bar: the parts that have a value, in the order of <c>kingdom.composition_parts</c>.</summary>
    public IReadOnlyList<CompositionPartVm> Composition { get; init; } = [];

    /// <summary>Parts of <c>kingdom.composition_parts</c> the API did not send (named in the caption).</summary>
    public IReadOnlyList<string> MissingParts { get; init; } = [];

    /// <summary>The sum of the parts that have a value (the share denominator); the caption shows it next to kingdom power.</summary>
    public long CompositionTotal { get; init; }

    /// <summary>Health verdict lines from the insight engine; empty when there are none, the engine is off or the visitor may not see them.</summary>
    public IReadOnlyList<Verdict> Verdicts { get; init; } = [];

    /// <summary>The insight engine's status: <see cref="InsightStatus.Thin"/> shows the one "not enough history yet" line.</summary>
    public InsightStatus VerdictStatus { get; init; } = InsightStatus.NoData;

    /// <summary>Days of stored history behind the verdicts (for the thin line).</summary>
    public int VerdictDays { get; init; }

    /// <summary>The KvK pairing, when the kingdom has one.</summary>
    public KvkOpponentInfo? Opponent { get; init; }

    /// <summary>The town-centre divisions of the kingdom's stored players, highest first; empty without stored levels.</summary>
    public IReadOnlyList<DossierDivision> Divisions { get; init; } = [];

    /// <summary>How many stored players the divisions count (the coverage line: this of <see cref="PlayerCount"/>).</summary>
    public int DivisionsCounted { get; init; }
}

public sealed record BoardRowVm
{
    public int Rank { get; init; }
    public long Score { get; init; }

    /// <summary>Alliance tag: the row own on alliance boards, the member alliance on player boards.</summary>
    public string? Tag { get; init; }

    public long? Aid { get; init; }

    /// <summary>Alliance name on alliance boards, nickname on player boards.</summary>
    public string? Name { get; init; }

    public string? GovernorId { get; init; }
    public string? LeaderName { get; init; }

    /// <summary>True when the alliance's leader is an opted-out player: the name is dropped and the view shows "Hidden player".</summary>
    public bool LeaderRemoved { get; init; }

    public int? MemberCount { get; init; }
    public string? FlagUrl { get; init; }
    public string? AvatarUrl { get; init; }
    public int Kid { get; init; }
    public int ColourIndex { get; init; } = 1;
}

public sealed record BoardVm
{
    public int Kid { get; init; }
    public required string Slug { get; init; }
    public bool IsAllianceBoard { get; init; }
    public DateTimeOffset? CapturedAt { get; init; }
    public IReadOnlyList<BoardRowVm> Rows { get; init; } = [];
}

/// <summary>One row of the stored kingdoms list (no banner: the stored copy keeps none).</summary>
public sealed record KingdomRowVm(
    int Kid,
    string? Name,
    long? Power,
    long? Players,
    long? Alliances,
    int? PowerRank,
    long? AgeDays,
    double? GrowthPct,
    double? ActivePct,
    int? PairedKid,
    DateTime Day
);

/// <param name="Page">The live API page: set only when the stored list is not ready (fewer stored kingdoms than <c>kingdoms.list_min_rows</c>).</param>
/// <param name="Stored">The stored list's page, sorted and filtered; set when the stored list is ready.</param>
/// <param name="Filter">The list query as read (echoed into the filter form).</param>
/// <param name="StoredDay">The newest snapshot day of the stored list (the data-age line under the stored list).</param>
public sealed record KingdomsIndexVm(
    PageResult<Paged<KingdomListItemVm>>? Page,
    string? GoValue = null,
    bool GoInvalid = false,
    KingdomHome? Home = null,
    Paged<KingdomRowVm>? Stored = null,
    KingdomListFilter? Filter = null,
    DateTime? StoredDay = null
);

/// <summary>The viewer's home kingdom, shown as a chip on the kingdoms list.</summary>
/// <param name="Remembered">True when the kingdom is the one this device viewed last (so the card says so and offers Forget).</param>
/// <param name="Tag">The remembered alliance tag of that kingdom, when there is one.</param>
public sealed record KingdomHome(int Kid, bool Remembered = false, string? Tag = null);

/// <param name="RemovedIds">Governor IDs on the removal list: their top-player rows keep the rank and score but show no name.</param>
/// <param name="OpenHistory">True when the URL asks for the history (<c>?open=history</c>); the history query runs only then.</param>
public sealed record KingdomDetailsPageVm(
    int Kid,
    PageResult<KingdomDetailsVm> Page,
    bool FullImageAllowed = false,
    bool OpenHistory = false,
    IReadOnlySet<string>? RemovedIds = null,
    bool ShowVerdicts = false
) : Kingshot_Utils.Features.Entry.IRememberVisit
{
    public int? RememberKid => Page.Model is null ? null : Kid;
    public (int Kid, string Tag)? RememberAlliance => null;

    public bool IsRemoved(string? governorId) => governorId is not null && RemovedIds?.Contains(governorId) == true;
}

/// <param name="RemovedIds">Governor IDs on the removal list: their board rows keep the rank but show no name or link.</param>
/// <param name="Rows">The one page of rows shown, sliced from <c>Page.Model.Rows</c>; null when there is no board.</param>
public sealed record KingdomBoardPageVm(
    int Kid,
    string Slug,
    PageResult<BoardVm> Page,
    IReadOnlySet<string>? RemovedIds = null,
    Paged<BoardRowVm>? Rows = null
)
{
    public bool IsRemoved(string? governorId) => governorId is not null && RemovedIds?.Contains(governorId) == true;
}

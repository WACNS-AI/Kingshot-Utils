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

public sealed record KingdomListVm(int Page, int Pages, int Count, IReadOnlyList<KingdomListItemVm> Items);

/// <summary>Shares of the kingdom governor power held by its strongest 1, 10 and 20 governors (0..1 each).</summary>
public sealed record PowerConcentration(double Top1, double Top10, double Top20)
{
    /// <summary>
    /// Top-N power over <paramref name="totalPower"/> (the kingdom total power, API field <c>power</c>). Scores are sorted here, so
    /// the board order does not matter; a board shorter than N counts what it has. Null when the total is
    /// missing or not positive, or when there are no scores.
    /// </summary>
    public static PowerConcentration? Compute(long? totalPower, IReadOnlyList<long>? scores)
    {
        if (totalPower is not > 0 || scores is null || scores.Count == 0)
            return null;

        var sorted = scores.OrderByDescending(s => s).ToList();
        double Share(int n) => sorted.Take(n).Sum() / (double)totalPower.Value;
        return new PowerConcentration(Share(1), Share(10), Share(20));
    }
}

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

    public IReadOnlyList<BoardTotalVm> BoardTotals { get; init; } = [];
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

public sealed record KingdomsIndexVm(PageResult<KingdomListVm> Page, string? GoValue = null, bool GoInvalid = false);

public sealed record KingdomDetailsPageVm(int Kid, PageResult<KingdomDetailsVm> Page, bool FullImageAllowed = false);

/// <param name="RemovedIds">Governor IDs on the removal list: their board rows keep the rank but show no name or link.</param>
public sealed record KingdomBoardPageVm(int Kid, string Slug, PageResult<BoardVm> Page, IReadOnlySet<string>? RemovedIds = null)
{
    public bool IsRemoved(string? governorId) => governorId is not null && RemovedIds?.Contains(governorId) == true;
}

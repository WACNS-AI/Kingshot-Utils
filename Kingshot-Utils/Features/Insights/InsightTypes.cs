using Kingshot_Utils.Features.History;

namespace Kingshot_Utils.Features.Insights;

public enum InsightStatus
{
    Ok,
    /// <summary>Some numbers exist but the history is too short for a trend.</summary>
    Thin,
    /// <summary>The player opted out: no numbers at all.</summary>
    Removed,
    NoData,
}

public enum TrendLabel
{
    Unknown,
    Surging,
    Growing,
    Flat,
    Stalling,
    Dropping,
}

public enum VerdictSeverity
{
    Good,
    Neutral,
    Warn,
    Bad,
}

public enum RelLabel
{
    Faster,
    Slower,
    Inline,
}

public enum PercentileBasis
{
    None,
    Snapshots,
    Board,
}

public enum AnomalyKind
{
    None,
    Drop,
    Jump,
}

public enum AnomalyCause
{
    Unknown,
    Transfer,
    AllianceMove,
    MembershipChange,
}

/// <summary>Who an entity kind is, for the threshold rows of §5.3 and the baseline table.</summary>
public enum EntityKind
{
    Player,
    Alliance,
    Kingdom,
}

/// <summary>One verdict line. <see cref="Args"/> are typed values (numbers, dates, names) the view formats in the visitor's culture.</summary>
public sealed record Verdict(
    string Id,
    VerdictSeverity Severity,
    string TextKey,
    IReadOnlyDictionary<string, object?> Args,
    int Priority,
    string? Metric
);

/// <summary>This entity against the kingdom median over one window (§5.3). Null on a <see cref="SeriesInsight"/> when no usable median exists.</summary>
public sealed record KingdomRelative(
    int WindowDays,
    double GrowthPctWeek,
    double KingdomMedianPctWeek,
    double RelPoints,
    RelLabel Label
);

public sealed record SeriesInsight(
    string Metric,
    long? Latest,
    long? Delta7,
    long? Delta30,
    double? GrowthPctWeek,
    TrendLabel Trend,
    IReadOnlyList<Point> Spark,
    KingdomRelative? Rel7 = null,
    KingdomRelative? Rel30 = null
);

/// <summary>Where a player stands in the kingdom. <see cref="Pct"/> is null for the board basis when the player is outside the top 100.</summary>
public sealed record PercentileInsight(
    PercentileBasis Basis,
    string Metric,
    int Kid,
    double? Pct,
    int? Top,
    bool ShowTop,
    int Sample,
    long Total,
    bool OutsideTop100
);

public sealed record AllianceRankInsight(int Rank, int Count, string Tag);

public sealed record Neighbour(long Uid, string? Name, long Power, int RankGap);

public sealed record ProjectionInsight(string TargetTag, string? TargetName, int Days, DateOnly Date, bool Experimental = false);

public sealed record AnomalyInsight(AnomalyKind Kind, DateOnly Day, double Pct, AnomalyCause Cause, int? MovedToKid = null);

public sealed record DataCoverage(DateOnly? FirstDay, DateOnly? LastDay, int Points, int? AgeDays);

public sealed record PlayerInsightRequest(long? Uid, long? GovernorId, int? Kid = null);

public sealed record PlayerInsight(
    InsightStatus Status,
    IReadOnlyList<Verdict> Verdicts,
    IReadOnlyList<SeriesInsight> Series,
    PercentileInsight? Percentile,
    AllianceRankInsight? AllianceRank,
    IReadOnlyList<Neighbour> Neighbours,
    ProjectionInsight? Projection,
    AnomalyInsight? Anomaly,
    DataCoverage Coverage
)
{
    public static PlayerInsight Empty(InsightStatus status) =>
        new(status, [], [], null, null, [], null, null, new DataCoverage(null, null, 0, null));
}

public sealed record AllianceInsight(
    InsightStatus Status,
    IReadOnlyList<Verdict> Verdicts,
    IReadOnlyList<SeriesInsight> Series,
    ProjectionInsight? Projection,
    AnomalyInsight? Anomaly,
    double? PowerShareOfKingdomPct,
    double? ActiveRatio,
    DataCoverage Coverage
)
{
    public static AllianceInsight Empty(InsightStatus status) => new(status, [], [], null, null, null, null, new DataCoverage(null, null, 0, null));
}

public sealed record KingdomInsight(
    InsightStatus Status,
    IReadOnlyList<Verdict> Verdicts,
    IReadOnlyList<SeriesInsight> Series,
    double? ActiveRatio,
    DataCoverage Coverage
)
{
    public static KingdomInsight Empty(InsightStatus status) => new(status, [], [], null, new DataCoverage(null, null, 0, null));
}

/// <summary>One side of a comparison. <see cref="Metrics"/> carries the numbers to compare (null = unknown); S4 supplies them.</summary>
public sealed record CompareSide(string Name, IReadOnlyDictionary<string, double?> Metrics, double? Top20Power = null, double? ActiveMembers = null);

public sealed record CompareRow(string Metric, int? WinnerIndex, double? Delta);

public sealed record CompareInsight(IReadOnlyList<CompareRow> Rows, Verdict? Verdict);

/// <summary>Growth of one series over one window: the latest point, the baseline point, their real gap (§5.2).</summary>
public sealed record GrowthResult(long Current, long Base, DateOnly CurrentDay, DateOnly BaseDay, int GapDays, double? GrowthPctWeek)
{
    public long Delta => Current - Base;
}

public sealed record TrendThresholds(double Surge, double Grow, double Drop);

/// <summary>The size rules of §5.6, read from the settings.</summary>
public sealed record AnomalyRules(double DropPercent, double JumpPercent, long MinPower, long MinPowerJump, double MinZ, int MaxGapDays);

public sealed record AnomalyHit(AnomalyKind Kind, DateOnly Day, DateOnly PrevDay, double Pct, long Delta);

/// <summary>A stored baseline row (§6.2). <see cref="Quantiles"/> are 101 numbers q0..q100, null when the row carries none.</summary>
public sealed record BaselineRow(
    int Kid,
    EntityKind Kind,
    string Metric,
    DateOnly Day,
    int WindowDays,
    int SampleCount,
    long? PlayerCount,
    double? MedianGrowthPct,
    double? P10GrowthPct,
    double? P90GrowthPct,
    double[]? Quantiles,
    int? GrowthSampleCount = null
);

namespace Kingshot_Utils.Features.Insights;

/// <summary>
/// Verdict lines, trends, percentiles, projections and anomaly flags for a player, alliance or kingdom, from stored snapshots only
/// (no MightPulse call). The formulas are spec S2 §5; every threshold is an <c>insights.*</c> setting. Pages gate on the
/// <c>insights.*</c> feature keys; the engine itself only honours <c>insights.enabled</c> and the opt-out list.
/// </summary>
public interface IInsightEngine
{
    Task<PlayerInsight> PlayerAsync(PlayerInsightRequest r, CancellationToken ct);

    Task<AllianceInsight> AllianceAsync(int kid, string tag, CancellationToken ct);

    Task<KingdomInsight> KingdomAsync(int kid, CancellationToken ct);

    CompareInsight Compare(IReadOnlyList<CompareSide> sides);
}

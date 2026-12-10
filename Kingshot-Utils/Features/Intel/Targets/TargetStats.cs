namespace Kingshot_Utils.Features.Intel.Targets;

/// <summary>The counts the quota planner reads. A singleton over the store, so the planner's singleton facts service can use it without a request.</summary>
public sealed class TargetStats(TargetStore store) : ITargetStats
{
    public Task<TargetCounts> DistinctTrackedAsync(CancellationToken ct = default) => store.DistinctCountsAsync(ct);
}

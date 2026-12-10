namespace Kingshot_Utils.Features.Intel.Targets;

/// <summary>One distinct entity users track, as the snapshot job sees it: who it is, how many users track it and when it was last stored.</summary>
public sealed record TrackedEntity(TargetKind Kind, string Key, int? Kid, string? Tag, string? GovernorId, long? Uid, long? Aid, int Watchers, DateOnly? LastSnapshotDay);

/// <summary>
/// Which user targets the daily job refreshes (spec S4 §6.3, Snapshotting). The job always covers the home alliance, Featured entries, linked
/// players and departed members; only user targets are capped. They are ordered by watcher count (most tracked first), then by the oldest
/// stored snapshot (never stored first), then by key so the order is stable, and cut at the cap of their kind.
/// </summary>
public static class TargetSelection
{
    public static IReadOnlyList<TrackedEntity> Pick(IEnumerable<TrackedEntity> candidates, int cap) =>
        cap <= 0
            ? []
            : candidates
                .OrderByDescending(c => c.Watchers)
                .ThenBy(c => c.LastSnapshotDay.HasValue)
                .ThenBy(c => c.LastSnapshotDay)
                .ThenBy(c => c.Key, StringComparer.Ordinal)
                .Take(cap)
                .ToList();
}

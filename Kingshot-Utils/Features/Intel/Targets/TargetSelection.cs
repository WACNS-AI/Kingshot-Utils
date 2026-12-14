namespace Kingshot_Utils.Features.Intel.Targets;

/// <summary>One distinct entity users track, as the snapshot job sees it: who it is, how many users track it and when it was last stored (and when someone first tracked it).</summary>
public sealed record TrackedEntity(TargetKind Kind, string Key, int? Kid, string? Tag, string? GovernorId, long? Uid, long? Aid, int Watchers, DateOnly? LastSnapshotDay, DateTime? FirstTrackedUtc = null);

/// <summary>
/// Which user targets the daily job refreshes (spec S4 §6.3, Snapshotting). The job always covers the home alliance, Featured entries, linked
/// players and departed members; only user targets are capped. They are ordered by watcher count (most tracked first), then by the oldest
/// stored snapshot (never stored first), then by key so the order is stable, and cut at the cap of their kind.
/// </summary>
public static class TargetSelection
{
    /// <summary>
    /// An entity with no stored snapshot that has been tracked for more than <paramref name="graceDays"/> days is "stale": its reads keep coming
    /// back empty (a made-up or dead id). Within the same watcher count it loses the "never stored first" place and goes after every other
    /// target, so junk ids can no longer crowd real targets out of the cap. The watcher count still comes first: a real target that was only
    /// crowded out (or missed while the job was off) is not pushed behind targets fewer members track. A newly added target is never stale.
    /// </summary>
    public static IReadOnlyList<TrackedEntity> Pick(IEnumerable<TrackedEntity> candidates, int cap, DateTime? now = null, int graceDays = 0) =>
        cap <= 0
            ? []
            : candidates
                .OrderByDescending(c => c.Watchers)
                .ThenBy(c => IsStale(c, now, graceDays))
                .ThenBy(c => c.LastSnapshotDay.HasValue)
                .ThenBy(c => c.LastSnapshotDay)
                .ThenBy(c => c.Key, StringComparer.Ordinal)
                .Take(cap)
                .ToList();

    private static bool IsStale(TrackedEntity c, DateTime? now, int graceDays) =>
        graceDays > 0 && now is { } at && c.LastSnapshotDay is null && c.FirstTrackedUtc is { } first && first < at.AddDays(-graceDays);
}

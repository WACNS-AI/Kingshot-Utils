using Kingshot_Utils.Data;

namespace Kingshot_Utils.Features.Intel.Targets;

/// <summary>
/// What My targets stores about a person, for the privacy page and "my data" (spec S4 §9): targets, groups and alerts, all private to the user and
/// deleted with the account. Counts and clears the three tables for one user. S8-e's privacy catalog lists these stores
/// (<c>user_targets</c>, <c>user_target_groups</c>, <c>target_alerts</c>; group activity; signed-in; retention account, alerts
/// <c>setting:targets.alerts_keep_days</c>; user-clearable; in the export) and wraps this class as its store when that interface exists.
/// </summary>
public sealed class TargetsPrivacyStore(IMySqlDb db)
{
    public async Task<TargetsPrivacyCounts> CountAsync(long userId, CancellationToken ct = default) =>
        new(
            (int)await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM user_targets WHERE user_id = @userId", new { userId }, ct),
            (int)await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM user_target_groups WHERE user_id = @userId", new { userId }, ct),
            (int)await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM target_alerts WHERE user_id = @userId", new { userId }, ct)
        );

    /// <summary>Deletes the user's targets (their alerts go with them), groups and any alerts left. Returns the rows removed.</summary>
    public async Task<int> ClearAsync(long userId, CancellationToken ct = default)
    {
        var removed = await db.ExecuteAsync("DELETE FROM user_targets WHERE user_id = @userId", new { userId }, ct);
        removed += await db.ExecuteAsync("DELETE FROM target_alerts WHERE user_id = @userId", new { userId }, ct);
        removed += await db.ExecuteAsync("DELETE FROM user_target_groups WHERE user_id = @userId", new { userId }, ct);
        return removed;
    }
}

public sealed record TargetsPrivacyCounts(int Targets, int Groups, int Alerts);

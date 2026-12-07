using Kingshot_Utils.Data;
using Kingshot_Utils.Jobs;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Me;

/// <summary>
/// Hourly safety net (<c>me.sweep.enabled</c>): revokes (<c>claimed-away</c>) every active verification whose governor ID is now linked
/// to a different account, in case a store path missed the rule. Rows of IDs that are simply unlinked are left alone, so linking back
/// restores them. Never calls the API.
/// </summary>
public sealed class GovernorVerificationSweep(
    IMySqlDb db,
    IGovernorVerification verifications,
    ISiteSettingsService settings,
    TimeProvider time,
    ILogger<GovernorVerificationSweep>? logger = null,
    IJobLeadership? leadership = null
) : BackgroundService
{
    public static readonly TimeSpan Tick = TimeSpan.FromHours(1);

    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        JobLoop.RunAsync("verification-sweep", Tick, time, logger, ct => RunOnceAsync(ct), stoppingToken);

    /// <summary>One pass; returns how many rows it revoked.</summary>
    public async Task<int> RunOnceAsync(CancellationToken ct)
    {
        if (leadership is not null && !await leadership.IsLeaderAsync(ct).ConfigureAwait(false))
            return 0;
        if (!(await settings.GetAsync(ct).ConfigureAwait(false)).MeSweepEnabled)
            return 0;

        var rows = await db.QueryAsync<Row>(
            """
            SELECT v.user_id AS UserId, v.governor_id AS GovernorId
            FROM governor_verifications v
            JOIN governor_links l ON l.governor_id = v.governor_id AND l.user_id <> v.user_id
            WHERE v.revoked_utc IS NULL
            """,
            null,
            ct: ct
        );
        foreach (var r in rows)
            await verifications.RevokeAsync(r.UserId, r.GovernorId, VerificationRevokeReasons.ClaimedAway, ct).ConfigureAwait(false);
        if (rows.Count > 0)
            logger?.LogInformation("Verification sweep revoked {Count} row(s) whose governor is linked to another account", rows.Count);
        return rows.Count;
    }

    private sealed class Row
    {
        public long UserId { get; set; }
        public string GovernorId { get; set; } = "";
    }
}

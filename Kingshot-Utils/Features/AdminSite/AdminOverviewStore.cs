using Kingshot_Utils.Data;

namespace Kingshot_Utils.Features.AdminSite;

/// <summary>Cheap counts for the Overview. Every query is one indexed COUNT or a capped probe; none scans a table.</summary>
public sealed class AdminOverviewStore(IMySqlDb db, TimeProvider time)
{
    public const int CountCap = 1000;

    /// <summary>Uses ix_governor_claims_status.</summary>
    public Task<long> OpenClaimCountAsync(CancellationToken ct = default) =>
        db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM governor_claims WHERE status = 'open'", ct: ct);

    /// <summary>Uses ix_gift_codes_status.</summary>
    public Task<long> PendingCodeCountAsync(CancellationToken ct = default) =>
        db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM gift_codes WHERE status = 'pending'", ct: ct);

    /// <summary>
    /// Counts errors since the window start, reading at most CountCap + 1 rows so a flood costs no more than a full page.
    /// Uses ix_error_log_utc.
    /// </summary>
    public async Task<(long Count, bool Capped)> RecentErrorCountAsync(int hours, CancellationToken ct = default)
    {
        var since = time.GetUtcNow().UtcDateTime.AddHours(-hours);
        var count = await db.ExecuteScalarAsync<long>(
            "SELECT COUNT(*) FROM (SELECT 1 FROM error_log WHERE utc >= @since LIMIT @cap) t",
            new { since, cap = CountCap + 1 },
            ct: ct
        );
        return count > CountCap ? (CountCap, true) : (count, false);
    }

    /// <summary>True when the database answers. Any failure is "not reachable"; only cancellation propagates.</summary>
    public async Task<bool> PingAsync(CancellationToken ct = default)
    {
        try
        {
            await db.ExecuteScalarAsync<long>("SELECT 1", ct: ct);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return false;
        }
    }
}

using Kingshot_Utils.Data;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.MightPulse.Keys;

namespace Kingshot_Utils.Features.AdminSite;

/// <summary>What the owner's Status tab shows. Keys appear only as label and last four characters.</summary>
public sealed record AdminStatus(
    UsageDto? Usage,
    IReadOnlyList<ApiKeyHealth> Keys,
    bool DbReachable,
    long? DbSizeBytes,
    UsageCheckStatus Check
);

public sealed class AdminStatusService(ApiKeyUsageService usage, ApiKeyPool pool, IMySqlDb db, ILogger<AdminStatusService> logger)
{
    public async Task<AdminStatus> GetAsync(CancellationToken ct = default)
    {
        // Usage comes from the last finished check (no provider call in the request); the first visit starts one in the background.
        usage.StartFirstCheckIfNeeded();
        var check = usage.Status();
        var firstKeyUsage = check.Last?.Summary.Keys.FirstOrDefault(r => r.Usage is not null)?.Usage;

        var reachable = false;
        long? size = null;
        try
        {
            size = await db.QuerySingleOrDefaultAsync<long?>(
                "SELECT CAST(COALESCE(SUM(data_length + index_length), 0) AS SIGNED) FROM information_schema.tables WHERE table_schema = DATABASE()",
                ct: ct
            );
            reachable = true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Database unreachable for the admin status");
        }

        await pool.EnsureLoadedAsync(ct);
        return new AdminStatus(Usage: firstKeyUsage, Keys: pool.Snapshot(), DbReachable: reachable, DbSizeBytes: size, Check: check);
    }
}

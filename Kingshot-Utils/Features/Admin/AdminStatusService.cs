using Kingshot_Utils.Data;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.MightPulse.Keys;

namespace Kingshot_Utils.Features.Admin;

/// <summary>What the owner's Status tab shows. Keys appear only as label and last four characters.</summary>
public sealed record AdminStatus(
    UsageDto? Usage,
    IReadOnlyList<ApiKeyHealth> Keys,
    bool DbReachable,
    long? DbSizeBytes);

public sealed class AdminStatusService(
    IMightPulseClient client,
    ApiKeyPool pool,
    IMySqlDb db,
    ILogger<AdminStatusService> logger)
{
    public async Task<AdminStatus> GetAsync(CancellationToken ct = default)
    {
        UsageDto? usage = null;
        try
        {
            // Usage (first key) bypasses the governors, breakers and cache, so it stays readable when everything else is gated.
            var result = await client.GetUsageAsync(ct);
            usage = result.IsOk ? result.Value : null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Usage lookup failed for the admin status");
        }

        var reachable = false;
        long? size = null;
        try
        {
            size = await db.QuerySingleOrDefaultAsync<long?>(
                "SELECT CAST(COALESCE(SUM(data_length + index_length), 0) AS SIGNED) FROM information_schema.tables WHERE table_schema = DATABASE()",
                ct: ct);
            reachable = true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Database unreachable for the admin status");
        }

        await pool.EnsureLoadedAsync(ct);
        return new AdminStatus(
            Usage: usage,
            Keys: pool.Snapshot(),
            DbReachable: reachable,
            DbSizeBytes: size);
    }
}

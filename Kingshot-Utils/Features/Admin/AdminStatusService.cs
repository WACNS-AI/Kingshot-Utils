using Kingshot_Utils.Data;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Microsoft.Extensions.Options;

namespace Kingshot_Utils.Features.Admin;

/// <summary>What the owner's Status tab shows. The API key is only ever present in its masked form.</summary>
public sealed record AdminStatus(
    bool ApiKeySet,
    string? ApiKeyMasked,
    UsageDto? Usage,
    RateLimitSnapshot? Latest,
    bool BreakerOpen,
    bool DbReachable,
    long? DbSizeBytes);

public sealed class AdminStatusService(
    IOptions<MightPulseOptions> options,
    IMightPulseClient client,
    QuotaGovernor governor,
    CircuitBreaker breaker,
    IMySqlDb db,
    ILogger<AdminStatusService> logger)
{
    private const string KeyPrefix = "kss_…";

    /// <summary>"kss_…" plus the last four characters; keys of 8 characters or fewer show the prefix alone.</summary>
    public static string? Mask(string? apiKey) => string.IsNullOrWhiteSpace(apiKey)
        ? null
        : apiKey.Length >= 8 ? KeyPrefix + apiKey[^4..] : KeyPrefix;

    public async Task<AdminStatus> GetAsync(CancellationToken ct = default)
    {
        var key = options.Value.ApiKey;

        UsageDto? usage = null;
        try
        {
            // Usage bypasses the governor, breaker and cache, so it stays readable when everything else is gated.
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

        return new AdminStatus(
            ApiKeySet: !string.IsNullOrWhiteSpace(key),
            ApiKeyMasked: Mask(key),
            Usage: usage,
            Latest: governor.Latest,
            BreakerOpen: breaker.IsOpen,
            DbReachable: reachable,
            DbSizeBytes: size);
    }
}

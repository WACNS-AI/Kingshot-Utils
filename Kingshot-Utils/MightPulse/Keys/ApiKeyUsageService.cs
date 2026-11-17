using Kingshot_Utils.MightPulse.Dtos;

namespace Kingshot_Utils.MightPulse.Keys;

public sealed record ApiKeyUsageRow(int KeyId, string Label, UsageDto? Usage);

public sealed record ApiKeyUsageSummary(
    IReadOnlyList<ApiKeyUsageRow> Keys,
    long DailyUsed,
    long DailyLimit,
    long MinuteUsed,
    long MinuteLimit,
    int ReportedKeys
);

/// <summary>Reads the free /usage endpoint for every enabled key and sums only complete answers.</summary>
public sealed class ApiKeyUsageService(ApiKeyPool pool, IMightPulseClientFactory factory)
{
    public async Task<ApiKeyUsageSummary> GetAsync(CancellationToken ct = default)
    {
        await pool.EnsureLoadedAsync(ct);
        var labels = pool.Snapshot().ToDictionary(k => k.KeyId, k => k.Label);
        var leases = pool.UsageLeases();
        var rows = await Task.WhenAll(
            leases.Select(async lease =>
            {
                UsageDto? usage = null;
                try
                {
                    var result = await factory.ForLease(lease, null).GetUsageAsync(ct);
                    if (
                        result.Status == MightPulseStatus.Ok
                        && result.Value is { Daily: { Limit: not null, Used: not null }, Minute: { Limit: not null, Used: not null } } value
                    )
                        usage = value;
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch
                {
                    // One unavailable key must not hide the other keys' usage.
                }

                return new ApiKeyUsageRow(lease.KeyId, labels.GetValueOrDefault(lease.KeyId, "#" + lease.KeyId), usage);
            })
        );
        var reported = rows.Where(r => r.Usage is not null).ToArray();
        return new ApiKeyUsageSummary(
            rows,
            reported.Sum(r => (long)r.Usage!.Daily!.Used!.Value),
            reported.Sum(r => (long)r.Usage!.Daily!.Limit!.Value),
            reported.Sum(r => (long)r.Usage!.Minute!.Used!.Value),
            reported.Sum(r => (long)r.Usage!.Minute!.Limit!.Value),
            reported.Length
        );
    }
}

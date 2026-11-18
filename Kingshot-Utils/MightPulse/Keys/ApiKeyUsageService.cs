using Kingshot_Utils.MightPulse.Dtos;

namespace Kingshot_Utils.MightPulse.Keys;

public sealed record ApiKeyUsageRow(int KeyId, string Label, UsageDto? Usage, string AccountGroup = "default", string? AccountName = null);

public sealed record ApiKeyUsageSummary(
    IReadOnlyList<ApiKeyUsageRow> Keys,
    long DailyUsed,
    long DailyLimit,
    long MinuteUsed,
    long MinuteLimit,
    int ReportedKeys
);

/// <summary>Reads free /usage for each key and counts one allowance per configured account group.</summary>
public sealed class ApiKeyUsageService(ApiKeyPool pool, IMightPulseClientFactory factory)
{
    public async Task<ApiKeyUsageSummary> GetAsync(CancellationToken ct = default)
    {
        await pool.EnsureLoadedAsync(ct);
        var health = pool.Snapshot().ToDictionary(k => k.KeyId);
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

                var key = health.GetValueOrDefault(lease.KeyId);
                return new ApiKeyUsageRow(lease.KeyId, key?.Label ?? "#" + lease.KeyId, usage, lease.AccountGroup, key?.AccountName);
            })
        );
        var reported = rows.Where(r => r.Usage is not null).ToArray();
        var accounts = reported.GroupBy(r => r.AccountGroup, StringComparer.OrdinalIgnoreCase).ToArray();
        return new ApiKeyUsageSummary(
            rows,
            accounts.Sum(g => (long)g.Max(r => r.Usage!.Daily!.Used!.Value)),
            accounts.Sum(g => (long)g.Min(r => r.Usage!.Daily!.Limit!.Value)),
            accounts.Sum(g => (long)g.Max(r => r.Usage!.Minute!.Used!.Value)),
            accounts.Sum(g => (long)g.Min(r => r.Usage!.Minute!.Limit!.Value)),
            reported.Length
        );
    }
}

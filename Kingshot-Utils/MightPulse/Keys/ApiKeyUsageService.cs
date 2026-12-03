using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.Settings;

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

/// <summary>A finished usage check: its summary and when it finished (UTC).</summary>
public sealed record UsageCheck(ApiKeyUsageSummary Summary, DateTimeOffset CheckedUtc);

/// <summary>What the admin pages show about the usage check: the last good result, whether one is running, and whether the latest failed.</summary>
public sealed record UsageCheckStatus(UsageCheck? Last, bool Checking, DateTimeOffset? FailedUtc);

/// <summary>
/// Reads free /usage for each key and counts one allowance per configured account group. Pages never wait for it:
/// <see cref="StartCheck"/> runs one check in the background and keeps its result in <see cref="Last"/>.
/// </summary>
public sealed class ApiKeyUsageService(
    ApiKeyPool pool,
    IMightPulseClientFactory factory,
    TimeProvider time,
    ILogger<ApiKeyUsageService>? logger = null,
    ApiKeyStore? store = null,
    IApiKeyTester? tester = null,
    ISiteSettingsService? settings = null
)
{
    /// <summary>The check's outcome as one object, so a page reads the numbers and the failure marker together.</summary>
    private sealed record State(UsageCheck? Last, DateTimeOffset? FailedUtc);

    private readonly object _lock = new();
    private State _state = new(null, null);
    private bool _checking;

    /// <summary>The last check that finished with at least one key answering. Null until the first one.</summary>
    public UsageCheck? Last
    {
        get
        {
            lock (_lock)
                return _state.Last;
        }
    }

    /// <summary>When the latest check failed (threw, timed out, or no key answered). Cleared by a check that works.</summary>
    public DateTimeOffset? FailedUtc
    {
        get
        {
            lock (_lock)
                return _state.FailedUtc;
        }
    }

    public bool Checking
    {
        get
        {
            lock (_lock)
                return _checking;
        }
    }

    public UsageCheckStatus Status()
    {
        lock (_lock)
            return new(_state.Last, _checking, _state.FailedUtc);
    }

    /// <summary>
    /// For a page view: starts the first check when none has finished or failed yet, so the numbers fill in on the next view.
    /// A failed check is shown as failed and is re-run by the owner's "check now", not by every page view.
    /// </summary>
    public void StartFirstCheckIfNeeded()
    {
        bool never;
        lock (_lock)
            never = _state.Last is null && _state.FailedUtc is null;
        if (never)
            StartCheck();
    }

    /// <summary>Starts one background check unless one is already running. Returns false when one was.</summary>
    public bool StartCheck()
    {
        lock (_lock)
        {
            if (_checking)
                return false;
            _checking = true;
        }
        _ = Task.Run(RunCheckAsync);
        return true;
    }

    /// <summary>Never throws: a failure is logged and recorded in <see cref="FailedUtc"/>.</summary>
    private async Task RunCheckAsync()
    {
        try
        {
            var limit = settings is null ? new SiteSettings().UsageCheckSeconds : (await settings.GetAsync()).UsageCheckSeconds;
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(limit));
            await RefreshTiersAsync(deadline.Token);
            var summary = await GetAsync(deadline.Token);
            var now = time.GetUtcNow();
            if (summary.Keys.Count > 0 && summary.ReportedKeys == 0)
            {
                logger?.LogWarning("API key usage check: none of the {Keys} keys answered", summary.Keys.Count);
                Publish(_state with { FailedUtc = now });
            }
            else
                Publish(new State(new UsageCheck(summary, now), null));
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "API key usage check failed");
            Publish(_state with { FailedUtc = time.GetUtcNow() });
        }
        finally
        {
            lock (_lock)
                _checking = false;
        }
    }

    /// <summary>One assignment under the lock: a reader sees either the old state or the new one, never a mix.</summary>
    private void Publish(State next)
    {
        lock (_lock)
            _state = next;
    }

    /// <summary>Asks /usage about each key that has no plan recorded yet. One key failing does not stop the others.</summary>
    private async Task RefreshTiersAsync(CancellationToken ct)
    {
        if (store is null || tester is null)
            return;
        foreach (var key in (await store.ListAsync(ct)).Where(k => k.TierCheckedUtc is null && !k.Undecryptable))
        {
            try
            {
                if (await store.SecretOfAsync(key.Id, ct) is not { } secret)
                    continue;
                var check = await tester.TestAsync(secret, ct);
                if (check.Status == MightPulseStatus.Ok && check.Mighty is { } mighty)
                    await store.SetTierAsync(key.Id, mighty, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger?.LogWarning(ex, "Plan check failed for key {KeyId}", key.Id);
            }
        }
    }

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

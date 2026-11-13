using Kingshot_Utils.Accounts;
using Kingshot_Utils.Data;
using Kingshot_Utils.MightPulse.Keys;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.MightPulse.Storage;

/// <summary>
/// Applies the refresh rule to real visitors: reads their plan, their refreshes in the last hour (counted by account, or by
/// client IP for guests) and the API key pool, asks <see cref="RefreshPolicy"/>, and on a go calls the refresher and logs
/// the attempt. Scoped: the visitor's plan, count and the key check are read once per request.
/// </summary>
public sealed class RefreshService(
    IMightPulseRefresher refresher,
    StoredResourceStore store,
    CurrentVisitor visitor,
    IMySqlDb db,
    ApiKeyPool pool,
    ISiteSettingsService settings,
    TimeProvider time,
    IHttpContextAccessor http,
    Func<string, Task<bool>> featureGate,
    ILogger<RefreshService>? logger = null)
{
    /// <summary>The access feature that lets a visitor refresh data. Until the access panel owns it: signed in, or owner.</summary>
    public const string Feature = "data.refresh";

    /// <summary>How long refresh_log rows are kept.</summary>
    public static readonly TimeSpan LogRetention = TimeSpan.FromDays(30);

    // Outcomes that reached the API; only these count toward the hourly cap.
    private const string Ok = "ok";
    private const string Failed = "failed";

    private static readonly SemaphoreSlim[] Stripes = Enumerable.Range(0, 64).Select(_ => new SemaphoreSlim(1, 1)).ToArray();
    private static long _lastPruneTicks;

    private PlanLimits? _limits;
    private int? _inLastHour;
    private bool? _keyAvailable;
    private bool? _featureAllowed;

    /// <summary>The decision for the refresh button of a block showing <paramref name="resourceKey"/> whose data is from <paramref name="dataTime"/>.</summary>
    public async Task<RefreshDecision> EvaluateAsync(string resourceKey, DateTimeOffset? dataTime, CancellationToken ct = default)
    {
        var limits = _limits ??= await LimitsAsync(ct);
        var count = _inLastHour ??= await CountLastHourAsync(ct);
        var key = _keyAvailable ??= await KeyAvailableAsync(ct);
        var allowed = _featureAllowed ??= await featureGate(Feature);
        return RefreshPolicy.Decide(time.GetUtcNow(), dataTime, limits, count, visitor.IsOwner, allowed, key);
    }

    /// <summary>Like <see cref="EvaluateAsync"/> for page rendering: a database failure hides the control (null) instead of failing the page.</summary>
    public async Task<RefreshDecision?> TryEvaluateAsync(string resourceKey, DateTimeOffset? dataTime, CancellationToken ct = default)
    {
        try
        {
            return await EvaluateAsync(resourceKey, dataTime, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogWarning(ex, "Evaluating the refresh rule for {ResourceKey} failed; the refresh control is hidden", resourceKey);
            return null;
        }
    }

    /// <summary>
    /// Evaluates the rule against the stored copy, logs the attempt and, when allowed, refreshes. Same-resource requests are
    /// serialised so a second visitor sees the first one's fresh copy and waits. An allowed request whose refresh did not
    /// deliver (the API failed, no key, quota) is reported as <see cref="RefreshBlock.NoApiKeyAvailable"/>; the stored copy is kept.
    /// </summary>
    public async Task<RefreshDecision> RefreshAsync(MightPulseResource r, CancellationToken ct = default)
    {
        var gate = Stripes[(uint)StringComparer.Ordinal.GetHashCode(r.Key) % (uint)Stripes.Length];
        await gate.WaitAsync(ct);
        try
        {
            _inLastHour = null; // another request may just have refreshed
            _keyAvailable = null;
            var copy = await store.GetAsync(r.Key, ct);
            var decision = await EvaluateAsync(r.Key, copy?.DataTime, ct);
            if (!decision.Allowed)
            {
                await LogAsync(r.Key, decision.Reason switch
                {
                    RefreshBlock.TooSoon => "toosoon",
                    RefreshBlock.HourlyCapReached => "cap",
                    RefreshBlock.NoApiKeyAvailable => "nokey",
                    _ => "denied",
                });
                return decision;
            }

            MightPulseResult<object> result;
            try
            {
                result = await refresher.RefreshAsync(r, CallPriority.Interactive, visitor.UserId, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger?.LogWarning(ex, "Refreshing {ResourceKey} failed", r.Key);
                await LogAsync(r.Key, Failed);
                _inLastHour = null;
                return RefreshDecision.No(RefreshBlock.NoApiKeyAvailable);
            }

            _inLastHour = null;
            if (result.Status == MightPulseStatus.Ok)
            {
                await LogAsync(r.Key, Ok);
                return RefreshDecision.Yes;
            }

            var neverReached = result.ErrorCode is "no_key" or "circuit_open" or "cached_only";
            await LogAsync(r.Key, neverReached ? "nokey" : Failed);
            return RefreshDecision.No(RefreshBlock.NoApiKeyAvailable);
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<PlanLimits> LimitsAsync(CancellationToken ct)
    {
        var plan = await visitor.GetPlanAsync(ct);
        return new PlanLimits(plan.RefreshMinAgeMinutes, plan.RefreshesPerHour);
    }

    private async Task<int> CountLastHourAsync(CancellationToken ct)
    {
        var since = (time.GetUtcNow() - TimeSpan.FromHours(1)).UtcDateTime;
        return visitor.UserId is { } uid
            ? await db.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM refresh_log WHERE user_id = @uid AND requested_utc > @since AND outcome IN ('ok', 'failed')", new { uid, since }, ct)
            : await db.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM refresh_log WHERE user_id IS NULL AND ip <=> @ip AND requested_utc > @since AND outcome IN ('ok', 'failed')",
                new { ip = ClientIp(), since }, ct);
    }

    private async Task<bool> KeyAvailableAsync(CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        await pool.EnsureLoadedAsync(ct);
        // AnyAvailable is false when no key is stored, every key is blocked, and when every breaker is open (the client answers circuit_open).
        return !s.CachedOnlyMode && pool.AnyAvailable(CallPriority.Interactive, s.InteractiveDailyReserve);
    }

    private string? ClientIp()
    {
        var ip = http.HttpContext?.Connection.RemoteIpAddress;
        if (ip is null) return null;
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        return ip.ToString();
    }

    private async Task LogAsync(string resourceKey, string outcome)
    {
        try
        {
            var now = time.GetUtcNow().UtcDateTime;
            await db.ExecuteAsync(
                "INSERT INTO refresh_log (resource_key, user_id, ip, requested_utc, outcome) VALUES (@resourceKey, @userId, @ip, @now, @outcome)",
                new { resourceKey, userId = visitor.UserId, ip = ClientIp(), now, outcome }, CancellationToken.None);
            await PruneAsync(now);
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "Writing the refresh log for {ResourceKey} failed", resourceKey);
        }
    }

    /// <summary>Deletes log rows past the retention, at most once an hour per process.</summary>
    private async Task PruneAsync(DateTime now)
    {
        var last = Interlocked.Read(ref _lastPruneTicks);
        if (now.Ticks - last < TimeSpan.FromHours(1).Ticks && now.Ticks >= last) return;
        if (Interlocked.CompareExchange(ref _lastPruneTicks, now.Ticks, last) != last) return;
        await db.ExecuteAsync("DELETE FROM refresh_log WHERE requested_utc < @cutoff", new { cutoff = now - LogRetention }, CancellationToken.None);
    }
}

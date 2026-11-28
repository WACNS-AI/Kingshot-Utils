using Kingshot_Utils.Accounts;
using Kingshot_Utils.Data;
using Kingshot_Utils.MightPulse.Keys;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.MightPulse.Storage;

/// <summary>What happened to a refresh request: the decision, and for an allowed one how the API call ended.</summary>
public sealed record RefreshResult(RefreshDecision Decision, string Outcome);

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
    Kingshot_Utils.Access.IAccessService access,
    ILogger<RefreshService>? logger = null
)
{
    /// <summary>The access feature that lets a visitor refresh data. Gated by the feature access panel.</summary>
    public const string Feature = "data.refresh";

    // Outcomes (refresh_log.outcome). InFlight rows are written before the API call, so parallel requests see each other.
    public const string InFlight = "inflight";
    public const string Ok = "ok";
    public const string Failed = "failed";
    public const string ApiPending = "pending";
    public const string NotFound = "notfound";

    /// <summary>Outcomes that count toward the hourly cap: every attempt that reached, or is reaching, the API, whatever it answered (a Pending or NotFound call spends quota too).</summary>
    public const string CountedOutcomesSql = "('inflight', 'ok', 'failed', 'pending', 'notfound')";

    private static readonly SemaphoreSlim[] ResourceStripes = NewStripes();
    private static readonly SemaphoreSlim[] VisitorStripes = NewStripes();
    private static long _lastPruneTicks;

    private static SemaphoreSlim[] NewStripes() => Enumerable.Range(0, 64).Select(_ => new SemaphoreSlim(1, 1)).ToArray();

    private static SemaphoreSlim Stripe(SemaphoreSlim[] stripes, string key) =>
        stripes[(uint)StringComparer.Ordinal.GetHashCode(key) % (uint)stripes.Length];

    private PlanLimits? _limits;
    private int? _inLastHour;
    private bool? _keyAvailable;
    private bool? _featureAllowed;

    /// <summary>The decision for the refresh button of a block showing <paramref name="resourceKey"/> whose data is from <paramref name="dataTime"/>.</summary>
    public async Task<RefreshDecision> EvaluateAsync(
        string resourceKey,
        DateTimeOffset? dataTime,
        CancellationToken ct = default,
        bool adminOverride = false
    )
    {
        var limits = _limits ??= await LimitsAsync(ct);
        var count = _inLastHour ??= await CountLastHourAsync(ct);
        var key = _keyAvailable ??= await KeyAvailableAsync(ct);
        // The admin panel (owner only) skips the feature gate, wait and cap; it still needs an API key.
        if (adminOverride && visitor.IsOwner)
            return RefreshPolicy.Decide(time.GetUtcNow(), dataTime, limits, count, true, true, key);
        var allowed = _featureAllowed ??= await access.CanAsync(Feature, ct);
        return RefreshPolicy.Decide(time.GetUtcNow(), dataTime, limits, count, visitor.IsOwner && allowed, allowed, key); // the owner passes everything except a feature that is switched off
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

    /// <summary><see cref="RefreshWithOutcomeAsync"/>, keeping only the decision.</summary>
    public async Task<RefreshDecision> RefreshAsync(MightPulseResource r, CancellationToken ct = default) =>
        (await RefreshWithOutcomeAsync(r, ct)).Decision;

    /// <summary>
    /// Evaluates the rule against the stored copy, logs the attempt and, when allowed, refreshes. Same-resource requests are
    /// serialised so a second visitor sees the first one's fresh copy and waits. The visitor's hourly count and an in-flight
    /// log row are written under one per-visitor lock, so parallel requests for different resources cannot overshoot the cap.
    /// An allowed request whose refresh did not deliver (the API failed, no key, quota) is reported as
    /// <see cref="RefreshBlock.NoApiKeyAvailable"/>; a Pending or NotFound answer is allowed but neutral and spends no allowance.
    /// The stored copy is kept in every non-Ok case.
    /// </summary>
    public async Task<RefreshResult> RefreshWithOutcomeAsync(
        MightPulseResource r,
        CancellationToken ct = default,
        bool adminOverride = false
    )
    {
        var resourceGate = Stripe(ResourceStripes, r.Key);
        await resourceGate.WaitAsync(ct);
        try
        {
            var copy = await store.GetAsync(r.Key, ct);

            RefreshDecision decision;
            long? inFlightId = null;
            var visitorGate = Stripe(VisitorStripes, VisitorKey());
            await visitorGate.WaitAsync(ct);
            try
            {
                _inLastHour = null; // another request may just have refreshed
                _keyAvailable = null;
                decision = await EvaluateAsync(r.Key, copy?.DataTime, ct, adminOverride);
                if (decision.Allowed)
                {
                    inFlightId = await InsertAsync(r.Key, InFlight);
                    _inLastHour = null;
                }
                else
                {
                    await InsertAsync(
                        r.Key,
                        decision.Reason switch
                        {
                            RefreshBlock.TooSoon => "toosoon",
                            RefreshBlock.HourlyCapReached => "cap",
                            RefreshBlock.NoApiKeyAvailable => "nokey",
                            _ => "denied",
                        }
                    );
                }
            }
            finally
            {
                visitorGate.Release();
            }

            if (!decision.Allowed)
                return new RefreshResult(decision, "blocked");

            var outcome = Failed; // what a cancelled or crashed call counts as
            try
            {
                using var source = ApiCallSource.Use(adminOverride ? ApiCallSource.Admin : ApiCallSource.RefreshButton);
                var result = await refresher.RefreshAsync(r, CallPriority.Interactive, visitor.UserId, ct);
                outcome = result.Status switch
                {
                    MightPulseStatus.Ok when result.UpdateQueued => ApiPending,
                    MightPulseStatus.Ok => Ok,
                    MightPulseStatus.Pending => ApiPending,
                    MightPulseStatus.NotFound => NotFound,
                    _ when result.ErrorCode is "no_key" or "circuit_open" or "cached_only" or "locally_refused" => "nokey",
                    _ => Failed,
                };
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger?.LogWarning(ex, "Refreshing {ResourceKey} failed", r.Key);
            }
            finally
            {
                await SetOutcomeAsync(inFlightId, r.Key, outcome);
                _inLastHour = null;
            }

            return outcome switch
            {
                Ok => new RefreshResult(RefreshDecision.Yes, outcome),
                ApiPending or NotFound => new RefreshResult(RefreshDecision.Yes, outcome),
                _ => new RefreshResult(RefreshDecision.No(RefreshBlock.NoApiKeyAvailable), outcome),
            };
        }
        finally
        {
            resourceGate.Release();
        }
    }

    private string VisitorKey() =>
        visitor.UserId is { } uid ? "u:" + uid
        : visitor.IsOwner ? "owner"
        : "ip:" + ClientIp();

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
                $"SELECT COUNT(*) FROM refresh_log WHERE user_id = @uid AND is_owner = 0 AND requested_utc > @since AND outcome IN {CountedOutcomesSql}",
                new { uid, since },
                ct
            )
            : await db.ExecuteScalarAsync<int>(
                $"SELECT COUNT(*) FROM refresh_log WHERE user_id IS NULL AND is_owner = 0 AND ip <=> @ip AND requested_utc > @since AND outcome IN {CountedOutcomesSql}",
                new { ip = ClientIp(), since },
                ct
            );
    }

    private async Task<bool> KeyAvailableAsync(CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        await pool.EnsureLoadedAsync(ct);
        // AnyAvailable is false when no key is stored, every key is blocked, and when every breaker is open (the client answers circuit_open).
        return !s.CachedOnlyMode && s.MightPulseApiEnabled && pool.AnyAvailable(CallPriority.Interactive, s.InteractiveDailyReserve);
    }

    private string? ClientIp()
    {
        var ip = http.HttpContext?.Connection.RemoteIpAddress;
        if (ip is null)
            return null;
        if (ip.IsIPv4MappedToIPv6)
            ip = ip.MapToIPv4();
        return ip.ToString();
    }

    /// <summary>Writes a log row and returns its id, or null when the log could not be written (logging never fails a request).</summary>
    private async Task<long?> InsertAsync(string resourceKey, string outcome)
    {
        try
        {
            var now = time.GetUtcNow().UtcDateTime;
            var id = await db.ExecuteScalarAsync<long>(
                "INSERT INTO refresh_log (resource_key, user_id, ip, is_owner, requested_utc, outcome) "
                    + "VALUES (@resourceKey, @userId, @ip, @isOwner, @now, @outcome); SELECT LAST_INSERT_ID();",
                new
                {
                    resourceKey,
                    userId = visitor.UserId,
                    ip = ClientIp(),
                    isOwner = visitor.IsOwner,
                    now,
                    outcome,
                },
                CancellationToken.None
            );
            await PruneAsync(now);
            return id;
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "Writing the refresh log for {ResourceKey} failed", resourceKey);
            return null;
        }
    }

    private async Task SetOutcomeAsync(long? id, string resourceKey, string outcome)
    {
        if (id is null)
        {
            await InsertAsync(resourceKey, outcome);
            return;
        }

        try
        {
            await db.ExecuteAsync("UPDATE refresh_log SET outcome = @outcome WHERE id = @id", new { outcome, id }, CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "Updating the refresh log for {ResourceKey} failed", resourceKey);
        }
    }

    /// <summary>Deletes log rows past the configured retention (<see cref="SiteSettings.RefreshLogRetentionDays"/>), at most once an hour per process.</summary>
    private async Task PruneAsync(DateTime now)
    {
        var last = Interlocked.Read(ref _lastPruneTicks);
        if (now.Ticks - last < TimeSpan.FromHours(1).Ticks && now.Ticks >= last)
            return;
        if (Interlocked.CompareExchange(ref _lastPruneTicks, now.Ticks, last) != last)
            return;
        var days = (await settings.GetAsync(CancellationToken.None)).RefreshLogRetentionDays;
        if (days <= 0)
            return; // 0 keeps the log forever
        var retention = TimeSpan.FromDays(days);
        await db.ExecuteAsync(
            "DELETE FROM refresh_log WHERE requested_utc < @cutoff",
            new { cutoff = now - retention },
            CancellationToken.None
        );
    }
}

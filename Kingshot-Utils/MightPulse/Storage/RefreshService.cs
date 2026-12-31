using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Data;
using Kingshot_Utils.MightPulse.Keys;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.MightPulse.Storage;

/// <summary>
/// What happened to a refresh request: the decision, and for an allowed one how the API call ended. <paramref name="StillRunning"/>
/// is set when the refresh was handed to the visitor lane and had not finished when the page's wait ran out: the outcome is then
/// <see cref="RefreshService.ApiPending"/> and the log row stays "inflight" until the lane's fetch ends.
/// </summary>
public sealed record RefreshResult(RefreshDecision Decision, string Outcome, bool StillRunning = false);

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
    Kingshot_Utils.Features.Access.IAccessService access,
    VisitorFetchLane lane,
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
            var (decision, inFlightId) = await EvaluateAndLogAsync(r, adminOverride, ct);
            if (!decision.Allowed)
                return new RefreshResult(decision, "blocked");

            var outcome = Failed; // what a cancelled or crashed call counts as
            try
            {
                using var source = ApiCallSource.Use(adminOverride ? ApiCallSource.Admin : ApiCallSource.RefreshButton);
                var result = await refresher.RefreshAsync(r, CallPriority.Interactive, visitor.UserId, ct);
                outcome = OutcomeOf(result.Status, result.UpdateQueued, result.ErrorCode);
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

            return Reported(outcome, stillRunning: false);
        }
        finally
        {
            resourceGate.Release();
        }
    }

    /// <summary>
    /// The visitor's Refresh button: the same rule and the same log as <see cref="RefreshWithOutcomeAsync"/>, but the refresh itself
    /// runs in the visitor lane, off this request. Everything the rule checks (the feature, the allowance, "too soon", the stripe
    /// locks, the "inflight" row) happens here before anything is queued, and a refused press never touches the lane. The request then
    /// waits only what is left of the page's wait budget: a refresh that is not finished by then is reported as
    /// <see cref="ApiPending"/> with <see cref="RefreshResult.StillRunning"/>, and its log row is finished later by a continuation
    /// that holds only the row's id and singleton services. When the lane has no room (or this visitor is at their cap) the row is
    /// finished at once as "nokey", the answer the visitor already gets for a busy data service.
    /// </summary>
    public async Task<RefreshResult> RefreshThroughLaneAsync(MightPulseResource r, CancellationToken ct = default)
    {
        var resourceGate = Stripe(ResourceStripes, r.Key);
        await resourceGate.WaitAsync(ct);
        RefreshDecision decision;
        long? inFlightId;
        try
        {
            (decision, inFlightId) = await EvaluateAndLogAsync(r, adminOverride: false, ct);
        }
        finally
        {
            resourceGate.Release(); // the refresh no longer runs under this lock: the request does not wait for it
        }

        if (!decision.Allowed)
            return new RefreshResult(decision, "blocked");

        var userId = visitor.UserId;
        var fetch = lane.TryStart(
            r,
            (x, c) => x.RefreshAsync(r, CallPriority.Interactive, userId, c),
            ApiCallSource.RefreshButton,
            Kingshot_Utils.Features.Access.VisitorKey.For(http.HttpContext)
        );
        if (fetch is null)
        {
            await SetOutcomeAsync(inFlightId, r.Key, "nokey");
            _inLastHour = null;
            return Reported("nokey", stillRunning: false);
        }

        // Only the row's id, the key and singleton services go into the continuation: the request, this scoped service and its
        // visitor are gone by the time a slow fetch ends.
        var finished = FinishRowAsync(fetch, inFlightId, r.Key, db, logger);
        var wait = PageWaitBudget.Remaining(http.HttpContext, (await settings.GetAsync(ct)).LiveWaitSeconds, time);
        try
        {
            var (outcome, updateQueued) = await finished.WaitAsync(wait, time, ct);
            _inLastHour = null;
            // MightPulse answered with its older copy and queued the update (a follow-up fetch is already on the background queue):
            // still "pending", and the page polls like for a refresh in flight so the finished update is shown when it lands.
            return Reported(outcome, stillRunning: outcome == ApiPending && updateQueued);
        }
        catch (TimeoutException)
        {
            return Reported(ApiPending, stillRunning: true);
        }
    }

    /// <summary>Reads the stored copy, applies the rule and writes the log row ("inflight" when allowed). Callers hold the resource's stripe lock.</summary>
    private async Task<(RefreshDecision Decision, long? InFlightId)> EvaluateAndLogAsync(
        MightPulseResource r,
        bool adminOverride,
        CancellationToken ct
    )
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

        return (decision, inFlightId);
    }

    /// <summary>How a refresh call ended, as the log and the page call it.</summary>
    private static string OutcomeOf(MightPulseStatus status, bool updateQueued, string? errorCode) =>
        status switch
        {
            MightPulseStatus.Ok when updateQueued => ApiPending,
            MightPulseStatus.Ok => Ok,
            MightPulseStatus.Pending => ApiPending,
            MightPulseStatus.NotFound => NotFound,
            _ when errorCode is "no_key" or ResilientMightPulseClient.NoRoomCode or "circuit_open" or "cached_only" or "locally_refused" => "nokey",
            _ => Failed,
        };

    private static RefreshResult Reported(string outcome, bool stillRunning) =>
        outcome switch
        {
            Ok or ApiPending or NotFound => new RefreshResult(RefreshDecision.Yes, outcome, stillRunning),
            _ => new RefreshResult(RefreshDecision.No(RefreshBlock.NoApiKeyAvailable), outcome),
        };

    /// <summary>
    /// Waits for the lane's fetch, writes the final outcome on the log row and returns it. Static on purpose: it must hold nothing
    /// of the request (not this scoped service, not the HttpContext), uses no cancellation token, and never throws, so it can
    /// outlive the request and never faults the lane. A row that could not be written at the start (no id) is not written here.
    /// </summary>
    private static async Task<(string Outcome, bool UpdateQueued)> FinishRowAsync(Task<LaneOutcome> fetch, long? id, string resourceKey, IMySqlDb db, ILogger? logger)
    {
        var outcome = Failed;
        var queued = false;
        try
        {
            var ended = await fetch.ConfigureAwait(false);
            outcome = OutcomeOf(ended.Status, ended.UpdateQueued, ended.ErrorCode);
            queued = ended.UpdateQueued;
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "Refreshing {ResourceKey} failed", resourceKey);
        }

        if (id is null)
            return (outcome, queued);
        try
        {
            await db.ExecuteAsync("UPDATE refresh_log SET outcome = @outcome WHERE id = @id", new { outcome, id }, CancellationToken.None)
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "Updating the refresh log for {ResourceKey} failed", resourceKey);
        }

        return (outcome, queued);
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

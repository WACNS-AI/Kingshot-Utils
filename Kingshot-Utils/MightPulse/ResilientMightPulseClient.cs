using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.MightPulse;

/// <summary>
/// Decorates the raw client with a TTL cache, stale-copy fallback, the quota governor, the circuit
/// breaker and the admin "cached only" switch. Per outgoing call: fresh hit, else gate (cached-only,
/// governor, breaker.TryAcquire exactly once), else call the inner client and always report the outcome.
/// </summary>
public sealed class ResilientMightPulseClient(
    IMightPulseClient inner,
    MightPulseCache cache,
    QuotaGovernor governor,
    CircuitBreaker breaker,
    ISiteSettingsService settings) : IMightPulseClient
{
    public static readonly TimeSpan PlayerTtl = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan KingdomTtl = TimeSpan.FromMinutes(30);
    public static readonly TimeSpan KingdomsListTtl = TimeSpan.FromHours(6);
    public static readonly TimeSpan EventsTtl = TimeSpan.FromHours(1);
    public static readonly TimeSpan KvkTtl = TimeSpan.FromHours(1);
    public static readonly TimeSpan KvkScoresTtl = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan DefaultBlock = TimeSpan.FromSeconds(60);

    /// <summary>
    /// How long a NotFound (unknown player, unpublished KvK scores) is remembered, so repeated views and the
    /// compare retry loop do not spend a live call each. A later success for the key replaces it.
    /// </summary>
    public static readonly TimeSpan NegativeTtl = TimeSpan.FromMinutes(5);

    private static string NegativeKey(string key) => "notfound|" + key;

    public Task<MightPulseResult<PlayerDto>> GetPlayerAsync(string id, PlayerIncludes include = PlayerIncludes.Base,
        PlayerIdType idType = PlayerIdType.GovernorId, CallPriority priority = CallPriority.Interactive, CancellationToken ct = default) =>
        Run($"player|{id}|{(int)include}|{idType}", PlayerTtl, priority, ct, () => inner.GetPlayerAsync(id, include, idType, priority, ct));

    public Task<MightPulseResult<PlayersBatchDto>> GetPlayersAsync(IReadOnlyList<string> ids, PlayerIncludes include = PlayerIncludes.Base,
        CallPriority priority = CallPriority.Interactive, CancellationToken ct = default)
    {
        if (ids.Count > MightPulseHttpClient.MaxBatchIds)
            throw new ArgumentException($"At most {MightPulseHttpClient.MaxBatchIds} ids per request.", nameof(ids));
        return Run($"players|{string.Join(',', ids)}|{(int)include}", PlayerTtl, priority, ct, () => inner.GetPlayersAsync(ids, include, priority, ct));
    }

    public Task<MightPulseResult<AllianceDto>> GetAllianceAsync(int kid, string tag,
        AllianceIncludes include = AllianceIncludes.Info | AllianceIncludes.Roster,
        CallPriority priority = CallPriority.Interactive, CancellationToken ct = default) =>
        Run($"alliance|{kid}|{tag}|{(int)include}", PlayerTtl, priority, ct, () => inner.GetAllianceAsync(kid, tag, include, priority, ct));

    public Task<MightPulseResult<KingdomPage>> GetKingdomsAsync(int page = 1, int size = 24,
        CallPriority priority = CallPriority.Interactive, CancellationToken ct = default) =>
        Run($"kingdoms|{page}|{size}", KingdomsListTtl, priority, ct, () => inner.GetKingdomsAsync(page, size, priority, ct));

    public Task<MightPulseResult<KingdomDetailDto>> GetKingdomAsync(int kid, bool includeBoards = false,
        CallPriority priority = CallPriority.Interactive, CancellationToken ct = default) =>
        Run($"kingdom|{kid}|{includeBoards}", KingdomTtl, priority, ct, () => inner.GetKingdomAsync(kid, includeBoards, priority, ct));

    public Task<MightPulseResult<RanksDto>> GetRanksAsync(int kid, string board, int limit = 100,
        CallPriority priority = CallPriority.Interactive, CancellationToken ct = default) =>
        Run($"ranks|{kid}|{board}|{limit}", KingdomTtl, priority, ct, () => inner.GetRanksAsync(kid, board, limit, priority, ct));

    public Task<MightPulseResult<KingdomEventsDto>> GetEventsAsync(int kid,
        CallPriority priority = CallPriority.Interactive, CancellationToken ct = default) =>
        Run($"events|{kid}", EventsTtl, priority, ct, () => inner.GetEventsAsync(kid, priority, ct));

    public Task<MightPulseResult<KvkDto>> GetKvkAsync(int kid,
        CallPriority priority = CallPriority.Interactive, CancellationToken ct = default) =>
        Run($"kvk|{kid}", KvkTtl, priority, ct, () => inner.GetKvkAsync(kid, priority, ct));

    public Task<MightPulseResult<KvkScoresDto>> GetKvkScoresAsync(int kid,
        CallPriority priority = CallPriority.Interactive, CancellationToken ct = default) =>
        Run($"kvkscores|{kid}", KvkScoresTtl, priority, ct, () => inner.GetKvkScoresAsync(kid, priority, ct));

    public Task<MightPulseResult<KvkMatchupsDto>> GetKvkMatchupsAsync(
        CallPriority priority = CallPriority.Interactive, CancellationToken ct = default) =>
        Run("kvkmatchups", EventsTtl, priority, ct, () => inner.GetKvkMatchupsAsync(priority, ct));

    /// <summary>
    /// Ruling R9: /v1/usage does not count against rate limits and is the admin's view of quota health, so it
    /// bypasses cached-only mode, the governor and the breaker (no TryAcquire, no success/failure accounting)
    /// and is never cached.
    /// </summary>
    public Task<MightPulseResult<UsageDto>> GetUsageAsync(CancellationToken ct = default) =>
        inner.GetUsageAsync(ct);

    private async Task<MightPulseResult<T>> Run<T>(string key, TimeSpan? ttl, CallPriority priority, CancellationToken ct,
        Func<Task<MightPulseResult<T>>> call)
    {
        var cached = ttl is null ? null : cache.Get<T>(key);
        if (cached is { } hit && ttl is { } fresh && hit.Age <= fresh) return hit.Result;
        if (ttl is not null && cache.Get<T>(NegativeKey(key)) is { } miss && miss.Age <= NegativeTtl) return miss.Result;

        MightPulseResult<T> StaleOr(MightPulseResult<T> fallback) =>
            cached is { } c ? c.Result with { IsStale = true, AgeSeconds = (int)Math.Min(c.Age.TotalSeconds, int.MaxValue) } : fallback;

        var s = await settings.GetAsync(ct).ConfigureAwait(false);
        if (s.CachedOnlyMode || !governor.CanSpend(priority, s.InteractiveDailyReserve))
            return StaleOr(new MightPulseResult<T>(MightPulseStatus.QuotaExhausted, ErrorCode: s.CachedOnlyMode ? "cached_only" : "quota"));

        if (!breaker.TryAcquire())
            return StaleOr(new MightPulseResult<T>(MightPulseStatus.Unavailable, ErrorCode: "circuit_open"));

        MightPulseResult<T> result;
        try
        {
            result = await call().ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            breaker.AbortTrial(); // caller gave up: no verdict on the API, but release a half-open trial
            throw;
        }
        catch
        {
            breaker.RecordFailure();
            throw;
        }

        if (result.Status == MightPulseStatus.Unavailable) breaker.RecordFailure();
        else breaker.RecordSuccess();

        switch (result.Status)
        {
            case MightPulseStatus.Ok when ttl is not null && result.Value is not null:
                cache.Set(key, result);
                cache.Remove(NegativeKey(key));
                return result;
            case MightPulseStatus.NotFound when ttl is not null:
                cache.Set(NegativeKey(key), result);
                return result;
            case MightPulseStatus.QuotaExhausted:
                governor.Block(result.RetryAfter ?? DefaultBlock);
                return StaleOr(result);
            case MightPulseStatus.Unavailable:
                return StaleOr(result);
            default:
                return result;
        }
    }
}

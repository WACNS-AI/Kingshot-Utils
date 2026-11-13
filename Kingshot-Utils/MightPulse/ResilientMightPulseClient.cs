using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.MightPulse.Keys;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.MightPulse;

/// <summary>
/// Decorates the raw client with a TTL cache, stale-copy fallback, the key pool (per-key quota governor and
/// circuit breaker) and the admin "cached only" switch. Per outgoing call: fresh hit, else gate (cached-only,
/// then a key lease from the pool), else call a client built for that lease and always report the outcome to
/// the pool. A key that answers 429 or is rejected is skipped and the next key is tried within the same call.
/// </summary>
public sealed class ResilientMightPulseClient(
    IMightPulseClientFactory factory,
    ApiKeyPool pool,
    MightPulseCache cache,
    ISiteSettingsService settings,
    TimeProvider time) : IMightPulseClient
{
    private const int MaxAttempts = 3;

    public static readonly TimeSpan PlayerTtl = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan KingdomTtl = TimeSpan.FromMinutes(30);
    public static readonly TimeSpan KingdomsListTtl = TimeSpan.FromHours(6);
    public static readonly TimeSpan EventsTtl = TimeSpan.FromHours(1);
    public static readonly TimeSpan KvkTtl = TimeSpan.FromHours(1);
    public static readonly TimeSpan KvkScoresTtl = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan DefaultBlock = ApiKeyPool.DefaultBlock;

    /// <summary>
    /// How long a NotFound (unknown player, unpublished KvK scores) is remembered, so repeated views and the
    /// compare retry loop do not spend a live call each. A later success for the key replaces it.
    /// </summary>
    public static readonly TimeSpan NegativeTtl = TimeSpan.FromMinutes(5);

    private static string NegativeKey(string key) => "notfound|" + key;

    public Task<MightPulseResult<PlayerDto>> GetPlayerAsync(string id, PlayerIncludes include = PlayerIncludes.Base,
        PlayerIdType idType = PlayerIdType.GovernorId, CallPriority priority = CallPriority.Interactive, CancellationToken ct = default) =>
        Run($"player|{id}|{(int)include}|{idType}", PlayerTtl, priority, ct, c => c.GetPlayerAsync(id, include, idType, priority, ct));

    public Task<MightPulseResult<PlayersBatchDto>> GetPlayersAsync(IReadOnlyList<string> ids, PlayerIncludes include = PlayerIncludes.Base,
        CallPriority priority = CallPriority.Interactive, CancellationToken ct = default)
    {
        if (ids.Count > MightPulseHttpClient.MaxBatchIds)
            throw new ArgumentException($"At most {MightPulseHttpClient.MaxBatchIds} ids per request.", nameof(ids));
        return Run($"players|{string.Join(',', ids)}|{(int)include}", PlayerTtl, priority, ct, c => c.GetPlayersAsync(ids, include, priority, ct));
    }

    public Task<MightPulseResult<AllianceDto>> GetAllianceAsync(int kid, string tag,
        AllianceIncludes include = AllianceIncludes.Info | AllianceIncludes.Roster,
        CallPriority priority = CallPriority.Interactive, CancellationToken ct = default) =>
        Run($"alliance|{kid}|{tag}|{(int)include}", PlayerTtl, priority, ct, c => c.GetAllianceAsync(kid, tag, include, priority, ct));

    public Task<MightPulseResult<KingdomPage>> GetKingdomsAsync(int page = 1, int size = 24,
        CallPriority priority = CallPriority.Interactive, CancellationToken ct = default) =>
        Run($"kingdoms|{page}|{size}", KingdomsListTtl, priority, ct, c => c.GetKingdomsAsync(page, size, priority, ct));

    public Task<MightPulseResult<KingdomDetailDto>> GetKingdomAsync(int kid, bool includeBoards = false,
        CallPriority priority = CallPriority.Interactive, CancellationToken ct = default) =>
        Run($"kingdom|{kid}|{includeBoards}", KingdomTtl, priority, ct, c => c.GetKingdomAsync(kid, includeBoards, priority, ct));

    public Task<MightPulseResult<RanksDto>> GetRanksAsync(int kid, string board, int limit = 100,
        CallPriority priority = CallPriority.Interactive, CancellationToken ct = default) =>
        Run($"ranks|{kid}|{board}|{limit}", KingdomTtl, priority, ct, c => c.GetRanksAsync(kid, board, limit, priority, ct));

    public Task<MightPulseResult<KingdomEventsDto>> GetEventsAsync(int kid,
        CallPriority priority = CallPriority.Interactive, CancellationToken ct = default) =>
        Run($"events|{kid}", EventsTtl, priority, ct, c => c.GetEventsAsync(kid, priority, ct));

    public Task<MightPulseResult<KvkDto>> GetKvkAsync(int kid,
        CallPriority priority = CallPriority.Interactive, CancellationToken ct = default) =>
        Run($"kvk|{kid}", KvkTtl, priority, ct, c => c.GetKvkAsync(kid, priority, ct));

    public Task<MightPulseResult<KvkScoresDto>> GetKvkScoresAsync(int kid,
        CallPriority priority = CallPriority.Interactive, CancellationToken ct = default) =>
        Run($"kvkscores|{kid}", KvkScoresTtl, priority, ct, c => c.GetKvkScoresAsync(kid, priority, ct));

    public Task<MightPulseResult<KvkMatchupsDto>> GetKvkMatchupsAsync(
        CallPriority priority = CallPriority.Interactive, CancellationToken ct = default) =>
        Run("kvkmatchups", EventsTtl, priority, ct, c => c.GetKvkMatchupsAsync(priority, ct));

    /// <summary>
    /// Ruling R9: /v1/usage does not count against rate limits and is the admin's view of quota health, so it
    /// bypasses cached-only mode and every key's governor and breaker (no lease, no success/failure accounting)
    /// and is never cached. With a pool it answers for the first key; the per-key picture is the pool snapshot.
    /// </summary>
    public async Task<MightPulseResult<UsageDto>> GetUsageAsync(CancellationToken ct = default)
    {
        await pool.EnsureLoadedAsync(ct).ConfigureAwait(false);
        return pool.FirstLease() is { } lease
            ? await factory.ForLease(lease, false).GetUsageAsync(ct).ConfigureAwait(false)
            : new MightPulseResult<UsageDto>(MightPulseStatus.QuotaExhausted, ErrorCode: "no_key");
    }

    private async Task<MightPulseResult<T>> Run<T>(string key, TimeSpan? ttl, CallPriority priority, CancellationToken ct,
        Func<IMightPulseClient, Task<MightPulseResult<T>>> call)
    {
        var cached = ttl is null ? null : cache.Get<T>(key);
        if (cached is { } hit && ttl is { } fresh && hit.Age <= fresh) return hit.Result;
        if (ttl is not null && cache.Get<T>(NegativeKey(key)) is { } miss && miss.Age <= NegativeTtl) return miss.Result;

        MightPulseResult<T> StaleOr(MightPulseResult<T> fallback) =>
            cached is { } c ? c.Result with { IsStale = true, AgeSeconds = (int)Math.Min(c.Age.TotalSeconds, int.MaxValue) } : fallback;

        var s = await settings.GetAsync(ct).ConfigureAwait(false);
        if (s.CachedOnlyMode)
            return StaleOr(new MightPulseResult<T>(MightPulseStatus.QuotaExhausted, ErrorCode: "cached_only"));

        MightPulseResult<T>? result = null;
        for (var attempt = 0; attempt < MaxAttempts; attempt++)
        {
            var lease = await pool.AcquireAsync(key, priority, s.InteractiveDailyReserve, ct).ConfigureAwait(false);
            if (lease is null)
            {
                if (result is not null) break; // the previous key's verdict is the answer
                var snap = pool.Snapshot();
                var tripped = snap.Count > 0 && snap.All(h => h.BreakerOpen);
                return StaleOr(tripped
                    ? new MightPulseResult<T>(MightPulseStatus.Unavailable, ErrorCode: "circuit_open")
                    : new MightPulseResult<T>(MightPulseStatus.QuotaExhausted, ErrorCode: "no_key"));
            }

            try
            {
                result = await call(factory.ForLease(lease, false)).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                lease.Breaker.AbortTrial(); // caller gave up: no verdict on the API, but release a half-open trial
                throw;
            }
            catch
            {
                pool.Report(lease, MightPulseStatus.Unavailable, null);
                throw;
            }

            pool.Report(lease, result.Status, result.RetryAfter);
            if (result.Status is not (MightPulseStatus.QuotaExhausted or MightPulseStatus.Unauthorized or MightPulseStatus.Forbidden))
                break;
        }

        switch (result!.Status)
        {
            case MightPulseStatus.Ok when ttl is not null && result.Value is not null:
                cache.Set(key, result);
                cache.Remove(NegativeKey(key));
                return result;
            case MightPulseStatus.NotFound when ttl is not null:
                cache.Set(NegativeKey(key), result);
                return result;
            case MightPulseStatus.QuotaExhausted:
            case MightPulseStatus.Unavailable:
                return StaleOr(result);
            default:
                return result;
        }
    }
}

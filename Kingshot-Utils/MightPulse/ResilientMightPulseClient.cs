using System.Text.Json;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.MightPulse.Keys;
using Kingshot_Utils.MightPulse.Site;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.MightPulse;

/// <summary>Fetches a fresh copy of one stored resource from the API on demand and saves it.</summary>
public interface IMightPulseRefresher
{
    /// <summary>
    /// Bypasses the stored copy and asks MightPulse for live data (<c>max_age=60</c>, the API minimum). Only an Ok result replaces the
    /// stored copy; any other outcome leaves it as it was and is returned for the caller to report.
    /// </summary>
    Task<MightPulseResult<object>> RefreshAsync(MightPulseResource r, CallPriority p, long? userId, CancellationToken ct);

    /// <summary>
    /// The live half of a normal look-up (<c>refresh: false</c>): the website, then the API attempts, saving, the memory copy and
    /// the negative cache, as a visitor's miss. It does not look for a stored copy and does not check for bots; whoever asks
    /// has already decided it needs a fetch. A Transient answer is handed over briefly in memory (see <see cref="ResilientMightPulseClient.HandOffKey"/>).
    /// </summary>
    Task<MightPulseResult<object>> FetchMissAsync(MightPulseResource r, CancellationToken ct);
}

/// <summary>The answer of <see cref="ResilientMightPulseClient.StateOfAsync"/>.</summary>
public enum FetchState
{
    Pending,
    Ready,
    NotFound,
    Unavailable,
}

/// <summary>
/// MightPulse data lives in MySQL: every Ok result is saved as the copy pages are served from, and a stored copy
/// is served whatever its age (refreshing it is a separate, explicit action). Per call: memory (which only spares
/// database reads), then the negative cache, then the stored copy, else the live path: gate (cached-only, then a key
/// lease from the pool), a client built for that lease, and always the outcome reported to the pool. A key that
/// answers 429 or is rejected is skipped and the next key is tried within the same call. A visitor's page does not make that
/// live call itself: it hands the miss to the <see cref="VisitorFetchLane"/> and waits for it within the page's budget
/// (<see cref="PageWaitBudget"/>); past the budget it gets a "fetching" result and the fetch carries on and is saved.
/// </summary>
public sealed class ResilientMightPulseClient(
    IMightPulseClientFactory factory,
    ApiKeyPool pool,
    MightPulseCache cache,
    StoredResourceStore store,
    ISiteSettingsService settings,
    TimeProvider time,
    ILogger<ResilientMightPulseClient>? logger = null,
    BackgroundRefreshQueue? refreshQueue = null,
    ApiCallLog? callLog = null,
    ResourceViews? views = null,
    IHttpContextAccessor? http = null,
    IMightPulseSiteSource? siteSource = null,
    VisitorFetchLane? lane = null,
    Kingshot_Utils.Settings.ISettings? catalog = null
) : IMightPulseClient, IMightPulseRefresher
{
    private const int MaxAttempts = 3;

    /// <summary>The ranks limit every stored board is fetched with.</summary>
    public const int RanksLimit = 100;

    public static readonly TimeSpan DefaultBlock = ApiKeyPool.DefaultBlock;

    /// <summary>
    /// The error code of a background call, or a list of players, that does not fit in what is left of this minute at any account that
    /// could take it. Nothing was fetched. A shorter list may still fit, and the same call can go out once the minute is over. Not the
    /// same as <c>no_key</c>: no usable key, or nothing left today above the visitors' reserve.
    /// </summary>
    public const string NoRoomCode = "no_room";

    /// <summary>
    /// True when nothing was fetched for a reason that is soon over, so asking again makes sense: this minute's limit (ours, or a short
    /// Retry-After), or every key resting for two minutes after failures.
    /// </summary>
    public static bool CanRetrySoon<T>(MightPulseResult<T> result) =>
        result.ErrorCode == "circuit_open"
        || (result.Status == MightPulseStatus.QuotaExhausted
            && (result.ErrorCode == NoRoomCode || result.RetryAfter is { } wait && wait <= DefaultBlock));

    /// <summary>
    /// How long a NotFound (unknown player, unpublished KvK scores) is remembered, so repeated views and the
    /// compare retry loop do not spend a live call each. It is never stored; a later success replaces it.
    /// </summary>
    public static readonly TimeSpan NegativeTtl = TimeSpan.FromMinutes(5);

    /// <summary>The memory key of a remembered NotFound answer for a resource key.</summary>
    public static string NegativeKey(string key) => "notfound|" + key;

    /// <summary>
    /// The memory key a Transient answer fetched for the visitor lane is handed over under (a Transient answer is never stored
    /// or cached normally). Every request waiting on that one shared fetch reads it, so it is not removed on reading: it counts as the
    /// answer only for <see cref="HandOffTtl"/> and is removed when that has passed.
    /// </summary>
    public static string HandOffKey(string key) => "lane|" + key;

    /// <summary>How long a handed-over Transient answer is kept: long enough for every waiting request to read it, no longer.</summary>
    public static readonly TimeSpan HandOffTtl = TimeSpan.FromSeconds(30);

    public Task<MightPulseResult<PlayerDto>> GetPlayerAsync(
        string id,
        PlayerIncludes include = PlayerIncludes.Base,
        PlayerIdType idType = PlayerIdType.GovernorId,
        CallPriority priority = CallPriority.Interactive,
        CancellationToken ct = default
    ) => Player(new PlayerResource(id, idType), priority, false, null, ct);

    public Task<MightPulseResult<PlayersBatchDto>> GetPlayersAsync(
        IReadOnlyList<string> ids,
        PlayerIncludes include = PlayerIncludes.Base,
        CallPriority priority = CallPriority.Interactive,
        CancellationToken ct = default
    )
    {
        if (ids.Count > MightPulseHttpClient.MaxBatchIds)
            throw new ArgumentException($"At most {MightPulseHttpClient.MaxBatchIds} ids per request.", nameof(ids));
        return Batch(new PlayersBatchResource(ids), priority, false, null, ct);
    }

    public Task<MightPulseResult<AllianceDto>> GetAllianceAsync(
        int kid,
        string tag,
        AllianceIncludes include = AllianceIncludes.Info | AllianceIncludes.Roster,
        CallPriority priority = CallPriority.Interactive,
        CancellationToken ct = default
    ) => Alliance(new AllianceResource(kid, tag), priority, false, null, ct);

    /// <summary>Always a live call (the answer is transient: neither cached nor stored); see <see cref="AllianceMembersResource"/>.</summary>
    public Task<MightPulseResult<AllianceMembersDto>> GetAllianceMembersAsync(
        int kid,
        string tag,
        CallPriority priority = CallPriority.Interactive,
        CancellationToken ct = default
    ) => AllianceMembers(new AllianceMembersResource(kid, tag), priority, false, null, ct);

    public Task<MightPulseResult<KingdomPage>> GetKingdomsAsync(
        int page = 1,
        int size = 24,
        CallPriority priority = CallPriority.Interactive,
        CancellationToken ct = default
    ) => KingdomsList(new KingdomsPageResource(page, size), priority, false, null, ct);

    public Task<MightPulseResult<KingdomDetailDto>> GetKingdomAsync(
        int kid,
        bool includeBoards = false,
        CallPriority priority = CallPriority.Interactive,
        CancellationToken ct = default
    ) => Kingdom(new KingdomResource(kid), priority, false, null, ct);

    public Task<MightPulseResult<RanksDto>> GetRanksAsync(
        int kid,
        string board,
        int limit = 100,
        CallPriority priority = CallPriority.Interactive,
        CancellationToken ct = default
    ) => Ranks(new RanksResource(kid, board), priority, false, null, ct);

    public Task<MightPulseResult<KingdomEventsDto>> GetEventsAsync(
        int kid,
        CallPriority priority = CallPriority.Interactive,
        CancellationToken ct = default
    ) => Events(new EventsResource(kid), priority, false, null, ct);

    public Task<MightPulseResult<KvkDto>> GetKvkAsync(
        int kid,
        CallPriority priority = CallPriority.Interactive,
        CancellationToken ct = default
    ) => Kvk(new KvkResource(kid), priority, false, null, ct);

    public Task<MightPulseResult<KvkScoresDto>> GetKvkScoresAsync(
        int kid,
        CallPriority priority = CallPriority.Interactive,
        CancellationToken ct = default
    ) => KvkScores(new KvkScoresResource(kid), priority, false, null, ct);

    public Task<MightPulseResult<KvkMatchupsDto>> GetKvkMatchupsAsync(
        CallPriority priority = CallPriority.Interactive,
        CancellationToken ct = default
    ) => KvkMatchups(new KvkMatchupsResource(), priority, false, null, ct);

    /// <summary>
    /// The three transfer answers are transient (never kept or stored: the feature stores their rows itself), so each read is a live
    /// call, except that a NotFound is remembered and repeated for <see cref="NegativeTtl"/>.
    /// </summary>
    public Task<MightPulseResult<TransferIndexDto>> GetTransfersAsync(
        CallPriority priority = CallPriority.Interactive,
        CancellationToken ct = default
    ) => Transfers(new TransfersResource(), priority, false, null, ct);

    public Task<MightPulseResult<TransferGroupDto>> GetTransferGroupAsync(
        string month,
        int group,
        CallPriority priority = CallPriority.Interactive,
        CancellationToken ct = default
    ) => TransferGroup(new TransferGroupResource(month, group), priority, false, null, ct);

    public Task<MightPulseResult<KingdomTransfersDto>> GetKingdomTransfersAsync(
        int kid,
        string month,
        CallPriority priority = CallPriority.Interactive,
        CancellationToken ct = default
    ) => KingdomTransfers(new KingdomTransfersResource(kid, month), priority, false, null, ct);

    public async Task<MightPulseResult<object>> RefreshAsync(MightPulseResource r, CallPriority p, long? userId, CancellationToken ct) =>
        r switch
        {
            PlayerResource x => Box(await Player(x, p, true, userId, ct).ConfigureAwait(false)),
            PlayersBatchResource x => Box(await Batch(x, p, true, userId, ct).ConfigureAwait(false)),
            AllianceResource x => Box(await Alliance(x, p, true, userId, ct).ConfigureAwait(false)),
            AllianceMembersResource x => Box(await AllianceMembers(x, p, true, userId, ct).ConfigureAwait(false)),
            KingdomResource x => Box(await Kingdom(x, p, true, userId, ct).ConfigureAwait(false)),
            RanksResource x => Box(await Ranks(x, p, true, userId, ct).ConfigureAwait(false)),
            EventsResource x => Box(await Events(x, p, true, userId, ct).ConfigureAwait(false)),
            KvkResource x => Box(await Kvk(x, p, true, userId, ct).ConfigureAwait(false)),
            KvkScoresResource x => Box(await KvkScores(x, p, true, userId, ct).ConfigureAwait(false)),
            KvkMatchupsResource x => Box(await KvkMatchups(x, p, true, userId, ct).ConfigureAwait(false)),
            KingdomsPageResource x => Box(await KingdomsList(x, p, true, userId, ct).ConfigureAwait(false)),
            TransfersResource x => Box(await Transfers(x, p, true, userId, ct).ConfigureAwait(false)),
            TransferGroupResource x => Box(await TransferGroup(x, p, true, userId, ct).ConfigureAwait(false)),
            KingdomTransfersResource x => Box(await KingdomTransfers(x, p, true, userId, ct).ConfigureAwait(false)),
            _ => throw new ArgumentException("Unknown resource type.", nameof(r)),
        };

    public async Task<MightPulseResult<object>> FetchMissAsync(MightPulseResource r, CancellationToken ct)
    {
        const CallPriority p = CallPriority.Interactive;
        return r switch
        {
            PlayerResource x => Box(await Player(x, p, false, null, ct, true).ConfigureAwait(false)),
            PlayersBatchResource x => Box(await Batch(x, p, false, null, ct, true).ConfigureAwait(false)),
            AllianceResource x => Box(await Alliance(x, p, false, null, ct, true).ConfigureAwait(false)),
            AllianceMembersResource x => Box(await AllianceMembers(x, p, false, null, ct, true).ConfigureAwait(false)),
            KingdomResource x => Box(await Kingdom(x, p, false, null, ct, true).ConfigureAwait(false)),
            RanksResource x => Box(await Ranks(x, p, false, null, ct, true).ConfigureAwait(false)),
            EventsResource x => Box(await Events(x, p, false, null, ct, true).ConfigureAwait(false)),
            KvkResource x => Box(await Kvk(x, p, false, null, ct, true).ConfigureAwait(false)),
            KvkScoresResource x => Box(await KvkScores(x, p, false, null, ct, true).ConfigureAwait(false)),
            KvkMatchupsResource x => Box(await KvkMatchups(x, p, false, null, ct, true).ConfigureAwait(false)),
            KingdomsPageResource x => Box(await KingdomsList(x, p, false, null, ct, true).ConfigureAwait(false)),
            TransfersResource x => Box(await Transfers(x, p, false, null, ct, true).ConfigureAwait(false)),
            TransferGroupResource x => Box(await TransferGroup(x, p, false, null, ct, true).ConfigureAwait(false)),
            KingdomTransfersResource x => Box(await KingdomTransfers(x, p, false, null, ct, true).ConfigureAwait(false)),
            _ => throw new ArgumentException("Unknown resource type.", nameof(r)),
        };
    }

    /// <summary>
    /// Where a visitor's fetch for <paramref name="key"/> stands, read only: it never starts a fetch and never calls out. A fetch
    /// waiting or running is <see cref="FetchState.Pending"/>; data in memory, handed over from the lane, or stored is
    /// <see cref="FetchState.Ready"/>; a remembered "not found" is <see cref="FetchState.NotFound"/>; anything else is
    /// <see cref="FetchState.Unavailable"/>.
    /// </summary>
    public async Task<FetchState> StateOfAsync(string key, CancellationToken ct)
    {
        // A fetch waiting or running, or a follow-up of the Refresh button's still queued on the background queue.
        if (lane?.InFlight(key) == true || refreshQueue?.IsQueued(key) == true)
            return FetchState.Pending;
        if (cache.AgeOf(key) is not null || cache.AgeOf(HandOffKey(key)) is { } handed && handed <= HandOffTtl)
            return FetchState.Ready;
        try
        {
            if (await store.HasOkCopyAsync(key, ct).ConfigureAwait(false))
                return FetchState.Ready;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogWarning(ex, "Checking for a stored MightPulse copy of {ResourceKey} failed; reporting it as not ready", key);
        }

        return cache.AgeOf(NegativeKey(key)) is { } age && age <= NegativeTtl ? FetchState.NotFound : FetchState.Unavailable;
    }

    /// <summary>
    /// Hands <paramref name="result"/> over in memory for <see cref="HandOffTtl"/>, so that whoever waits on this key, and
    /// <see cref="StateOfAsync"/>, see that the fetch has an answer.
    /// </summary>
    public void HandOver<T>(string key, MightPulseResult<T> result)
    {
        cache.Set(HandOffKey(key), result);
        _ = Task.Delay(HandOffTtl, time).ContinueWith(_ => cache.Remove(HandOffKey(key)), TaskScheduler.Default);
    }

    /// <summary>
    /// Takes back what a fetch left in memory for <paramref name="key"/> (the hand-over, a remembered "not found"), for an answer
    /// that turned out unusable: <see cref="StateOfAsync"/> then reports it as unavailable.
    /// </summary>
    public void Withdraw(string key)
    {
        cache.Remove(HandOffKey(key));
        cache.Remove(NegativeKey(key));
    }

    private static MightPulseResult<object> Box<T>(MightPulseResult<T> r) =>
        new(r.Status, r.Value, r.IsStale, r.AgeSeconds, r.RetryAfter, r.ErrorCode, r.ResourceKey, r.DataTime, r.UpdateQueued, r.FreeCall);

    // Each resource is stored in its widest form so one stored copy answers every view of it.
    private Task<MightPulseResult<PlayerDto>> Player(PlayerResource r, CallPriority p, bool refresh, long? user, CancellationToken ct, bool miss = false) =>
        Run(r, p, refresh, user, ct, (c, t) => c.GetPlayerAsync(r.Id, StoredPlayerIncludes(), r.IdType, p, t), miss);

    /// <summary>
    /// What a stored player copy is fetched with: everything, plus the troop tiers while <c>api.include_troops</c> is on (off by default: the shape of that
    /// block is not recorded yet). With the setting off, no <c>include=troops</c> is sent.
    /// </summary>
    private PlayerIncludes StoredPlayerIncludes() =>
        catalog is not null && catalog.Current(Features.Intel.Troops.TroopSettings.IncludeTroops) ? PlayerIncludes.AllWithTroops : PlayerIncludes.All;

    private Task<MightPulseResult<PlayersBatchDto>> Batch(
        PlayersBatchResource r,
        CallPriority p,
        bool refresh,
        long? user,
        CancellationToken ct,
        bool miss = false
    ) => Run(r, p, refresh, user, ct, (c, t) => c.GetPlayersAsync(r.Ids, StoredPlayerIncludes(), p, t), miss);

    private Task<MightPulseResult<AllianceDto>> Alliance(
        AllianceResource r,
        CallPriority p,
        bool refresh,
        long? user,
        CancellationToken ct,
        bool miss = false
    ) => Run(r, p, refresh, user, ct, (c, t) => c.GetAllianceAsync(r.Kid, r.Tag, AllianceIncludes.Info | AllianceIncludes.Roster, p, t), miss);

    private Task<MightPulseResult<AllianceMembersDto>> AllianceMembers(
        AllianceMembersResource r,
        CallPriority p,
        bool refresh,
        long? user,
        CancellationToken ct,
        bool miss = false
    ) => Run(r, p, refresh, user, ct, (c, t) => c.GetAllianceMembersAsync(r.Kid, r.Tag, p, t), miss);

    private Task<MightPulseResult<KingdomPage>> KingdomsList(
        KingdomsPageResource r,
        CallPriority p,
        bool refresh,
        long? user,
        CancellationToken ct,
        bool miss = false
    ) => Run(r, p, refresh, user, ct, (c, t) => c.GetKingdomsAsync(r.Page, r.Size, p, t), miss);

    private Task<MightPulseResult<KingdomDetailDto>> Kingdom(
        KingdomResource r,
        CallPriority p,
        bool refresh,
        long? user,
        CancellationToken ct,
        bool miss = false
    ) => Run(r, p, refresh, user, ct, (c, t) => c.GetKingdomAsync(r.Kid, true, p, t), miss);

    private Task<MightPulseResult<RanksDto>> Ranks(RanksResource r, CallPriority p, bool refresh, long? user, CancellationToken ct, bool miss = false) =>
        Run(r, p, refresh, user, ct, (c, t) => c.GetRanksAsync(r.Kid, r.Board, RanksLimit, p, t), miss);

    private Task<MightPulseResult<KingdomEventsDto>> Events(
        EventsResource r,
        CallPriority p,
        bool refresh,
        long? user,
        CancellationToken ct,
        bool miss = false
    ) => Run(r, p, refresh, user, ct, (c, t) => c.GetEventsAsync(r.Kid, p, t), miss);

    private Task<MightPulseResult<KvkDto>> Kvk(KvkResource r, CallPriority p, bool refresh, long? user, CancellationToken ct, bool miss = false) =>
        Run(r, p, refresh, user, ct, (c, t) => c.GetKvkAsync(r.Kid, p, t), miss);

    private Task<MightPulseResult<KvkScoresDto>> KvkScores(
        KvkScoresResource r,
        CallPriority p,
        bool refresh,
        long? user,
        CancellationToken ct,
        bool miss = false
    ) => Run(r, p, refresh, user, ct, (c, t) => c.GetKvkScoresAsync(r.Kid, p, t), miss);

    private Task<MightPulseResult<KvkMatchupsDto>> KvkMatchups(
        KvkMatchupsResource r,
        CallPriority p,
        bool refresh,
        long? user,
        CancellationToken ct,
        bool miss = false
    ) => Run(r, p, refresh, user, ct, (c, t) => c.GetKvkMatchupsAsync(p, t), miss);

    private Task<MightPulseResult<TransferIndexDto>> Transfers(
        TransfersResource r,
        CallPriority p,
        bool refresh,
        long? user,
        CancellationToken ct,
        bool miss = false
    ) => Run(r, p, refresh, user, ct, (c, t) => c.GetTransfersAsync(p, t), miss);

    private Task<MightPulseResult<TransferGroupDto>> TransferGroup(
        TransferGroupResource r,
        CallPriority p,
        bool refresh,
        long? user,
        CancellationToken ct,
        bool miss = false
    ) => Run(r, p, refresh, user, ct, (c, t) => c.GetTransferGroupAsync(r.Month, r.Group, p, t), miss);

    private Task<MightPulseResult<KingdomTransfersDto>> KingdomTransfers(
        KingdomTransfersResource r,
        CallPriority p,
        bool refresh,
        long? user,
        CancellationToken ct,
        bool miss = false
    ) => Run(r, p, refresh, user, ct, (c, t) => c.GetKingdomTransfersAsync(r.Kid, r.Month, p, t), miss);

    /// <summary>
    /// Ruling R9: /v1/usage does not count against rate limits and is the admin's view of quota health, so it
    /// bypasses cached-only mode and every key's governor and breaker (no lease, no success/failure accounting)
    /// and is never cached or stored. With a pool it answers for the first key; key health is in the pool snapshot.
    /// </summary>
    public async Task<MightPulseResult<UsageDto>> GetUsageAsync(CancellationToken ct = default)
    {
        await pool.EnsureLoadedAsync(ct).ConfigureAwait(false);
        return pool.FirstLease() is { } lease
            ? await factory.ForLease(lease, null).GetUsageAsync(ct).ConfigureAwait(false)
            : new MightPulseResult<UsageDto>(MightPulseStatus.QuotaExhausted, ErrorCode: "no_key");
    }

    /// <summary>
    /// A read as a page asks for it. When the live path ends without data for a reason a saved copy can cover (limit, paused, busy,
    /// slow) and a stored copy exists, that copy is the answer, marked saved (<see cref="SavedCopyPolicy"/>). One database read, no call.
    /// </summary>
    private async Task<MightPulseResult<T>> Run<T>(
        MightPulseResource resource,
        CallPriority priority,
        bool refresh,
        long? userId,
        CancellationToken ct,
        Func<IMightPulseClient, CancellationToken, Task<MightPulseResult<T>>> call,
        bool miss = false
    )
    {
        var result = await RunLive(resource, priority, refresh, userId, ct, call, miss).ConfigureAwait(false);
        if (refresh || miss || SavedCopyPolicy.ReasonFor(result.Status, result.ErrorCode) is not { } reason)
            return result;

        var s = await settings.GetAsync(ct).ConfigureAwait(false);
        if (!s.SavedCopyFallback)
            return result;
        if (
            await ReadStoredAsync(resource.Key, ct).ConfigureAwait(false) is { Status: MightPulseStatus.Ok } copy
            && Deserialize<T>(copy.Json) is { } stored
        )
        {
            var saved = new MightPulseResult<T>(MightPulseStatus.Ok, stored, true, copy.DataAgeSeconds, ResourceKey: resource.Key, DataTime: copy.DataTime);
            return SavedCopyPolicy.Apply(saved, reason, s, time.GetUtcNow());
        }

        return result;
    }

    private async Task<MightPulseResult<T>> RunLive<T>(
        MightPulseResource resource,
        CallPriority priority,
        bool refresh,
        long? userId,
        CancellationToken ct,
        Func<IMightPulseClient, CancellationToken, Task<MightPulseResult<T>>> call,
        bool miss = false
    )
    {
        // The pool's stickiness is keyed on this too, so a resource's follow-up lands on the same API key.
        var key = resource.Key;
        if (!refresh && !miss)
        {
            if (cache.Get<T>(key) is { } hit)
                return await ServedAsync(key, hit.Result, priority, ct).ConfigureAwait(false);
            if (cache.Get<T>(NegativeKey(key)) is { } remembered && remembered.Age <= NegativeTtl)
                return remembered.Result;

            if (
                await ReadStoredAsync(key, ct).ConfigureAwait(false) is { Status: MightPulseStatus.Ok } copy
                && Deserialize<T>(copy.Json) is { } stored
            )
            {
                var fromStore = new MightPulseResult<T>(
                    MightPulseStatus.Ok,
                    stored,
                    false,
                    copy.DataAgeSeconds,
                    ResourceKey: key,
                    DataTime: copy.DataTime
                );
                cache.Set(key, fromStore);
                return await ServedAsync(key, fromStore, priority, ct).ConfigureAwait(false);
            }
        }

        // A page that must never cause a fetch (see StoredOnly) stops at the look-up: no lane, no outside call.
        if (!refresh && !miss && StoredOnly.Now)
            return new MightPulseResult<T>(MightPulseStatus.Unavailable, ErrorCode: StoredOnly.Code, ResourceKey: key);

        var s = await settings.GetAsync(ct).ConfigureAwait(false);
        if (s.CachedOnlyMode)
            return new MightPulseResult<T>(MightPulseStatus.QuotaExhausted, ErrorCode: "cached_only", ResourceKey: key);

        // A bot opening a page whose data is not stored gets "not available" instead of spending a call (unless allowed).
        if (!refresh && !miss && !s.BotsMayFetchLive && IsBotVisitor())
            return new MightPulseResult<T>(MightPulseStatus.Unavailable, ErrorCode: "bot", ResourceKey: key);

        // A visitor's page does not make the outside call itself. Everything else (background work, the Refresh button, the lane's
        // own fetch) keeps the direct path below.
        if (!refresh && !miss && lane is not null && ApiCallSource.Now == ApiCallSource.Visitor && http?.HttpContext is not null)
            return await ViaLaneAsync<T>(resource, priority, s, ct).ConfigureAwait(false);

        // A refresh asks MightPulse for recent data: the Refresh button for live data, background work for a copy at most
        // BackgroundMaxAgeMinutes old. An older copy makes MightPulse queue an update; every call counts the same either way
        // (only /usage and the follow-up after an update are free).
        int? maxAge =
            !refresh ? null
            : priority == CallPriority.Interactive ? Math.Max(MightPulseHttpClient.MinMaxAgeSeconds, s.RefreshButtonMaxAgeSeconds)
            : Math.Max(MightPulseHttpClient.MinMaxAgeSeconds, s.BackgroundMaxAgeMinutes * 60);
        // A manual player/alliance refresh also waits for MightPulse's queued update before reporting the outcome.
        int? wait =
            refresh && ApiCallSource.Now == ApiCallSource.RefreshButton && resource is PlayerResource or AllianceResource
                ? MightPulseHttpClient.MaxWaitSeconds
            : refresh && ApiCallSource.Now == ApiCallSource.Crawler && s.CrawlerWaitSeconds > 0
                ? Math.Min(MightPulseHttpClient.MaxWaitSeconds, s.CrawlerWaitSeconds)
            : null;

        // A visitor's fetch has one deadline: nothing is started past it, and the website read and every API attempt are cut off
        // when it passes. A plain miss never waits for MightPulse's queued update. The Refresh button does, because that wait is
        // what brings the fresh copy, but only for what the deadline leaves when the call is made (two seconds short of it, measured
        // right before each attempt, after the website read and the key lease), and not at all below one second.
        // Background work has no deadline and keeps its own limits.
        var remaining = LiveDeadline.Remaining(time);
        var buttonWait = remaining is not null && ApiCallSource.Now == ApiCallSource.RefreshButton ? wait : null;
        var onDeadline = remaining is not null;
        if (onDeadline)
            wait = null;

        void Log(ApiKeyLease lease, MightPulseStatus status, string? error) =>
            callLog?.Record(
                new ApiCall(
                    time.GetUtcNow().UtcDateTime,
                    ApiCallSource.Now,
                    key,
                    status.ToString(),
                    error,
                    lease.KeyId,
                    lease.Governor.Latest?.RemainingDay,
                    maxAge
                )
            );

        // A Refresh press that is cut off is never simply lost: the update it asked for is picked up by a follow-up fetch on the
        // background queue (de-duplicated, with its usual cool-down). The same follow-up covers an answer with the update still queued.
        void FollowUp()
        {
            if (refresh && ApiCallSource.Now == ApiCallSource.RefreshButton)
                refreshQueue?.TryEnqueue(resource, TimeSpan.FromMinutes(Math.Max(1, s.RefreshHotMinutes)));
        }

        if (remaining is { } left && left <= TimeSpan.Zero)
        {
            FollowUp();
            return TimedOut<T>(key);
        }

        using var deadline = remaining is { } span ? new CancellationTokenSource(span, time) : null;
        using var linked = deadline is null ? null : CancellationTokenSource.CreateLinkedTokenSource(ct, deadline.Token);
        var token = linked?.Token ?? ct;

        try
        {
            // The free website first (when on); only a miss, a failure or a copy too old for a refresh spends an API call.
            var result = await FromSiteAsync<T>(resource, key, refresh, s, token).ConfigureAwait(false);
            int? keyId = null;
            if (result is null && !s.MightPulseApiEnabled)
                return new MightPulseResult<T>(MightPulseStatus.Unavailable, ErrorCode: "api_off", ResourceKey: key);

            var fromSite = result is not null;
            var cost = Features.Quota.RequestCosts.Current(catalog).Of(resource);
            // Lists of players fetched in the background would otherwise take every account's minute down to the last request.
            var backgroundShare = priority == CallPriority.Background && resource is PlayersBatchResource
                ? catalog?.Current(Features.Quota.QuotaSettings.BackgroundListMinutePercent) ?? Features.Quota.QuotaSettings.DefaultBackgroundListMinutePercent
                : 100;
            for (var attempt = 0; !fromSite && attempt < MaxAttempts; attempt++)
            {
                var crawler = ApiCallSource.Now == ApiCallSource.Crawler && s.CrawlerAutoScale;
                // Too little of the deadline is left for a Refresh call to be worth its cost: no paid call, the same timeout answer.
                if (buttonWait is not null && LiveDeadline.Remaining(time) is { } little && little < TooLittleTime && BoundedWait(buttonWait.Value, little) is null)
                {
                    FollowUp();
                    return TimedOut<T>(key);
                }

                var lease = await pool.AcquireAsync(
                    key, priority, s.InteractiveDailyReserve, token,
                    crawler ? Math.Clamp(s.CrawlerParallelPerKey, 1, 64) : int.MaxValue,
                    crawler ? s.CrawlerKeySharePercent : backgroundShare,
                    cost
                ).ConfigureAwait(false);
                if (lease is null)
                {
                    if (result is not null)
                        break; // the previous key's verdict is the answer
                    return cost.Requests > 1 || priority == CallPriority.Background
                        ? SoonAgain<T>(key, priority, s.InteractiveDailyReserve) ?? NoKey<T>(key)
                        : NoKey<T>(key);
                }

                keyId = lease.KeyId;
                try
                {
                    // Measured now, after the website read and the lease, so the wait ends about two seconds before the deadline.
                    var callWait = buttonWait is { } asked ? BoundedWait(asked, LiveDeadline.Remaining(time) ?? TimeSpan.Zero) : wait;
                    result = await call(factory.ForLease(lease, maxAge, callWait), token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    // The caller gave up, or the deadline passed: release both the local call slot and a half-open trial. Neither
                    // says anything about the key, so it is not reported as failed.
                    pool.Abort(lease);
                    // A call cut off by the deadline was sent all the same, and the daily caps count the ledger: without this row a
                    // source that hangs would never fill them.
                    if (!ct.IsCancellationRequested && deadline is { IsCancellationRequested: true })
                        Log(lease, MightPulseStatus.Unavailable, TimedOut<T>(key).ErrorCode);
                    throw;
                }
                catch
                {
                    pool.Report(lease, MightPulseStatus.Unavailable, null);
                    throw;
                }

                pool.Report(
                    lease,
                    result.Status,
                    result.RetryAfter,
                    key,
                    result.ErrorCode,
                    result.FreeCall,
                    resource.HasFreeFollowUp && (result.UpdateQueued || result.Status == MightPulseStatus.Pending)
                );
                Log(lease, result.Status, result.ErrorCode);
                if (!IsRefusal(result.Status))
                    break;
            }

            // One account's refusal is not the answer for background work while a key can take the call soon.
            if (!fromSite && priority == CallPriority.Background && IsRefusal(result!.Status)
                && SoonAgain<T>(key, priority, s.InteractiveDailyReserve) is { } later)
                return later;

            var finished = await FinishAsync(result!, resource, key, refresh, userId, keyId).ConfigureAwait(false);
            // The Refresh button got MightPulse's older copy with its update still queued (it could not wait for it, or it did not
            // finish in time).
            if (result!.UpdateQueued)
                FollowUp();
            // A Transient answer is never kept, so the lane's waiting request gets it through a short-lived memory entry.
            if (miss && resource.Transient && finished is { Status: MightPulseStatus.Ok, Value: not null })
                HandOver(key, finished);

            return finished;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested && deadline is { IsCancellationRequested: true })
        {
            FollowUp();
            return TimedOut<T>(key); // the deadline passed, not the caller: nothing is saved or remembered
        }
    }

    /// <summary>The key or its account was refused, so another one may still answer.</summary>
    private static bool IsRefusal(MightPulseStatus status) =>
        status is MightPulseStatus.QuotaExhausted or MightPulseStatus.Unauthorized or MightPulseStatus.Forbidden;

    /// <summary>
    /// The answer when no key can take the call now but one can soon: its account waits for the next minute, or (background work only)
    /// the key is resting after failures. Null when neither is so.
    /// </summary>
    private MightPulseResult<T>? SoonAgain<T>(string key, CallPriority priority, int reserve) =>
        pool.OnlyWaitsForTheMinute(key, priority, reserve)
            ? new MightPulseResult<T>(MightPulseStatus.QuotaExhausted, ErrorCode: NoRoomCode, ResourceKey: key)
        : priority == CallPriority.Background && pool.OnlyRests(key, priority, reserve)
            ? new MightPulseResult<T>(MightPulseStatus.Unavailable, ErrorCode: "circuit_open", ResourceKey: key)
        : null;

    /// <summary>Why no key can be leased: refused everywhere, every breaker open, or simply none with room.</summary>
    private MightPulseResult<T> NoKey<T>(string key)
    {
        if (pool.RefusedEverywhere(key))
            return new MightPulseResult<T>(MightPulseStatus.Forbidden, ErrorCode: "locally_refused", ResourceKey: key);
        var snap = pool.Snapshot();
        var tripped = SourceHealth.AllBreakersOpen(snap);
        return tripped
            ? new MightPulseResult<T>(MightPulseStatus.Unavailable, ErrorCode: "circuit_open", ResourceKey: key)
            : new MightPulseResult<T>(MightPulseStatus.QuotaExhausted, ErrorCode: "no_key", ResourceKey: key);
    }

    /// <summary>True when the website source may be asked for this resource (switched on, listed for its kind, not Transient).</summary>
    private bool SiteCanRead<T>(MightPulseResource resource, SiteSettings s) =>
        siteSource is not null
        && !resource.Transient
        && s.SiteSourceEnabled
        && MightPulseSiteSource.KindOf(resource, typeof(T)) is { } kind
        && s.SiteSourceKinds.Contains(kind, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// A visitor's miss: refuse at once when no fetch can happen (decided here, before anything is queued), else hand it to
    /// the lane and wait within what is left of the page's budget. Past the budget the answer is "fetching" and the fetch
    /// carries on, saves its result, and the next view finds it.
    /// </summary>
    private async Task<MightPulseResult<T>> ViaLaneAsync<T>(MightPulseResource resource, CallPriority priority, SiteSettings s, CancellationToken ct)
    {
        var key = resource.Key;
        if (!SiteCanRead<T>(resource, s))
        {
            if (!s.MightPulseApiEnabled)
                return new MightPulseResult<T>(MightPulseStatus.Unavailable, ErrorCode: "api_off", ResourceKey: key);
            await pool.EnsureLoadedAsync(ct).ConfigureAwait(false);
            if (!pool.AnyAvailable(priority, s.InteractiveDailyReserve))
                return NoKey<T>(key);
        }

        var fetch = lane!.TryStart(resource, owner: VisitorKey.For(http?.HttpContext));
        if (fetch is null)
            return new MightPulseResult<T>(MightPulseStatus.Unavailable, ErrorCode: "busy", ResourceKey: key);

        var poll = TimeSpan.FromSeconds(Math.Max(1, s.LivePollSeconds));
        LaneOutcome outcome;
        try
        {
            outcome = await fetch.WaitAsync(PageWaitBudget.Remaining(http?.HttpContext, s.LiveWaitSeconds, time), time, ct).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            return new MightPulseResult<T>(MightPulseStatus.Pending, RetryAfter: poll, ErrorCode: LaneOutcome.FetchingCode, ResourceKey: key);
        }

        if (outcome.Status == MightPulseStatus.Ok)
        {
            if (cache.Get<T>(key) is { } hit)
                return await ServedAsync(key, hit.Result, priority, ct).ConfigureAwait(false);
            if (resource.Transient && cache.Get<T>(HandOffKey(key)) is { } handed && handed.Age <= HandOffTtl)
                return handed.Result;

            // Saved but no longer in memory (pushed out by newer entries): the stored copy is the answer.
            if (
                await ReadStoredAsync(key, ct).ConfigureAwait(false) is { Status: MightPulseStatus.Ok } copy
                && Deserialize<T>(copy.Json) is { } stored
            )
                return new MightPulseResult<T>(MightPulseStatus.Ok, stored, false, copy.DataAgeSeconds, ResourceKey: key, DataTime: copy.DataTime);
            return new MightPulseResult<T>(MightPulseStatus.Unavailable, ErrorCode: "fetch_lost", ResourceKey: key);
        }

        if (cache.Get<T>(NegativeKey(key)) is { } remembered && remembered.Age <= NegativeTtl)
            return remembered.Result;
        // The finished fetch's own answer: its status, error code and retry delay. The poll interval is only for "still fetching" above.
        return new MightPulseResult<T>(outcome.Status, RetryAfter: outcome.RetryAfter, ErrorCode: outcome.ErrorCode, ResourceKey: key);
    }

    /// <summary>The wait to ask MightPulse for inside a deadline: at most what was asked, two seconds short of what is left, none below one second.</summary>
    /// <summary>Below this much time left (and with no wait of at least a second possible) a Refresh call is not made at all.</summary>
    private static readonly TimeSpan TooLittleTime = TimeSpan.FromSeconds(3);

    public static int? BoundedWait(int asked, TimeSpan left)
    {
        var bounded = Math.Min(asked, (int)Math.Floor(left.TotalSeconds) - 2);
        return bounded >= 1 ? bounded : null;
    }

    private static MightPulseResult<T> TimedOut<T>(string key) =>
        new(MightPulseStatus.Unavailable, ErrorCode: "timeout", ResourceKey: key);

    private async Task<MightPulseResult<T>> FinishAsync<T>(
        MightPulseResult<T> result,
        MightPulseResource resource,
        string key,
        bool refresh,
        long? userId,
        int? keyId
    )
    {
        result = result with { ResourceKey = key };
        switch (result.Status)
        {
            case MightPulseStatus.Ok when result.Value is not null && resource.Transient:
                return result with
                {
                    IsStale = false,
                    DataTime = time.GetUtcNow() - TimeSpan.FromSeconds(Math.Max(0, result.AgeSeconds ?? 0)),
                };
            case MightPulseStatus.Ok when result.Value is not null:
                var age = Math.Max(0, result.AgeSeconds ?? 0);
                var now = time.GetUtcNow();
                var saved = result with { IsStale = false, AgeSeconds = age, DataTime = now - TimeSpan.FromSeconds(age) };
                await SaveAsync(key, saved, now, keyId, refresh ? userId : null).ConfigureAwait(false);
                cache.Set(key, saved);
                cache.Remove(NegativeKey(key));
                return saved;
            case MightPulseStatus.NotFound when !refresh:
                cache.Set(NegativeKey(key), result);
                return result;
            default:
                return result; // a failed refresh leaves the stored copy and the memory copy as they were
        }
    }

    /// <summary>
    /// The website's answer as an Ok result (free, no key), or null to use the API: switched off, nothing it can answer, a
    /// miss or failure, or (for a refresh) a copy older than <see cref="SiteSettings.SiteSourceMaxAgeMinutes"/>. Every
    /// request it made is in the API call log (no key, error column "site…"), failures included.
    /// </summary>
    private async Task<MightPulseResult<T>?> FromSiteAsync<T>(
        MightPulseResource resource,
        string key,
        bool refresh,
        SiteSettings s,
        CancellationToken ct
    )
    {
        if (siteSource is null || resource.Transient)
            return null;

        SiteFetch<T> fetch;
        try
        {
            fetch = await siteSource.TryGetAsync<T>(resource, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger?.LogWarning(ex, "MightPulse website read for {Resource} threw", key);
            fetch = new SiteFetch<T>(SiteOutcome.Network);
        }

        if (fetch.Outcome == SiteOutcome.Skipped)
            return null;

        var now = time.GetUtcNow();
        var age = fetch.DataTime is { } at ? (int)Math.Clamp((now - at).TotalSeconds, 0, int.MaxValue) : 0;
        var undated = fetch.IsOk && refresh && fetch.DataTime is null;
        var tooOld = fetch.IsOk && refresh && age > Math.Max(0, s.SiteSourceMaxAgeMinutes) * 60;
        callLog?.Record(
            new ApiCall(
                now.UtcDateTime,
                ApiCallSource.Now,
                key,
                fetch.IsOk ? MightPulseStatus.Ok.ToString()
                    : fetch.Outcome == SiteOutcome.NotIndexed ? MightPulseStatus.NotFound.ToString()
                    : MightPulseStatus.Unavailable.ToString(),
                undated ? "site_undated" : tooOld ? "site_too_old" : fetch.Outcome,
                null,
                null,
                null
            )
        );
        return fetch.IsOk && !undated && !tooOld
            ? new MightPulseResult<T>(MightPulseStatus.Ok, fetch.Value, AgeSeconds: age, ResourceKey: key, FreeCall: true)
            : null;
    }

    /// <summary>
    /// A copy as served now: its age counts from when the data was current, not from when it was fetched. It is
    /// flagged <c>IsStale</c> only when it stands in for a live call that cannot be made (cached-only mode, no key
    /// available, every breaker open); a normal read of a stored copy is not stale.
    /// </summary>
    private async Task<MightPulseResult<T>> ServedAsync<T>(string key, MightPulseResult<T> r, CallPriority priority, CancellationToken ct)
    {
        var s = await settings.GetAsync(ct).ConfigureAwait(false);
        await pool.EnsureLoadedAsync(ct).ConfigureAwait(false);
        var anyKey = pool.AnyAvailable(priority, s.InteractiveDailyReserve);
        var reason = SourceHealth.FallbackReason(s, pool.Snapshot(), anyKey);
        var fallback = reason is not null;
        var age = r.DataTime is { } dt ? (int)Math.Clamp((time.GetUtcNow() - dt).TotalSeconds, 0, int.MaxValue) : r.AgeSeconds;
        if (!fallback && r.DataTime is { } dataTime)
            await MaybeRefreshOnViewAsync(key, dataTime + TimeSpan.FromSeconds(r.AgeSeconds ?? 0), s, ct).ConfigureAwait(false);
        if (!fallback)
            return r with { IsStale = false, AgeSeconds = age };

        // The site is in fallback: this copy stands in for a live read that cannot run, so it is marked saved (limit applies).
        return SavedCopyPolicy.Apply(r with { AgeSeconds = age }, reason!, s, time.GetUtcNow());
    }

    /// <summary>
    /// Refresh on view: a visitor's view counts towards the copy's popularity, and a copy older than its popularity allows
    /// (<see cref="ResourceViews.MaxAge"/>) is served as is and refreshed in the background. Staleness is when we last
    /// fetched, not how old MightPulse says the data is, so a quiet player is not refetched on every view; the queue's
    /// cooldown covers failed and empty refreshes. The home kingdom's own data is left to the home job, and bots neither
    /// count nor trigger refreshes unless allowed.
    /// </summary>
    private async Task MaybeRefreshOnViewAsync(string key, DateTimeOffset fetchedAt, SiteSettings s, CancellationToken ct)
    {
        if (refreshQueue is null || !s.RefreshOnView || ApiCallSource.Now != ApiCallSource.Visitor || StoredOnly.Now)
            return;
        if (!s.BotsTriggerRefresh && IsBotVisitor())
            return;
        if (s.HomeKingdomId is { } home && Storage.HomeRefreshJob.HomeResources(home, s.HomeAllianceTag).Any(h => h.Key == key))
            return;
        if (!MightPulseResource.TryParse(key, out var resource) || resource is null)
            return;

        views?.Record(key);
        var stale = time.GetUtcNow() - fetchedAt;
        TimeSpan? maxAge;
        if (views is null)
        {
            maxAge = s.AutoRefreshAgeHours > 0 ? TimeSpan.FromHours(s.AutoRefreshAgeHours) : null;
        }
        else
        {
            // Skip the database when even the popular limit has not passed.
            if (stale <= TimeSpan.FromMinutes(Math.Max(1, s.RefreshHotMinutes)))
                return;
            try
            {
                maxAge = ResourceViews.MaxAge(await views.TierAsync(key, s, ct).ConfigureAwait(false), s);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger?.LogWarning(ex, "Reading the popularity of {ResourceKey} failed; not refreshing it on this view", key);
                return;
            }
        }

        if (maxAge is { } limit && stale > limit)
            refreshQueue.TryEnqueue(resource, limit);
    }

    /// <summary>A request whose user agent names a bot or script. An empty user agent is not enough to refuse data.</summary>
    public static bool IsBotVisitor(HttpContext? request) =>
        request?.Request.Headers.UserAgent.ToString() is { Length: > 0 } ua && Traffic.UserAgentInfo.Parse(ua).IsBot;

    private bool IsBotVisitor() => IsBotVisitor(http?.HttpContext);

    /// <summary>
    /// The stored copy, or null. A database failure (other than the caller giving up) is logged and treated as "no
    /// stored copy" so the live call can still serve the page; a row under a different key is never trusted.
    /// </summary>
    private async Task<StoredCopy?> ReadStoredAsync(string key, CancellationToken ct)
    {
        try
        {
            var copy = await store.GetAsync(key, ct).ConfigureAwait(false);
            return copy is not null && string.Equals(copy.Key, key, StringComparison.Ordinal) ? copy : null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogWarning(ex, "Reading the stored MightPulse copy for {ResourceKey} failed; continuing without it", key);
            return null;
        }
    }

    private async Task SaveAsync<T>(string key, MightPulseResult<T> r, DateTimeOffset now, int? keyId, long? userId)
    {
        if (key.Length > MightPulseResource.MaxKeyLength)
            return;
        try
        {
            var json = JsonSerializer.Serialize(r.Value, MightPulseJson.Options);
            await store
                .SaveAsync(new StoredCopy(key, json, MightPulseStatus.Ok, now, r.AgeSeconds ?? 0, keyId, userId), CancellationToken.None)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogWarning(ex, "Saving the MightPulse result for {ResourceKey} failed; it is served from memory only", key);
        }
    }

    private static T? Deserialize<T>(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<T>(json, MightPulseJson.Options);
        }
        catch (JsonException)
        {
            return default;
        } // an unreadable copy is treated as missing and fetched again
    }
}

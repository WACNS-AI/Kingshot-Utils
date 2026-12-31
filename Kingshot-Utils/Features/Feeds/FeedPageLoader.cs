using Kingshot_Utils.Features.Access;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Keys;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Feeds;

/// <summary>A feed's rules for loading on page view: the call log's source, whether it is switched on, and the daily caps.</summary>
public sealed record FeedLoadRules(string Source, bool Allowed, int MaxPerDay, int MaxPerVisitor);

public enum FeedLoadState
{
    Loaded,
    Failed,
    Loading,
    Refused,
}

/// <summary>Reason (Refused only): off, bot, stored_only, cached_only, not_allowed, site_cap, visitor_cap, no_key, busy.</summary>
public sealed record FeedLoad(FeedLoadState State, string? Reason = null, string? FetchingKey = null, int RetryAfterSeconds = 0);

/// <summary>
/// The only way a page asks a feed's source (kingdom feeds spec §3). The read runs in the visitor lane, one for all who ask for the
/// same resource at once, and is saved even when the visitor leaves; <c>save</c> runs inside the lane's work, before anyone waiting
/// goes on, and says whether the answer was usable (stored as data or as "not recorded"). The site cap is counted from the API call
/// log, so a restart does not reset it; the visitor cap is kept in memory. Both are per source, so per feed.
/// </summary>
public sealed class FeedPageLoader(
    VisitorFetchLane lane,
    ResilientMightPulseClient client,
    ApiCallLog callLog,
    ApiKeyPool pool,
    ISiteSettingsService settings,
    TimeProvider time,
    IHttpContextAccessor http,
    ILogger<FeedPageLoader>? logger = null
)
{
    /// <summary>The access feature that lets a visitor cause a read.</summary>
    public const string Feature = "kingdom.feed-load";

    private sealed record Running(string Source, Task<LaneOutcome> Read);

    /// <summary>Guards the two maps, so that joining, the caps and the start are one step.</summary>
    private readonly SemaphoreSlim _gate = new(1, 1);

    private readonly Dictionary<string, Running> _running = new(StringComparer.Ordinal); // by resource key
    private readonly Dictionary<(string Source, string Visitor), int> _perVisitor = []; // reads started on _day
    private DateTime _day;

    public async Task<FeedLoad> LoadAsync(
        MightPulseResource resource,
        FeedLoadRules rules,
        Func<MightPulseResult<object>, CancellationToken, Task<bool>> save,
        bool wait,
        CancellationToken ct
    )
    {
        var request = http.HttpContext;
        var s = await settings.GetAsync(ct).ConfigureAwait(false);
        var bot = !s.BotsMayFetchLive && ResilientMightPulseClient.IsBotVisitor(request);
        // Decided before the lock, applied only when there is no read to join.
        var refusal =
            StoredOnly.Now ? StoredOnly.Code
            : bot ? "bot"
            : s.CachedOnlyMode ? "cached_only"
            : !s.MightPulseApiEnabled || !rules.Allowed ? "off"
            : !await MayCauseAsync(request, ct).ConfigureAwait(false) ? "not_allowed"
            : null;

        Task<LaneOutcome> read;
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_running.TryGetValue(resource.Key, out var running))
            {
                if (bot)
                    return Refused("bot");
                read = running.Read;
            }
            else
            {
                if ((refusal ?? await CapReachedAsync(rules, request, s, ct).ConfigureAwait(false)) is { } reason)
                    return Refused(reason);

                var visitor = VisitorKey.For(request);
                // Feed resources are started only here: TryStart would hand back a read someone else queued, whose save never runs.
                var fetch = lane.TryStart(resource, (x, stop) => ReadAsync(x, resource, save, stop), rules.Source, visitor);
                if (fetch is null)
                    return Refused("busy");
                if (visitor is not null)
                    _perVisitor[(rules.Source, visitor)] = _perVisitor.GetValueOrDefault((rules.Source, visitor)) + 1;
                read = RemoveWhenDoneAsync(resource.Key, fetch);
                _running.Add(resource.Key, new Running(rules.Source, read));
            }
        }
        finally
        {
            _gate.Release();
        }

        var loading = new FeedLoad(FeedLoadState.Loading, FetchingKey: resource.Key, RetryAfterSeconds: Math.Max(1, s.LivePollSeconds));
        if (!wait)
            return loading;
        try
        {
            var outcome = await read.WaitAsync(PageWaitBudget.Remaining(request, s.LiveWaitSeconds, time), time, ct).ConfigureAwait(false);
            return new FeedLoad(outcome.Status is MightPulseStatus.Ok or MightPulseStatus.NotFound ? FeedLoadState.Loaded : FeedLoadState.Failed);
        }
        catch (TimeoutException)
        {
            return loading;
        }
    }

    private static FeedLoad Refused(string reason) => new(FeedLoadState.Refused, reason);

    /// <summary>The visitor's access to <see cref="Feature"/>, through the request's services. No request: no.</summary>
    private static async Task<bool> MayCauseAsync(HttpContext? request, CancellationToken ct) =>
        request is not null && await request.RequestServices.GetRequiredService<IAccessService>().CanAsync(Feature, ct).ConfigureAwait(false);

    /// <summary>Why no new read may start now, or null. Called with the lock held.</summary>
    private async Task<string?> CapReachedAsync(FeedLoadRules rules, HttpContext? request, SiteSettings s, CancellationToken ct)
    {
        var today = time.GetUtcNow().UtcDateTime.Date;
        if (today != _day)
        {
            _day = today;
            _perVisitor.Clear();
        }

        // A read still running may already be in the call log; counting it twice only makes the cap stricter for that moment.
        var running = _running.Values.Count(r => r.Source == rules.Source);
        if (await callLog.CallsTodayAsync([rules.Source], ct).ConfigureAwait(false) + running >= rules.MaxPerDay)
            return "site_cap";
        if (VisitorKey.For(request) is { } visitor && _perVisitor.GetValueOrDefault((rules.Source, visitor)) >= rules.MaxPerVisitor)
            return "visitor_cap";

        await pool.EnsureLoadedAsync(ct).ConfigureAwait(false);
        return pool.AnyAvailable(CallPriority.Interactive, s.InteractiveDailyReserve) ? null : "no_key";
    }

    /// <summary>
    /// The lane's work: read, save, then hand a usable answer to the poller. It holds nothing of the request, which may be long gone.
    /// A read that throws is a failed result and is saved too; a save that throws or refuses the answer makes the load a failure.
    /// </summary>
    private async Task<MightPulseResult<object>> ReadAsync(
        IMightPulseRefresher refresher,
        MightPulseResource resource,
        Func<MightPulseResult<object>, CancellationToken, Task<bool>> save,
        CancellationToken stop
    )
    {
        MightPulseResult<object> result;
        try
        {
            result = await refresher.FetchMissAsync(resource, stop).ConfigureAwait(false);
        }
        catch (Exception ex) when (!stop.IsCancellationRequested) // a timed-out call is a cancellation too
        {
            logger?.LogWarning(ex, "Loading {ResourceKey} for a page failed", resource.Key);
            result = new MightPulseResult<object>(MightPulseStatus.Unavailable, ErrorCode: "error", ResourceKey: resource.Key);
        }

        var answered = result.Status is MightPulseStatus.Ok or MightPulseStatus.NotFound;
        var errorCode = "unusable";
        var usable = false;
        try
        {
            usable = await save(result, stop).ConfigureAwait(false);
        }
        catch (Exception ex) when (!stop.IsCancellationRequested)
        {
            logger?.LogWarning(ex, "Saving {ResourceKey} failed", resource.Key);
            errorCode = "save_failed";
        }

        if (answered && usable)
        {
            client.HandOver(resource.Key, result);
            return result;
        }

        if (!answered)
            return result; // already a failure, with its own reason
        client.Withdraw(resource.Key);
        return new MightPulseResult<object>(MightPulseStatus.Unavailable, ErrorCode: errorCode, ResourceKey: resource.Key);
    }

    /// <summary>The lane has already dropped the key when its task ends, so a new view after this starts a read of its own.</summary>
    private async Task<LaneOutcome> RemoveWhenDoneAsync(string key, Task<LaneOutcome> fetch)
    {
        try
        {
            return await fetch.ConfigureAwait(false);
        }
        finally
        {
            await _gate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
            _running.Remove(key);
            _gate.Release();
        }
    }
}

using System.Globalization;
using System.Text.Json;
using Kingshot_Utils.Data;
using Kingshot_Utils.Features.Input;
using Kingshot_Utils.Features.Quota;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Crawler;

public sealed record CrawlerKindStats(string Kind, long Total, long Due);

public sealed record CrawlerStats(
    IReadOnlyList<CrawlerKindStats> Kinds,
    int CallsToday,
    DateTimeOffset? LastTickUtc,
    int LastTickCalls,
    string? LastStop,
    string? LastError,
    int? AllKingdomsNextPage,
    DateTimeOffset? AllKingdomsListedUtc
);

/// <summary>
/// Walks kingdoms → alliances → players and keeps everything stored fresh, within a daily and per-minute budget of requests,
/// counted as MightPulse bills them (<see cref="RequestCosts"/>): a list of players is one request per ID.
/// Work lives in <c>crawl_queue</c> (so restarts resume); each tick seeds the kingdoms in scope, adds every stored copy
/// older than the interval (when <see cref="SiteSettings.CrawlerRefreshStored"/>), then fetches what is due, oldest first,
/// through the normal refresher at background priority (the visitors' daily reserve is never touched).
/// </summary>
public sealed class CrawlerJob(
    IMightPulseRefresher refresher,
    StoredResourceStore store,
    ISiteSettingsService settings,
    IMySqlDb db,
    TimeProvider time,
    SummaryCache cache,
    ILogger<CrawlerJob>? logger = null,
    Jobs.IJobLeadership? leadership = null,
    Kingshot_Utils.MightPulse.Keys.ApiKeyPool? pool = null,
    MightPulseCache? mightPulseCache = null,
    Jobs.JobStatus? jobStatus = null,
    DbOptions? dbOptions = null,
    ISettings? catalog = null
) : BackgroundService
{
    public const int PlayerBatchSize = 50;
    public const int MaxParallelism = 64;
    public const int MaxAutoParallelism = 128;
    public const string AllianceBoard = "alliance_power";
    public const string PlayerBoard = "personal_power";

    /// <summary>The outcome of a fetch whose free follow-up is scheduled; a row already on it is not followed up again.</summary>
    public const string QueuedOutcome = "queued";

    /// <summary>MightPulse's free follow-up must come within 10 minutes; the crawler aims inside that with some room.</summary>
    public static readonly TimeSpan MaxFollowUpDelay = TimeSpan.FromMinutes(9);

    public static readonly TimeSpan MinFollowUpDelay = TimeSpan.FromSeconds(15);

    private const string StateAllPage = "all.next_page";
    private const string StateAllPageSize = "all.page_size";
    private const string StateAllListed = "all.listed_utc";

    /// <summary>Background pool connections kept back from the crawler's parallel calls (the leadership lock and other background work).</summary>
    private const int BackgroundPoolHeadroom = 6;

    // Errors that mean "no call was made and none can be made right now": the tick stops without spending budget.
    private static readonly HashSet<string> NoCallErrors = new(StringComparer.Ordinal) { "no_key", ResilientMightPulseClient.NoRoomCode, "circuit_open", "cached_only" };

    private readonly SemaphoreSlim _wake = new(0, 1);
    private readonly SemaphoreSlim _tickGate = new(1, 1);

    public DateTimeOffset? LastTickUtc { get; private set; }
    public int LastTickCalls { get; private set; }
    public string? LastStop { get; private set; }
    public string? LastError { get; private set; }

    /// <summary>What the key pool allowed on the last tick, when the crawler scales with it.</summary>
    public CrawlerCapacity? LastCapacity { get; private set; }

    /// <summary>Starts a tick now instead of waiting for the next one (the admin "Run now" button).</summary>
    public void RunNow()
    {
        if (_wake.CurrentCount == 0)
            _wake.Release();
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken) => DbLane.RunInBackgroundAsync(() => RunLoopAsync(stoppingToken));

    private async Task RunLoopAsync(CancellationToken stoppingToken)
    {
        DateTimeOffset? regularAt = null;
        while (!stoppingToken.IsCancellationRequested)
        {
            var seconds = 30.0;
            try
            {
                var cfg = await settings.GetAsync(stoppingToken).ConfigureAwait(false);
                seconds = Math.Clamp(cfg.CrawlerTickSeconds, 5, 3600);
                var now = time.GetUtcNow();
                regularAt ??= now.AddSeconds(seconds);
                var queuedAt = cfg.CrawlerEnabled && cfg.CrawlerFollowUp
                    ? await NextFollowUpAsync(stoppingToken).ConfigureAwait(false)
                    : null;
                var wakeAt = queuedAt is { } queued && queued < regularAt ? queued : regularAt.Value;
                var delay = wakeAt <= now && queuedAt == wakeAt ? TimeSpan.FromSeconds(5) : Max(TimeSpan.FromSeconds(1), wakeAt - now);
                using var wake = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                var signaled = _wake.WaitAsync(wake.Token);
                var elapsed = Task.Delay(delay, time, wake.Token);
                var ready = await Task.WhenAny(elapsed, signaled).ConfigureAwait(false);
                await wake.CancelAsync().ConfigureAwait(false);
                stoppingToken.ThrowIfCancellationRequested();

                now = time.GetUtcNow();
                var regular = ready == signaled || now >= regularAt;
                await RunTickAsync(now, !regular, stoppingToken).ConfigureAwait(false);
                if (regular)
                    regularAt = (cfg.CrawlerAutoScale ? now : time.GetUtcNow()).AddSeconds(seconds);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                logger?.LogWarning(ex, "The crawler tick failed");
                await Task.Delay(TimeSpan.FromSeconds(5), time, stoppingToken).ConfigureAwait(false);
            }
        }
    }

    private async Task<DateTimeOffset?> NextFollowUpAsync(CancellationToken ct)
    {
        if (leadership is not null && !await leadership.IsLeaderAsync(ct).ConfigureAwait(false))
            return null;
        var next = await db.QuerySingleOrDefaultAsync<DateTime?>(
            """
            SELECT MIN(followups.ready_utc)
            FROM (
                SELECT MAX(due_utc) AS ready_utc FROM crawl_queue
                WHERE queue_class = 2 AND followup_resource IS NOT NULL
                    AND followup_until_utc > @now
                GROUP BY followup_resource
            ) followups
            """,
            new { now = time.GetUtcNow().UtcDateTime }, ct: ct).ConfigureAwait(false);
        return next is { } value ? new DateTimeOffset(DateTime.SpecifyKind(value, DateTimeKind.Utc)) : null;
    }

    /// <summary>One tick. Returns the number of API requests spent.</summary>
    internal Task<int> RunOnceAsync(DateTimeOffset now, CancellationToken ct) => RunTickAsync(now, false, ct);

    private async Task<int> RunTickAsync(DateTimeOffset now, bool followUpsOnly, CancellationToken ct)
    {
        using var activity = Diagnostics.Telemetry.StartRoot("CrawlerJob tick");
        if (leadership is not null && !await leadership.IsLeaderAsync(ct).ConfigureAwait(false))
            return 0; // another node runs the jobs
        await _tickGate.WaitAsync(ct).ConfigureAwait(false);
        var retrySeconds = 30; // for the "next run" shown if the tick breaks before the settings are read
        try
        {
            var s = await settings.GetAsync(ct).ConfigureAwait(false);
            retrySeconds = Math.Clamp(s.CrawlerTickSeconds, 5, 3600);
            if (!s.CrawlerEnabled)
            {
                if (jobStatus is not null)
                    await jobStatus.SetOffUnlessPausedAsync(Jobs.JobNames.Crawler, ct).ConfigureAwait(false);
                return 0;
            }

            if (jobStatus is not null)
                await jobStatus.StartedAsync(Jobs.JobNames.Crawler, ct).ConfigureAwait(false);
            var day = DateOnly.FromDateTime(now.UtcDateTime);
            var usedToday = await CallsOnAsync(day, ct).ConfigureAwait(false);
            var tickSeconds = Math.Clamp(s.CrawlerTickSeconds, 5, 3600);
            int budget, parallel;
            CrawlerCapacity? capacity = null;
            if (s.CrawlerAutoScale && pool is not null)
            {
                // As fast as the account groups allow: their minute limits (less visitors' share) and remaining daily room.
                await pool.EnsureLoadedAsync(ct).ConfigureAwait(false);
                capacity = CrawlerCapacity.From(pool.Snapshot(), s, now);
                budget = Math.Min((int)Math.Ceiling(capacity.PerMinute * tickSeconds / 60.0), capacity.LeftToday);
                parallel = capacity.Parallelism;
            }
            else
            {
                var perTick = Math.Max(1, (int)Math.Ceiling(s.CrawlerMaxCallsPerMinute * tickSeconds / 60.0));
                budget = Math.Min(perTick, s.CrawlerMaxCallsPerDay - usedToday);
                parallel = Math.Clamp(s.CrawlerParallelism, 1, MaxParallelism);
            }
            parallel = CapParallelism(parallel, dbOptions?.BackgroundPoolSize ?? DbOptions.DefaultBackgroundPoolSize);

            var costs = await RequestCosts.GetAsync(catalog, ct).ConfigureAwait(false);
            var tick = new Tick(s, now, followUpsOnly ? 0 : budget, parallel, costs, capacity?.PlayersPerCall ?? PlayerBatchSize);
            LastCapacity = capacity;
            LastTickUtc = now;
            LastStop = null;
            LastError = null;

            if (capacity is { Keys: 0 })
            {
                LastStop = "no_key";
            }
            else
            {
                await db.ExecuteAsync(
                    """
                    UPDATE crawl_queue SET queue_class = 1, last_outcome = 'expired',
                        followup_resource = NULL, followup_until_utc = NULL
                    WHERE queue_class = 2 AND (followup_until_utc IS NULL OR followup_until_utc <= @now OR @disabled)
                    """,
                    new { now = now.UtcDateTime, disabled = !s.CrawlerFollowUp }, ct).ConfigureAwait(false);
                await WorkFollowUpsAsync(tick, ct).ConfigureAwait(false);

                if (!followUpsOnly && tick.CanCall)
                {
                    await SeedAsync(tick, ct).ConfigureAwait(false);
                    if (s.CrawlerRefreshStored)
                        await SweepStoredAsync(tick, ct).ConfigureAwait(false);
                    await WorkAsync(tick, ct).ConfigureAwait(false);
                }
                if (budget <= 0)
                    LastStop = "budget";
            }

            if (tick.Spent > 0)
                await AddCallsAsync(day, tick.Spent, ct).ConfigureAwait(false);
            LastTickCalls = tick.Spent;
            LastStop ??= tick.Stop ?? tick.ListProblem;
            if (jobStatus is not null)
            {
                var next = now.AddSeconds(Math.Clamp(s.CrawlerTickSeconds, 5, 3600));
                // A kingdom list that could not be read is not a good tick: say so instead of advancing the last success.
                if (tick.ListProblem is { } problem)
                    await jobStatus.FailedAsync(Jobs.JobNames.Crawler, ListProblemText(problem), next, ct).ConfigureAwait(false);
                else
                    await jobStatus
                        .SucceededAsync(Jobs.JobNames.Crawler, next, await DueBacklogAsync(now, ct).ConfigureAwait(false), ct)
                        .ConfigureAwait(false);
            }

            return tick.Spent;
        }
        catch (Exception ex) when (jobStatus is not null && !ct.IsCancellationRequested)
        {
            await jobStatus
                .FailedAsync(Jobs.JobNames.Crawler, ex, now.AddSeconds(retrySeconds), CancellationToken.None)
                .ConfigureAwait(false);
            throw;
        }
        finally
        {
            _tickGate.Release();
        }
    }

    /// <summary>
    /// The most calls a tick runs at once: the background pool less <see cref="BackgroundPoolHeadroom"/> connections, never
    /// below 1, so a small pool still crawls and a large one does not take every background connection.
    /// </summary>
    internal static int CapParallelism(int wanted, int backgroundPoolSize) =>
        Math.Max(1, Math.Min(wanted, backgroundPoolSize - BackgroundPoolHeadroom));

    private static string ListProblemText(string problem) =>
        problem == "list_rejected"
            ? "MightPulse rejected the kingdom-list request (list_rejected), so no new kingdoms were queued. Check the API keys and the crawler settings."
            : "The kingdom list could not be fetched from MightPulse (list_failed), so no new kingdoms were queued. Check the API keys and whether MightPulse is reachable.";

    /// <summary>Queued resources whose time has come (counted up to a cap), for the Overview. Null when it cannot be counted.</summary>
    private async Task<long?> DueBacklogAsync(DateTimeOffset now, CancellationToken ct)
    {
        try
        {
            return await db.ExecuteScalarAsync<long>(
                    "SELECT COUNT(*) FROM (SELECT 1 FROM crawl_queue WHERE due_utc <= @now LIMIT 100000) due",
                    new { now = now.UtcDateTime },
                    ct
                )
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogWarning(ex, "Counting the crawler backlog failed");
            return null;
        }
    }

    /// <summary>One tick's budget, shared by the parallel workers. Thread-safe.</summary>
    private sealed class Tick(SiteSettings s, DateTimeOffset now, int budget, int parallelism, RequestCosts costs, int playersPerCall)
    {
        public int Parallelism { get; } = parallelism;
        public RequestCosts Costs { get; } = costs;

        /// <summary>The longest list of players for one call. Only a list billed per ID is worth keeping short.</summary>
        public int PlayersPerCall { get; } = costs.PlayersPerId ? Math.Clamp(playersPerCall, 1, PlayerBatchSize) : PlayerBatchSize;

        /// <summary>
        /// Whether an alliance is fetched with all its members in one call. Only while that call is billed as one request: billed per
        /// member it saves nothing over lists of players, and it uses up the account's minute, which visitors need too.
        /// </summary>
        public bool MembersInOneCall => S.CrawlerPlayerDetails && S.CrawlerAllianceMembersFull && !Costs.MembersPerMember;

        private readonly object _gate = new();
        private int _spent;
        private string? _stop;

        public SiteSettings S { get; } = s;
        public DateTimeOffset Now { get; } = now;
        public int Budget { get; } = budget;

        public int Spent
        {
            get
            {
                lock (_gate)
                    return _spent;
            }
        }

        public string? Stop
        {
            get
            {
                lock (_gate)
                    return _stop;
            }
            set
            {
                lock (_gate)
                    _stop ??= value; // the first reason wins
            }
        }

        /// <summary>Why the kingdom list could not be read this tick (shown in admin; the rest of the tick goes on).</summary>
        public string? ListProblem { get; set; }

        public bool CanCall
        {
            get
            {
                lock (_gate)
                    return _stop is null && _spent < Budget;
            }
        }

        /// <summary>Takes what a call costs from the budget, or false when that does not fit or the tick stopped.</summary>
        public bool TryTake(int requests, bool followUp = false)
        {
            lock (_gate)
            {
                if (_stop is not null || (!followUp && _spent + requests > Budget))
                    return false;
                _spent += requests;
                return true;
            }
        }

        /// <summary>Gives back a call that was not made (no key, breaker open, cached-only) or was free.</summary>
        public void GiveBack(int requests)
        {
            lock (_gate)
                _spent -= requests;
        }

        public TimeSpan Interval => TimeSpan.FromHours(Math.Clamp(S.CrawlerIntervalHours, 1, 720));
    }

    // ------------------------------------------------------------------ seeding --

    private async Task SeedAsync(Tick t, CancellationToken ct)
    {
        switch (t.S.CrawlerScope)
        {
            case CrawlerScope.Home:
                if (t.S.HomeKingdomId is { } home)
                    await EnqueueAsync([new KingdomResource(home).Key], t.Now, ct).ConfigureAwait(false);
                break;
            case CrawlerScope.List:
                await EnqueueAsync(
                        t.S.CrawlerKingdoms.Where(k => IdParsing.IsValidKingdomId(k)).Select(k => new KingdomResource(k).Key).ToList(),
                        t.Now,
                        ct
                    )
                    .ConfigureAwait(false);
                break;
            case CrawlerScope.All:
                await ListAllKingdomsAsync(t, ct).ConfigureAwait(false);
                break;
        }
    }

    /// <summary>Reads one page of the kingdom list per tick until the whole list is read, then again after the interval.</summary>
    private async Task ListAllKingdomsAsync(Tick t, CancellationToken ct)
    {
        var size = Math.Clamp(t.S.CrawlerKingdomPageSize, 1, KingdomsPageResource.MaxSize);
        var sizeText = size.ToString(CultureInfo.InvariantCulture);
        if (await StateAsync(StateAllPageSize, ct).ConfigureAwait(false) != sizeText)
        {
            // A page number only locates the same kingdoms at the page size that produced it.
            await db.ExecuteAsync(
                "DELETE FROM crawl_state WHERE name IN (@page, @listed)",
                new { page = StateAllPage, listed = StateAllListed },
                ct
            ).ConfigureAwait(false);
            await SetStateAsync(StateAllPageSize, sizeText, t.Now, ct).ConfigureAwait(false);
        }

        var listed = await StateAsync(StateAllListed, ct).ConfigureAwait(false);
        if (
            listed is not null
            && DateTimeOffset.TryParse(listed, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at)
            && t.Now - at < t.Interval
        )
            return;
        if (!t.CanCall)
            return;

        var page = int.TryParse(
            await StateAsync(StateAllPage, ct).ConfigureAwait(false),
            NumberStyles.None,
            CultureInfo.InvariantCulture,
            out var p
        )
            ? p
            : 1;
        var result = await CallAsync(t, new KingdomsPageResource(page, size), ct).ConfigureAwait(false);
        if (result is null)
            return; // the tick stopped (no key, quota, budget); it says why
        if (result.Status != MightPulseStatus.Ok || result.Value is not KingdomPage list)
        {
            // Without this the page stayed at 1 forever with nothing on screen saying why.
            t.ListProblem = result.Status == MightPulseStatus.InvalidRequest ? "list_rejected" : "list_failed";
            logger?.LogWarning(
                "The crawler could not read kingdom list page {Page} (size {Size}): {Status} {Error}",
                page,
                size,
                result.Status,
                result.ErrorCode
            );
            return;
        }

        await EnqueueAsync(
                (list.Kingdoms ?? [])
                    .Where(k => k.Kid is > 0 and <= int.MaxValue)
                    .Select(k => (int)k.Kid!.Value)
                    .Where(IdParsing.IsValidKingdomId)
                    .Select(k => new KingdomResource(k).Key)
                    .ToList(),
                t.Now,
                ct
            )
            .ConfigureAwait(false);
        if (list.Pages is not { } pages || page >= pages || (list.Kingdoms?.Count ?? 0) == 0)
        {
            await SetStateAsync(StateAllPage, "1", t.Now, ct).ConfigureAwait(false);
            await SetStateAsync(StateAllListed, t.Now.ToString("O", CultureInfo.InvariantCulture), t.Now, ct).ConfigureAwait(false);
        }
        else
        {
            await SetStateAsync(StateAllPage, (page + 1).ToString(CultureInfo.InvariantCulture), t.Now, ct).ConfigureAwait(false);
        }
    }

    /// <summary>Every stored copy older than the interval joins the queue ("refresh everything").</summary>
    private async Task SweepStoredAsync(Tick t, CancellationToken ct)
    {
        var stale = await store.StaleKeysAsync(t.Now - t.Interval, 2000, ct).ConfigureAwait(false);
        // Batch copies are the crawler's own by-products (split into players right away); list pages are re-read by seeding. A key
        // that no longer parses (a list page longer than the API gives) would be dropped from the queue and added again every tick.
        await EnqueueAsync(
                stale.Where(k => !k.StartsWith("players:", StringComparison.Ordinal) && MightPulseResource.TryParse(k, out _)).ToList(),
                t.Now,
                ct
            )
            .ConfigureAwait(false);
    }

    // ------------------------------------------------------------------ working --

    private sealed class QueueRow
    {
        public string ResourceKey { get; set; } = "";
        public string Kind { get; set; } = "";
        public int Attempts { get; set; }
        public string? LastOutcome { get; set; }
        public string? FollowUpResource { get; set; }
        public DateTime? FollowUpUntilUtc { get; set; }
    }

    private async Task WorkFollowUpsAsync(Tick t, CancellationToken ct)
    {
        var rows = await db.QueryAsync<QueueRow>(
            """
            SELECT q.resource_key AS ResourceKey, q.kind AS Kind, q.attempts AS Attempts,
                   q.last_outcome AS LastOutcome, q.followup_resource AS FollowUpResource,
                   q.followup_until_utc AS FollowUpUntilUtc
            FROM crawl_queue q
            JOIN (
                SELECT followup_resource, MIN(followup_until_utc) AS expires_utc
                FROM crawl_queue WHERE queue_class = 2 AND followup_resource IS NOT NULL
                GROUP BY followup_resource HAVING MAX(due_utc) <= @now
                ORDER BY expires_utc, followup_resource LIMIT 2000
            ) ready ON q.followup_resource = ready.followup_resource
            WHERE q.queue_class = 2
            ORDER BY ready.expires_utc, q.followup_resource, q.resource_key
            """,
            new { now = t.Now.UtcDateTime }, ct: ct).ConfigureAwait(false);

        foreach (var group in rows.GroupBy(row => row.FollowUpResource!))
        {
            if (t.Stop is not null)
                break;
            if (group.Any(row => row.FollowUpUntilUtc <= AtOrAfterTick(t).UtcDateTime))
                continue;
            if (!MightPulseResource.TryParse(group.Key, out var resource) || resource is null || !resource.HasFreeFollowUp)
            {
                // Booked before that call was known to be charged in full: it joins the paid work now, or it would wake the loop until
                // it expires.
                await db.ExecuteAsync(
                    "UPDATE crawl_queue SET queue_class = 1, last_outcome = 'expired', followup_resource = NULL, followup_until_utc = NULL "
                        + "WHERE queue_class = 2 AND followup_resource = @key",
                    new { key = group.Key }, ct).ConfigureAwait(false);
                continue;
            }

            if (resource is PlayersBatchResource batch)
                await PlayersAsync(t, group.ToList(), ct, batch).ConfigureAwait(false);
            else
                await ItemAsync(t, group.First(), ct, resource).ConfigureAwait(false);

            // A request that unexpectedly costs quota is recorded. Stop speculating once the paid budget is spent.
            if (t.Spent > 0 && t.Spent >= t.Budget)
                break;
        }
    }

    /// <summary>
    /// Fetches urgent revisits, never-attempted work, then other due work, with up to
    /// <see cref="SiteSettings.CrawlerParallelism"/> calls at once. Player
    /// rows go out up to 50 to a call. Each read takes at most what the budget left can cover, so rows are not fetched twice.
    /// </summary>
    private async Task WorkAsync(Tick t, CancellationToken ct)
    {
        var parallel = t.Parallelism;
        while (t.CanCall)
        {
            // Billed per ID every row is one request; billed per call one request covers a whole list of players.
            var room = Math.Max(0, t.Budget - t.Spent);
            var rowsPerRequest = t.Costs.PlayersPerId ? 1 : t.PlayersPerCall;
            var due = await DueAsync(t, (int)Math.Min(2000, (long)room * rowsPerRequest), ct).ConfigureAwait(false);
            if (due.Count == 0)
                return;

            // Work units: one item per call, players grouped into lists; no more units than the budget left covers.
            var units = new List<List<QueueRow>>();
            List<QueueRow>? players = null;
            foreach (var row in due)
            {
                if (row.Kind == "player" && row.ResourceKey.StartsWith("player:governor:", StringComparison.Ordinal))
                {
                    if (players is null || players.Count == t.PlayersPerCall)
                    {
                        players = [];
                        units.Add(players);
                    }
                    players.Add(row);
                }
                else
                {
                    units.Add([row]);
                }
            }
            units = units.Take(room).ToList();
            if (units.Count == 0)
                return;

            await Parallel
                .ForEachAsync(
                    units,
                    new ParallelOptions { MaxDegreeOfParallelism = parallel, CancellationToken = ct },
                    async (unit, token) =>
                    {
                        if (!t.CanCall)
                            return;
                        if (unit[0].ResourceKey.StartsWith("player:governor:", StringComparison.Ordinal))
                            await PlayersAsync(t, unit, token).ConfigureAwait(false);
                        else
                            await ItemAsync(t, unit[0], token).ConfigureAwait(false);
                    }
                )
                .ConfigureAwait(false);
            // Every row fetched was rescheduled; rows left due (the tick stopped) are read again next tick.
        }
    }

    private async Task<List<QueueRow>> DueAsync(Tick t, int take, CancellationToken ct)
    {
        var rows = new List<QueueRow>(take);
        var now = t.Now.UtcDateTime;
        var overdueHours = Math.Clamp(t.S.CrawlerPriorityAfterOverdueHours, 0, 8760);
        var fetchHours = Math.Clamp(t.S.CrawlerPriorityAfterFetchHours, 0, 8760);
        var overdueCutoff = now.AddHours(-overdueHours);
        var fetchCutoff = now.AddHours(-fetchHours);

        async Task AddAsync(string predicate, string order, object args)
        {
            if (rows.Count == take)
                return;
            var found = await db.QueryAsync<QueueRow>(
                    "SELECT resource_key AS ResourceKey, kind AS Kind, attempts AS Attempts, last_outcome AS LastOutcome "
                        + "FROM crawl_queue WHERE " + predicate + " ORDER BY " + order + " LIMIT @take",
                    args,
                    ct: ct
                )
                .ConfigureAwait(false);
            rows.AddRange(found);
        }

        if (overdueHours > 0)
            await AddAsync(
                "queue_class = 1 AND due_utc <= @overdue",
                "due_utc, resource_key",
                new { overdue = overdueCutoff, take = take - rows.Count }
            ).ConfigureAwait(false);
        if (fetchHours > 0)
            await AddAsync(
                "queue_class = 1 AND last_fetched_utc <= @fetched AND due_utc <= @now"
                    + (overdueHours > 0 ? " AND due_utc > @overdue" : ""),
                "last_fetched_utc, due_utc, resource_key",
                new { fetched = fetchCutoff, now, overdue = overdueCutoff, take = take - rows.Count }
            ).ConfigureAwait(false);
        await AddAsync(
            "queue_class = 0 AND kind = 'kingdom' AND due_utc <= @now",
            "due_utc, resource_key",
            new { now, take = take - rows.Count }
        ).ConfigureAwait(false);
        await AddAsync(
            "queue_class = 0 AND kind <> 'kingdom' AND due_utc <= @now",
            "due_utc, resource_key",
            new { now, take = take - rows.Count }
        ).ConfigureAwait(false);
        await AddAsync(
            "queue_class = 1 AND due_utc <= @now"
                + (overdueHours > 0 ? " AND due_utc > @overdue" : "")
                + (fetchHours > 0 ? " AND (last_fetched_utc IS NULL OR last_fetched_utc > @fetched)" : ""),
            "due_utc, resource_key",
            new { now, overdue = overdueCutoff, fetched = fetchCutoff, take = take - rows.Count }
        ).ConfigureAwait(false);
        return rows;
    }

    private async Task ItemAsync(Tick t, QueueRow row, CancellationToken ct, MightPulseResource? followUp = null)
    {
        if (!MightPulseResource.TryParse(row.ResourceKey, out var resource) || resource is null)
        {
            await db.ExecuteAsync("DELETE FROM crawl_queue WHERE resource_key = @key", new { key = row.ResourceKey }, ct)
                .ConfigureAwait(false);
            return;
        }

        // With member details on, an alliance can come with every member's full details in the same call.
        var fetch = followUp ?? (resource is AllianceResource a && t.MembersInOneCall ? new AllianceMembersResource(a.Kid, a.Tag) : resource);
        var sentAt = AtOrAfterTick(t);
        var result = await CallAsync(t, fetch, ct, followUp is not null).ConfigureAwait(false);
        var receivedAt = AtOrAfterTick(t);
        if (result is null)
            return; // the tick stopped; the item stays due
        if (result.ErrorCode == ResilientMightPulseClient.NoRoomCode)
        {
            if (followUp is not null)
                await PostponeFollowUpAsync(t, followUp, ct).ConfigureAwait(false);
            return;
        }

        if (result.Status == MightPulseStatus.Ok && result.Value is AllianceMembersDto full && resource is AllianceResource alliance)
            await StoreMembersAsync(t, alliance, full, ct).ConfigureAwait(false);
        else if (result.Status == MightPulseStatus.Ok)
            await DiscoverAsync(t, resource, result.Value, ct).ConfigureAwait(false);
        await RescheduleAsync(t, row, result.Status, result.ErrorCode, sentAt, receivedAt, fetch, ct, result.UpdateQueued, result.RetryAfter).ConfigureAwait(false);
    }

    /// <summary>Full details for up to 50 players in one call, split into one stored copy per player.</summary>
    private async Task PlayersAsync(Tick t, List<QueueRow> rows, CancellationToken ct, PlayersBatchResource? followUp = null)
    {
        var ids = rows.Select(r => r.ResourceKey["player:governor:".Length..]).ToList();
        var batch = followUp ?? new PlayersBatchResource(ids);
        var sentAt = AtOrAfterTick(t);
        var result = await CallAsync(t, batch, ct, followUp is not null).ConfigureAwait(false);
        var receivedAt = AtOrAfterTick(t);
        if (result is null)
            return;
        if (result.ErrorCode == ResilientMightPulseClient.NoRoomCode)
        {
            // The parts cost the same as the whole, so what still fits this minute goes out. A free second look has to be the same
            // call again, so it waits.
            if (followUp is not null)
                await PostponeFollowUpAsync(t, followUp, ct).ConfigureAwait(false);
            else if (rows.Count > 1)
            {
                await PlayersAsync(t, rows[..(rows.Count / 2)], ct).ConfigureAwait(false);
                await PlayersAsync(t, rows[(rows.Count / 2)..], ct).ConfigureAwait(false);
            }
            return;
        }

        var found = new Dictionary<string, PlayerDto>(StringComparer.Ordinal);
        var dto = result.Status == MightPulseStatus.Ok ? result.Value as PlayersBatchDto : null;
        if (dto is not null)
        {
            foreach (var p in dto.Players ?? [])
            {
                if ((p.GovernorId ?? p.Player?.GovernorId) is not { } gid)
                    continue;
                var id = gid.ToString(CultureInfo.InvariantCulture);
                if (!ids.Contains(id))
                    continue;
                found[id] = p;
                await store
                    .SaveAsync(
                        new StoredCopy(
                            new PlayerResource(id, PlayerIdType.GovernorId).Key,
                            JsonSerializer.Serialize(p, MightPulseJson.Options),
                            MightPulseStatus.Ok,
                            receivedAt,
                            Math.Max(0, p.AgeSeconds ?? result.AgeSeconds ?? 0),
                            null,
                            null
                        ),
                        ct
                    )
                    .ConfigureAwait(false);
            }

            await store.DeleteAsync(batch.Key, ct).ConfigureAwait(false); // the per-player copies are what pages read
        }

        var unknown = PlayersBatchDto.IdsOf(dto?.NotFound);
        var failed = PlayersBatchDto.IdsOf(dto?.Failed);
        foreach (var row in rows)
        {
            var id = row.ResourceKey["player:governor:".Length..];
            found.TryGetValue(id, out var player);
            // Players the answer leaves out: no such player (asked again after the interval), not looked up this time (backs off),
            // or still being looked up.
            var status = player is not null ? MightPulseStatus.Ok
                : result.Status != MightPulseStatus.Ok ? result.Status
                : unknown.Contains(id) ? MightPulseStatus.NotFound
                : failed.Contains(id) ? MightPulseStatus.LookupFailed
                : MightPulseStatus.Pending;
            var queued = player is { Fresh: not null } or { Refresh: not null }
                ? Envelope.IsUpdateOnItsWay(player.Refresh, player.Fresh)
                : result.UpdateQueued;
            var delay = player?.RetryAfter is >= 0 and var seconds
                ? TimeSpan.FromSeconds(seconds)
                : dto?.RetryAfter is >= 0 and var batchSeconds
                    ? TimeSpan.FromSeconds(batchSeconds)
                    : result.RetryAfter;
            await RescheduleAsync(t, row, status, result.ErrorCode, sentAt, receivedAt, batch, ct, queued, delay).ConfigureAwait(false);
        }
    }

    /// <summary>The account that owes this free second look has no request left this minute: try again shortly, while it is still free.</summary>
    private Task PostponeFollowUpAsync(Tick t, MightPulseResource followUp, CancellationToken ct) =>
        db.ExecuteAsync(
            "UPDATE crawl_queue SET due_utc = @due WHERE queue_class = 2 AND followup_resource = @key",
            new { due = (AtOrAfterTick(t) + MinFollowUpDelay).UtcDateTime, key = followUp.Key },
            ct
        );

    private DateTimeOffset AtOrAfterTick(Tick tick)
    {
        var now = time.GetUtcNow();
        return now > tick.Now ? now : tick.Now;
    }

    /// <summary>
    /// One API call through the refresher, or null when the tick must stop (no key, breaker open, quota, budget). A list of players, or
    /// a free second look, that does not fit this minute does not stop it: the answer then carries
    /// <see cref="ResilientMightPulseClient.NoRoomCode"/> and nothing was sent.
    /// </summary>
    private async Task<MightPulseResult<object>?> CallAsync(Tick t, MightPulseResource resource, CancellationToken ct, bool followUp = false)
    {
        var requests = t.Costs.Of(resource).Requests;
        if (!t.TryTake(requests, followUp))
            return null;
        using var source = ApiCallSource.Use(ApiCallSource.Crawler);
        var result = await refresher.RefreshAsync(resource, CallPriority.Background, null, ct).ConfigureAwait(false);
        if (result.ErrorCode is { } code && NoCallErrors.Contains(code))
        {
            t.GiveBack(requests);
            if (code == ResilientMightPulseClient.NoRoomCode && (requests > 1 || followUp))
                return result;
            t.Stop = code;
            return null;
        }

        // The API is switched off or refuses this kind, so nothing was sent. It still counts as one: a tick must not run through the
        // whole queue.
        if (result.ErrorCode is "api_off" or "locally_refused")
            t.GiveBack(requests - 1);
        if (result.FreeCall)
            t.GiveBack(requests); // A confirmed free response does not count against the crawler budget.
        if (result.Status == MightPulseStatus.QuotaExhausted)
        {
            t.Stop = "quota";
            return null;
        }

        return result;
    }

    /// <summary>What an Ok fetch leads to: a kingdom's top alliances (and its top-players board), an alliance's members.</summary>
    private async Task DiscoverAsync(Tick t, MightPulseResource resource, object? value, CancellationToken ct)
    {
        switch (resource, value)
        {
            case (KingdomResource k, KingdomDetailDto kd):
                // The kingdom answer carries every board: alliances from each alliance board (power and kills).
                var allianceBoards = (kd.Boards ?? []).Where(IsAllianceBoard).ToList();
                if (allianceBoards.Count == 0)
                    await EnqueueAsync([new RanksResource(k.Kid, AllianceBoard).Key], t.Now, ct).ConfigureAwait(false);
                foreach (var allianceBoard in allianceBoards)
                    await EnqueueAlliancesAsync(t, k.Kid, allianceBoard, ct).ConfigureAwait(false);
                // Players in no alliance are never reached through an alliance: take them from the player boards.
                if (t.S.CrawlerPlayerDetails && t.S.CrawlerUnaffiliatedPlayers)
                    await EnqueueAsync(UnaffiliatedPlayers(kd.Boards ?? []), t.Now, ct).ConfigureAwait(false);
                // The kingdom answer normally carries its top-players board already; only fetch it separately when missing.
                if (t.S.CrawlerTopPlayers && kd.Boards?.Any(b => b.Key == PlayerBoard) != true)
                    await EnqueueAsync([new RanksResource(k.Kid, PlayerBoard).Key], t.Now, ct).ConfigureAwait(false);
                break;
            case (RanksResource { Board: AllianceBoard } r, RanksDto rd):
                if ((rd.Boards?.FirstOrDefault() ?? rd.Board) is { } b)
                    await EnqueueAlliancesAsync(t, r.Kid, b, ct).ConfigureAwait(false);
                break;
            case (AllianceResource, AllianceDto a) when t.S.CrawlerPlayerDetails:
                await EnqueueAsync(
                        (a.Members ?? [])
                            .Where(m => m.GovernorId is not null)
                            .Select(m => m.GovernorId!.Value.ToString(CultureInfo.InvariantCulture))
                            .Where(id => IdParsing.TryParseGovernorId(id, out _))
                            .Select(id => new PlayerResource(id, PlayerIdType.GovernorId).Key)
                            .ToList(),
                        t.Now,
                        ct
                    )
                    .ConfigureAwait(false);
                break;
        }
    }

    /// <summary>
    /// Stores an alliance fetched with its members' full details (the roster copy and one copy per member). Members
    /// already queued on their own are done too, so they are not fetched again 50 to a call.
    /// </summary>
    private async Task StoreMembersAsync(Tick t, AllianceResource alliance, AllianceMembersDto dto, CancellationToken ct)
    {
        var ids = await AllianceMembers.SaveAsync(store, alliance, dto, t.Now, ct).ConfigureAwait(false);
        mightPulseCache?.Remove(alliance.Key);
        if (ids.Count == 0)
            return;
        // One named placeholder per key (@k0, @k1, ...), every value passed as a parameter.
        foreach (var chunk in ids.Chunk(500))
        {
            var args = new Dapper.DynamicParameters();
            args.Add("due", (t.Now + t.Interval).UtcDateTime);
            args.Add("now", t.Now.UtcDateTime);
            var names = new List<string>(chunk.Length);
            for (var i = 0; i < chunk.Length; i++)
            {
                names.Add("@k" + i.ToString(CultureInfo.InvariantCulture));
                args.Add("k" + i.ToString(CultureInfo.InvariantCulture), new PlayerResource(chunk[i], PlayerIdType.GovernorId).Key);
            }

            await db.ExecuteAsync(
                    "UPDATE crawl_queue SET due_utc = @due, attempts = 0, queue_class = 1, last_attempt_utc = @now, last_fetched_utc = @now, last_outcome = 'ok' "
                        + "WHERE resource_key IN ("
                        + string.Join(", ", names)
                        + ")",
                    args,
                    ct
                )
                .ConfigureAwait(false);
        }
    }

    private static bool IsAllianceBoard(RankBoardDto b) =>
        LeaderboardCatalog.All.FirstOrDefault(c => c.Slug == b.Key) is { } known ? known.IsAllianceBoard : b.Kind == "alliance";

    /// <summary>Player keys of everyone on the player boards who is in no alliance.</summary>
    public static IReadOnlyList<string> UnaffiliatedPlayers(IEnumerable<RankBoardDto> boards) =>
        boards
            .Where(b => !IsAllianceBoard(b))
            .SelectMany(b => b.Rows ?? [])
            .Where(r => string.IsNullOrWhiteSpace(r.AllianceAbbr) && r.Aid is null or 0 && r.GovernorId is > 0)
            .Select(r => r.GovernorId!.Value.ToString(CultureInfo.InvariantCulture))
            .Where(id => IdParsing.TryParseGovernorId(id, out _))
            .Distinct(StringComparer.Ordinal)
            .Select(id => new PlayerResource(id, PlayerIdType.GovernorId).Key)
            .ToList();

    private Task EnqueueAlliancesAsync(Tick t, int kid, RankBoardDto board, CancellationToken ct) =>
        EnqueueAsync(
            (board.Rows ?? [])
                .OrderBy(r => r.Rank)
                .Take(Math.Clamp(t.S.CrawlerAlliancesPerKingdom, 0, 100))
                .Select(r => IdParsing.TryParseAllianceTag(r.Abbr, out var tag) ? new AllianceResource((int?)r.Kid ?? kid, tag).Key : null)
                .OfType<string>()
                .ToList(),
            t.Now,
            ct
        );

    /// <summary>
    /// When the row is due next. An answer that leaves an update running at MightPulse (an old copy while it updates, or a
    /// new player still being looked up) is fetched once more after its <c>retry_after</c>: that call is free within 10
    /// minutes and brings back the update. A row already on its follow-up goes back to the normal schedule. A call that is never
    /// free (<see cref="MightPulseResource.HasFreeFollowUp"/>) gets no follow-up.
    /// </summary>
    private async Task RescheduleAsync(
        Tick t,
        QueueRow row,
        MightPulseStatus status,
        string? error,
        DateTimeOffset sentAt,
        DateTimeOffset receivedAt,
        MightPulseResource fetched,
        CancellationToken ct,
        bool updateQueued = false,
        TimeSpan? retryAfter = null
    )
    {
        var (key, attempts) = (row.ResourceKey, row.Attempts);
        var retry = TimeSpan.FromMinutes(Math.Clamp(t.S.CrawlerRetryMinutes, 1, 1440));
        var followUpAt = receivedAt + Max(MinFollowUpDelay, retryAfter ?? TimeSpan.FromMinutes(1));
        var expiresAt = sentAt.AddMinutes(10);
        var followUp = t.S.CrawlerFollowUp && fetched.HasFreeFollowUp && row.LastOutcome != QueuedOutcome && followUpAt <= sentAt + MaxFollowUpDelay;
        // The base delay first, then doubled per attempt, never past the interval.
        TimeSpan BackOff(int doublings) => Min(t.Interval, retry * Math.Pow(2, Math.Clamp(doublings, 0, 16)));
        (DateTimeOffset due, int tries, string outcome) = status switch
        {
            MightPulseStatus.Ok when updateQueued && followUp => (followUpAt, 0, QueuedOutcome),
            MightPulseStatus.Pending when retryAfter is not null && followUp => (followUpAt, attempts + 1, QueuedOutcome),
            MightPulseStatus.Ok => (t.Now + t.Interval, 0, "ok"),
            MightPulseStatus.NotFound => (t.Now + t.Interval, 0, "notfound"),
            // The first attempt may have been the one whose follow-up this is, so doubling starts one later.
            MightPulseStatus.Pending => (t.Now + BackOff(attempts - 1), attempts + 1, "pending"),
            _ => (
                t.Now + BackOff(attempts),
                attempts + 1,
                (error ?? status.ToString()).ToLowerInvariant()
            ),
        };
        await db.ExecuteAsync(
                "UPDATE crawl_queue SET due_utc = @due, attempts = @tries, queue_class = @class, last_attempt_utc = @now, "
                    + "followup_resource = @followupResource, followup_until_utc = @followupUntil, "
                    + "last_fetched_utc = CASE WHEN @stored = 1 THEN @now ELSE last_fetched_utc END, last_outcome = @outcome "
                    + "WHERE resource_key = @key",
                new
                {
                    due = due.UtcDateTime,
                    tries,
                    now = receivedAt.UtcDateTime,
                    outcome = outcome.Length > 30 ? outcome[..30] : outcome,
                    @class = outcome == QueuedOutcome ? 2 : 1,
                    stored = status == MightPulseStatus.Ok ? 1 : 0,
                    followupResource = outcome == QueuedOutcome ? fetched.Key : null,
                    followupUntil = outcome == QueuedOutcome ? expiresAt.UtcDateTime : (DateTime?)null,
                    key,
                },
                ct
            )
            .ConfigureAwait(false);
    }

    private static TimeSpan Min(TimeSpan a, TimeSpan b) => a < b ? a : b;

    private static TimeSpan Max(TimeSpan a, TimeSpan b) => a > b ? a : b;

    // ------------------------------------------------------------------ storage --

    /// <summary>Adds keys that are not queued yet, due now. Keys already queued keep their schedule.</summary>
    public async Task EnqueueAsync(IReadOnlyList<string> keys, DateTimeOffset now, CancellationToken ct = default)
    {
        foreach (var chunk in keys.Distinct(StringComparer.Ordinal).Chunk(500))
        {
            var args = new Dapper.DynamicParameters();
            var values = new List<string>();
            for (var i = 0; i < chunk.Length; i++)
            {
                values.Add($"(@k{i}, @kind{i}, @now, @now)");
                args.Add($"k{i}", chunk[i]);
                args.Add($"kind{i}", chunk[i].Split(':', 2)[0]);
            }

            args.Add("now", now.UtcDateTime);
            await db.ExecuteAsync(
                    "INSERT IGNORE INTO crawl_queue (resource_key, kind, due_utc, discovered_utc) VALUES " + string.Join(',', values),
                    args,
                    ct
                )
                .ConfigureAwait(false);
        }
    }

    public Task ClearQueueAsync(CancellationToken ct = default) =>
        db.ExecuteAsync("DELETE FROM crawl_queue; DELETE FROM crawl_state", null, ct);

    /// <summary>Makes everything queued due now and forgets when the kingdom list was last read.</summary>
    public async Task ReseedAsync(DateTimeOffset now, CancellationToken ct = default)
    {
        await db.ExecuteAsync("UPDATE crawl_queue SET due_utc = @now; DELETE FROM crawl_state", new { now = now.UtcDateTime }, ct);
    }

    private Task<int> CallsOnAsync(DateOnly day, CancellationToken ct) =>
        db.ExecuteScalarAsync<int>(
            "SELECT COALESCE((SELECT calls FROM crawl_calls WHERE day = @day), 0)",
            new { day = day.ToDateTime(TimeOnly.MinValue) },
            ct
        );

    private Task AddCallsAsync(DateOnly day, int calls, CancellationToken ct) =>
        db.ExecuteAsync(
            "INSERT INTO crawl_calls (day, calls) VALUES (@day, @calls) AS new ON DUPLICATE KEY UPDATE calls = crawl_calls.calls + new.calls",
            new { day = day.ToDateTime(TimeOnly.MinValue), calls },
            ct
        );

    private Task<string?> StateAsync(string name, CancellationToken ct) =>
        db.QuerySingleOrDefaultAsync<string>("SELECT value FROM crawl_state WHERE name = @name", new { name }, ct: ct);

    private Task SetStateAsync(string name, string value, DateTimeOffset now, CancellationToken ct) =>
        db.ExecuteAsync(
            "INSERT INTO crawl_state (name, value, updated_utc) VALUES (@name, @value, @now) AS new "
                + "ON DUPLICATE KEY UPDATE value = new.value, updated_utc = new.updated_utc",
            new
            {
                name,
                value,
                now = now.UtcDateTime,
            },
            ct
        );

    public async Task<CrawlerStats> StatsAsync(CancellationToken ct = default)
    {
        var now = time.GetUtcNow();
        // Only the GROUP BY over the whole queue is cached; the state reads below stay live.
        var ttl = TimeSpan.FromSeconds((await settings.GetAsync(ct)).SummaryCacheSeconds);
        var kinds = await cache.GetOrAddAsync(
            "crawler|kinds",
            ttl,
            async () =>
                await db.QueryAsync<KindRow>(
                    "SELECT kind AS Kind, COUNT(*) AS Total, COALESCE(SUM(due_utc <= @now), 0) AS Due FROM crawl_queue GROUP BY kind ORDER BY COUNT(*) DESC",
                    new { now = now.UtcDateTime },
                    ct: ct
                )
        );
        var page = int.TryParse(await StateAsync(StateAllPage, ct), NumberStyles.None, CultureInfo.InvariantCulture, out var p)
            ? p
            : (int?)null;
        var listed =
            await StateAsync(StateAllListed, ct) is { } l
            && DateTimeOffset.TryParse(l, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at)
                ? at
                : (DateTimeOffset?)null;
        return new CrawlerStats(
            kinds.Select(k => new CrawlerKindStats(k.Kind, k.Total, (long)k.Due)).ToList(),
            await CallsOnAsync(DateOnly.FromDateTime(now.UtcDateTime), ct),
            LastTickUtc,
            LastTickCalls,
            LastStop,
            LastError,
            page,
            listed
        );
    }

    private sealed class KindRow
    {
        public string Kind { get; set; } = "";
        public long Total { get; set; }
        public decimal Due { get; set; }
    }
}

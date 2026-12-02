using Kingshot_Utils.Data;
using Kingshot_Utils.Data.Reset;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Search;

public enum SearchRebuildState
{
    Idle,
    Running,
    Done,
    Failed,
    Stopped,
}

/// <summary>
/// Where the last (or current) rebuild stands. <see cref="Total"/> is null until the copies have been counted.
/// <see cref="RatePerMinute"/> and <see cref="EtaUtc"/> come from the copies read so far and the time since the start;
/// both are null until at least one copy has been read (the estimate only while running).
/// </summary>
public sealed record SearchRebuildStatus(
    SearchRebuildState State,
    long Processed,
    long? Total,
    DateTimeOffset? StartedUtc,
    DateTimeOffset? FinishedUtc,
    string? Error,
    double? RatePerMinute = null,
    DateTimeOffset? EtaUtc = null
);

/// <summary>Runs an owner's search rebuild in the background with progress shared by all app nodes.</summary>
public sealed class SearchRebuildJob(
    SearchIndex index,
    StoredResourceStore store,
    IMySqlDb db,
    TimeProvider time,
    ILogger<SearchRebuildJob>? logger = null,
    ISiteSettingsService? settings = null,
    Jobs.JobStatus? jobStatus = null
) : IHostedService, IDisposable
{
    public const int MinWorkers = 1;
    public const int MaxWorkers = 16;

    private readonly Lock _gate = new();
    private readonly CancellationTokenSource _stopping = new();
    private Task _running = Task.CompletedTask;
    private bool _disposed;
    private long _processed;
    private long _total;

    public int BatchSize { get; set; } = SearchIndex.DefaultRebuildBatch;

    /// <summary>Workers indexing at once. Null takes the owner's setting (<c>SearchRebuildWorkers</c>); a test sets it directly.</summary>
    public int? Workers { get; set; }

    private sealed class StatusRow
    {
        public string State { get; set; } = "Idle";
        public long Processed { get; set; }
        public long? Total { get; set; }
        public DateTime? StartedUtc { get; set; }
        public DateTime? FinishedUtc { get; set; }
        public string? Error { get; set; }
    }

    public async Task<SearchRebuildStatus> StatusAsync(CancellationToken ct = default)
    {
        var row = await db.QuerySingleOrDefaultAsync<StatusRow>(
            """
            SELECT IF(state = 'Running' AND lease_until_utc <= UTC_TIMESTAMP(6), 'Failed', state) AS State,
                   processed, total, started_utc AS StartedUtc,
                   IF(state = 'Running' AND lease_until_utc <= UTC_TIMESTAMP(6), lease_until_utc, finished_utc) AS FinishedUtc,
                   IF(state = 'Running' AND lease_until_utc <= UTC_TIMESTAMP(6), 'Stopped: the rebuild lease expired.', error) AS Error
            FROM search_rebuild_state WHERE id = 1
            """,
            ct: ct
        );
        if (row is null)
            return new SearchRebuildStatus(SearchRebuildState.Idle, 0, null, null, null, null);
        var state = Enum.Parse<SearchRebuildState>(row.State);
        var started = Utc(row.StartedUtc);
        var finished = Utc(row.FinishedUtc);
        var (rate, eta) = Estimate(state, row.Processed, row.Total, started, finished, time.GetUtcNow());
        return new SearchRebuildStatus(state, row.Processed, row.Total, started, finished, row.Error, rate, eta);
    }

    /// <summary>Copies per minute and the expected finish time, from the copies read and the time spent. Null until a copy has been read.</summary>
    internal static (double? RatePerMinute, DateTimeOffset? EtaUtc) Estimate(
        SearchRebuildState state,
        long processed,
        long? total,
        DateTimeOffset? started,
        DateTimeOffset? finished,
        DateTimeOffset now
    )
    {
        if (processed <= 0 || started is not { } begin)
            return (null, null);
        var elapsed = (state == SearchRebuildState.Running ? now : finished ?? now) - begin;
        if (elapsed <= TimeSpan.Zero)
            return (null, null);
        var rate = processed / elapsed.TotalMinutes;
        if (state != SearchRebuildState.Running || total is not { } all)
            return (rate, null);
        var left = Math.Max(0, all - processed);
        return (rate, now + TimeSpan.FromMinutes(left / rate));
    }

    private static DateTimeOffset? Utc(DateTime? value) =>
        value is { } timestamp ? new DateTimeOffset(DateTime.SpecifyKind(timestamp, DateTimeKind.Utc)) : null;

    /// <summary>The current (or last) local rebuild.</summary>
    public Task Completion
    {
        get
        {
            lock (_gate)
                return _running;
        }
    }

    /// <summary>Starts a rebuild. False when one is already running, a data wipe is running, or the site is stopping.</summary>
    public async Task<bool> TryStartAsync(CancellationToken ct = default)
    {
        CancellationToken stopping;
        lock (_gate)
        {
            if (_disposed || _stopping.IsCancellationRequested)
                return false;
            stopping = _stopping.Token;
        }

        if (await DataReset.IsRunningAsync(db, ct))
            return false;
        var token = Guid.NewGuid().ToString("N");
        var started = time.GetUtcNow().UtcDateTime;
        var acquired = await db.ExecuteAsync(
            """
            UPDATE search_rebuild_state SET state = 'Running', processed = 0, total = NULL,
                started_utc = @started, finished_utc = NULL, error = NULL, stop_requested = 0,
                lease_token = @token, lease_until_utc = UTC_TIMESTAMP(6) + INTERVAL 2 MINUTE
            WHERE id = 1 AND (state <> 'Running' OR lease_until_utc <= UTC_TIMESTAMP(6))
            """,
            new { token, started },
            ct
        );
        if (acquired == 0)
            return false;

        // The wipe takes its own lease first and then looks here, so one of two racing starts sees the other.
        if (await DataReset.IsRunningAsync(db, ct))
        {
            await db.ExecuteAsync(
                "UPDATE search_rebuild_state SET state = 'Idle', lease_token = NULL, lease_until_utc = NULL WHERE id = 1 AND lease_token = @token",
                new { token },
                CancellationToken.None
            );
            return false;
        }

        _processed = 0;
        _total = 0;
        if (jobStatus is not null)
            await jobStatus.StartedAsync(Jobs.JobNames.SearchRebuild, CancellationToken.None);
        lock (_gate)
            _running = Task.Run(() => RunAsync(token, stopping), CancellationToken.None);
        return true;
    }

    /// <summary>
    /// Asks the running rebuild (on any node) to stop. The workers finish the copy each is indexing, then it ends as
    /// <see cref="SearchRebuildState.Stopped"/>. False when none is running.
    /// </summary>
    public async Task<bool> RequestStopAsync(CancellationToken ct = default)
    {
        await db.ExecuteAsync(
            "UPDATE search_rebuild_state SET stop_requested = 1 WHERE id = 1 AND state = 'Running' AND lease_until_utc > UTC_TIMESTAMP(6)",
            ct: ct
        );
        return (await StatusAsync(ct)).State == SearchRebuildState.Running;
    }

    private async Task<int> WorkerCountAsync(CancellationToken ct)
    {
        var workers = Workers ?? (settings is null ? 4 : (await settings.GetAsync(ct)).SearchRebuildWorkers);
        return Math.Clamp(workers, MinWorkers, MaxWorkers);
    }

    private async Task RunAsync(string token, CancellationToken ct)
    {
        using var work = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var heartbeat = KeepLeaseAsync(token, work);
        string? error = null;
        var wasStopped = false;
        try
        {
            var workers = await WorkerCountAsync(work.Token);
            var total = await store.CountAsync(work.Token);
            Volatile.Write(ref _total, total);
            await db.ExecuteAsync(
                "UPDATE search_rebuild_state SET total = @total WHERE id = 1 AND lease_token = @token",
                new { token, total },
                work.Token
            );
            var result = await index.RebuildAsync(
                store,
                BatchSize,
                workers,
                // Workers report out of order; keep the largest count.
                (processed, cancellation) =>
                {
                    Volatile.Write(ref _processed, Math.Max(Volatile.Read(ref _processed), processed));
                    return db.ExecuteAsync(
                        "UPDATE search_rebuild_state SET processed = GREATEST(processed, @processed) WHERE id = 1 AND lease_token = @token",
                        new { token, processed },
                        cancellation
                    );
                },
                async cancellation =>
                    await db.ExecuteScalarAsync<long>(
                        "SELECT stop_requested FROM search_rebuild_state WHERE id = 1 AND lease_token = @token",
                        new { token },
                        cancellation
                    ) == 1,
                work.Token
            );
            wasStopped = result.Stopped;
            logger?.LogInformation(
                "Search index rebuild {Outcome} after {Count} stored copies with {Workers} workers",
                wasStopped ? "stopped" : "finished",
                result.Read,
                workers
            );
        }
        catch (Exception ex)
        {
            var shutdown = ex is OperationCanceledException && ct.IsCancellationRequested;
            error = shutdown ? "Stopped: the site shut down." : ex.Message;
            if (!shutdown)
                logger?.LogWarning(ex, "Rebuilding the search index failed");
        }
        finally
        {
            await work.CancelAsync();
            await heartbeat;
        }

        try
        {
            var finished = time.GetUtcNow().UtcDateTime;
            await db.ExecuteAsync(
                """
                UPDATE search_rebuild_state SET state = @state, error = @error, stop_requested = 0,
                    finished_utc = @finished, lease_token = NULL, lease_until_utc = NULL
                WHERE id = 1 AND lease_token = @token
                """,
                new
                {
                    token,
                    state = error is not null ? "Failed"
                    : wasStopped ? "Stopped"
                    : "Done",
                    error,
                    finished,
                }
            );
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "Saving search rebuild status failed");
        }

        if (jobStatus is not null)
        {
            // On demand: no next run. A stop by the owner or by a shutdown is Idle with a note, not a failure.
            if (error is null && !wasStopped)
                await jobStatus.SucceededAsync(Jobs.JobNames.SearchRebuild, null, null, CancellationToken.None);
            else if (error is not null && !error.StartsWith("Stopped:", StringComparison.Ordinal))
                await jobStatus.FailedAsync(Jobs.JobNames.SearchRebuild, error, null, CancellationToken.None);
            else
                await jobStatus.SetStateAsync(
                    Jobs.JobNames.SearchRebuild,
                    Jobs.JobState.Idle,
                    null,
                    null,
                    error ?? "Stopped by the owner.",
                    CancellationToken.None
                );
        }
    }

    private async Task KeepLeaseAsync(string token, CancellationTokenSource work)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(15), time);
        try
        {
            while (await timer.WaitForNextTickAsync(work.Token))
            {
                var renewed = await db.ExecuteAsync(
                    """
                    UPDATE search_rebuild_state SET lease_until_utc = UTC_TIMESTAMP(6) + INTERVAL 2 MINUTE
                    WHERE id = 1 AND lease_token = @token AND lease_until_utc > UTC_TIMESTAMP(6)
                    """,
                    new { token },
                    work.Token
                );
                if (renewed == 0)
                {
                    await work.CancelAsync();
                    return;
                }

                // The rebuild is still alive: a heartbeat with what is left, so it never shows as stalled while it works.
                if (jobStatus is not null)
                {
                    var left = Math.Max(0, Volatile.Read(ref _total) - Volatile.Read(ref _processed));
                    await jobStatus.SetStateAsync(Jobs.JobNames.SearchRebuild, Jobs.JobState.Running, null, left, work.Token);
                }
            }
        }
        catch (OperationCanceledException) when (work.IsCancellationRequested) { }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "Renewing the search rebuild lease failed");
            await work.CancelAsync();
        }
    }

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        Task cancellation;
        lock (_gate)
        {
            if (_disposed)
                return;
            cancellation = _stopping.CancelAsync();
        }

        await cancellation;
        try
        {
            await Completion.WaitAsync(cancellationToken);
        }
        catch (OperationCanceledException) { }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            _stopping.Dispose();
        }
    }
}

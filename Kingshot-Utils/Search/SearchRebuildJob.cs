using Kingshot_Utils.Data;
using Kingshot_Utils.MightPulse.Storage;

namespace Kingshot_Utils.Search;

public enum SearchRebuildState
{
    Idle,
    Running,
    Done,
    Failed,
}

/// <summary>Where the last (or current) rebuild stands. <see cref="Total"/> is null until the copies have been counted.</summary>
public sealed record SearchRebuildStatus(
    SearchRebuildState State,
    long Processed,
    long? Total,
    DateTimeOffset? StartedUtc,
    DateTimeOffset? FinishedUtc,
    string? Error
);

/// <summary>Runs an owner's search rebuild in the background with progress shared by all app nodes.</summary>
public sealed class SearchRebuildJob(
    SearchIndex index,
    StoredResourceStore store,
    IMySqlDb db,
    TimeProvider time,
    ILogger<SearchRebuildJob>? logger = null
) : IHostedService, IDisposable
{
    private readonly Lock _gate = new();
    private readonly CancellationTokenSource _stopping = new();
    private Task _running = Task.CompletedTask;
    private bool _disposed;

    public int BatchSize { get; set; } = SearchIndex.DefaultRebuildBatch;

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
            ct: ct);
        if (row is null)
            return new SearchRebuildStatus(SearchRebuildState.Idle, 0, null, null, null, null);
        return new SearchRebuildStatus(Enum.Parse<SearchRebuildState>(row.State), row.Processed, row.Total, Utc(row.StartedUtc), Utc(row.FinishedUtc), row.Error);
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

    public async Task<bool> TryStartAsync(CancellationToken ct = default)
    {
        CancellationToken stopping;
        lock (_gate)
        {
            if (_disposed || _stopping.IsCancellationRequested)
                return false;
            stopping = _stopping.Token;
        }
        var token = Guid.NewGuid().ToString("N");
        var started = time.GetUtcNow().UtcDateTime;
        var acquired = await db.ExecuteAsync(
            """
            UPDATE search_rebuild_state SET state = 'Running', processed = 0, total = NULL,
                started_utc = @started, finished_utc = NULL, error = NULL,
                lease_token = @token, lease_until_utc = UTC_TIMESTAMP(6) + INTERVAL 2 MINUTE
            WHERE id = 1 AND (state <> 'Running' OR lease_until_utc <= UTC_TIMESTAMP(6))
            """,
            new { token, started },
            ct);
        if (acquired == 0)
            return false;

        lock (_gate)
            _running = Task.Run(() => RunAsync(token, stopping), CancellationToken.None);
        return true;
    }

    private async Task RunAsync(string token, CancellationToken ct)
    {
        using var work = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var heartbeat = KeepLeaseAsync(token, work);
        string? error = null;
        try
        {
            var total = await store.CountAsync(work.Token);
            await db.ExecuteAsync(
                "UPDATE search_rebuild_state SET total = @total WHERE id = 1 AND lease_token = @token",
                new { token, total }, work.Token);
            var read = await index.RebuildAsync(store, BatchSize, (processed, cancellation) => db.ExecuteAsync(
                "UPDATE search_rebuild_state SET processed = @processed WHERE id = 1 AND lease_token = @token",
                new { token, processed }, cancellation), work.Token);
            logger?.LogInformation("Search index rebuilt from {Count} stored copies", read);
        }
        catch (Exception ex)
        {
            var stopped = ex is OperationCanceledException && ct.IsCancellationRequested;
            error = stopped ? "Stopped: the site shut down." : ex.Message;
            if (!stopped)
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
                UPDATE search_rebuild_state SET state = @state, error = @error,
                    finished_utc = @finished, lease_token = NULL, lease_until_utc = NULL
                WHERE id = 1 AND lease_token = @token
                """,
                new { token, state = error is null ? "Done" : "Failed", error, finished });
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "Saving search rebuild status failed");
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
                    new { token }, work.Token);
                if (renewed == 0)
                {
                    await work.CancelAsync();
                    return;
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

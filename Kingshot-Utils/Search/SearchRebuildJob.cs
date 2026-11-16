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

/// <summary>
/// The owner's "rebuild search index" button, run off the request: <see cref="TryStart"/> returns at once and the copies
/// are read in batches in the background, one rebuild at a time. Progress lives in memory on this node (a restart forgets
/// it); a rebuild still running at shutdown is cancelled and recorded as failed.
/// </summary>
public sealed class SearchRebuildJob(
    SearchIndex index,
    StoredResourceStore store,
    TimeProvider time,
    ILogger<SearchRebuildJob>? logger = null
) : IHostedService, IDisposable
{
    private readonly Lock _gate = new();
    private readonly CancellationTokenSource _stopping = new();
    private SearchRebuildStatus _status = new(SearchRebuildState.Idle, 0, null, null, null, null);
    private Task _running = Task.CompletedTask;

    /// <summary>Copies read per database round trip.</summary>
    public int BatchSize { get; set; } = SearchIndex.DefaultRebuildBatch;

    public SearchRebuildStatus Status
    {
        get
        {
            lock (_gate)
                return _status;
        }
    }

    /// <summary>The current (or last) rebuild; completes when it ends, whatever the outcome.</summary>
    public Task Completion
    {
        get
        {
            lock (_gate)
                return _running;
        }
    }

    /// <summary>Starts a rebuild in the background. False when one is already running (or the site is shutting down).</summary>
    public bool TryStart()
    {
        lock (_gate)
        {
            if (_status.State == SearchRebuildState.Running || _stopping.IsCancellationRequested)
                return false;
            _status = new SearchRebuildStatus(SearchRebuildState.Running, 0, null, time.GetUtcNow(), null, null);
            var ct = _stopping.Token;
            _running = Task.Run(() => RunAsync(ct), CancellationToken.None);
            return true;
        }
    }

    private async Task RunAsync(CancellationToken ct)
    {
        try
        {
            var total = await store.CountAsync(ct);
            Update(s => s with { Total = total });
            var read = await index.RebuildAsync(store, BatchSize, n => Update(s => s with { Processed = n }), ct);
            Update(s => s with { State = SearchRebuildState.Done, Processed = read, FinishedUtc = time.GetUtcNow() });
            logger?.LogInformation("Search index rebuilt from {Count} stored copies", read);
        }
        catch (Exception ex)
        {
            var stopped = ex is OperationCanceledException && ct.IsCancellationRequested;
            Update(s =>
                s with
                {
                    State = SearchRebuildState.Failed,
                    FinishedUtc = time.GetUtcNow(),
                    Error = stopped ? "Stopped: the site shut down." : ex.Message,
                }
            );
            if (!stopped)
                logger?.LogWarning(ex, "Rebuilding the search index failed");
        }
    }

    private void Update(Func<SearchRebuildStatus, SearchRebuildStatus> change)
    {
        lock (_gate)
            _status = change(_status);
    }

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await _stopping.CancelAsync();
        try
        {
            await Completion.WaitAsync(cancellationToken);
        }
        catch (OperationCanceledException) { }
    }

    public void Dispose() => _stopping.Dispose();
}

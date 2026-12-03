using Kingshot_Utils.Data;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.MightPulse.Storage;

/// <summary>How a lane fetch ended: its status, error code and retry delay, without the payload (that reaches waiters through the memory cache).</summary>
public sealed record LaneOutcome(MightPulseStatus Status, string? ErrorCode = null, TimeSpan? RetryAfter = null, bool UpdateQueued = false)
{
    /// <summary>The error code of a waiter's "still fetching" result (the fetch has not finished within the page's budget).</summary>
    public const string FetchingCode = "fetching";
}

/// <summary>
/// The small in-process lane a visitor's page hands a missing resource to, so the page never performs the outside fetch
/// itself. One fetch is shared by every visitor asking for the same resource key (<see cref="TryStart"/> returns the same
/// task), at most <see cref="SiteSettings.VisitorLaneWorkers"/> fetches run side by side, and at most
/// <see cref="SiteSettings.VisitorLaneCapacity"/> keys are waiting or running (past that <see cref="TryStart"/> returns null).
/// A fetch runs under its own deadline (<see cref="SiteSettings.VisitorFetchSeconds"/>) and the host's stopping token, never a
/// request's token, so it carries on and is saved when the page that asked has given up waiting.
/// <para>
/// The task a caller gets never faults: a fetch that throws, is cut off or is abandoned at shutdown completes as
/// <see cref="MightPulseStatus.Unavailable"/>. An entry leaves the in-flight map in every case, before its task completes, so
/// a key can never be stuck "in flight". Nothing here pauses or disables a source or a key. The refresher is resolved lazily
/// because the client that queues a fetch is the same object that runs it.
/// </para>
/// </summary>
public sealed class VisitorFetchLane(
    Func<IMightPulseRefresher> refresher,
    ISiteSettingsService settings,
    TimeProvider time,
    ILogger<VisitorFetchLane>? logger = null
) : IHostedService
{
    private sealed class Job(
        MightPulseResource resource,
        Func<IMightPulseRefresher, CancellationToken, Task<MightPulseResult<object>>> work,
        string source,
        string? owner
    )
    {
        public string Key { get; } = resource.Key;
        public Func<IMightPulseRefresher, CancellationToken, Task<MightPulseResult<object>>> Work { get; } = work;
        public string Source { get; } = source;
        public string? Owner { get; } = owner;
        public bool Released { get; set; } // under the lane's lock: the owner's count goes down exactly once
        public TaskCompletionSource<LaneOutcome> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private static readonly TimeSpan RaisedLimitCheck = TimeSpan.FromSeconds(1);

    private readonly object _gate = new();
    private readonly Dictionary<string, Job> _inFlight = new(StringComparer.Ordinal); // waiting and running, by resource key
    private readonly Dictionary<string, int> _perOwner = new(StringComparer.Ordinal); // waiting and running per owner; an entry is gone at zero
    private readonly Queue<Job> _waiting = new();
    private readonly HashSet<Task> _running = [];
    private readonly SemaphoreSlim _wake = new(0, 1);
    private CancellationTokenSource? _stop;
    private Task? _dispatcher;
    private bool _stopping;

    /// <summary>Keys waiting or running right now.</summary>
    public int PendingCount
    {
        get
        {
            lock (_gate)
                return _inFlight.Count;
        }
    }

    /// <summary>How many fetches <paramref name="owner"/> has waiting or running right now (for diagnostics and tests).</summary>
    public int OwnedBy(string owner)
    {
        lock (_gate)
            return _perOwner.GetValueOrDefault(owner);
    }

    /// <summary>How many owners have an entry in the bookkeeping; an owner's entry is gone when its count reaches zero.</summary>
    public int OwnerEntries
    {
        get
        {
            lock (_gate)
                return _perOwner.Count;
        }
    }

    /// <summary>True while a fetch for <paramref name="resourceKey"/> is waiting or running.</summary>
    public bool InFlight(string resourceKey)
    {
        lock (_gate)
            return _inFlight.ContainsKey(resourceKey);
    }

    /// <summary>
    /// The shared task for <paramref name="r"/>: the one already in flight for its key, else a newly queued fetch. Null when
    /// the lane is full (or shutting down). <paramref name="work"/> defaults to <see cref="IMightPulseRefresher.FetchMissAsync"/>;
    /// the fetch is charged to <paramref name="source"/>. Joining a fetch already in flight is always allowed and is not counted.
    /// <paramref name="owner"/> is the visitor who causes a new fetch to start (null: no per-visitor cap); a visitor who already
    /// owns <see cref="SiteSettings.VisitorLanePerVisitor"/> fetches that are waiting or running is refused, like a full lane.
    /// The key is only compared and counted here; it is never logged.
    /// </summary>
    public Task<LaneOutcome>? TryStart(
        MightPulseResource r,
        Func<IMightPulseRefresher, CancellationToken, Task<MightPulseResult<object>>>? work = null,
        string source = ApiCallSource.Visitor,
        string? owner = null
    )
    {
        Job job;
        lock (_gate)
        {
            // One lock covers "is one in flight?" and "start one", so two callers can never both start.
            if (_inFlight.TryGetValue(r.Key, out var existing))
                return existing.Completion.Task;
            if (
                _stopping
                || _inFlight.Count
                    >= Limit(s => s.VisitorLaneCapacity, SiteSettings.MinVisitorLaneCapacity, SiteSettings.MaxVisitorLaneCapacity)
            )
                return null;
            // The visitor's count is checked and raised under the same lock as the start, so two simultaneous starts at cap - 1 cannot both succeed.
            if (owner is not null)
            {
                _perOwner.TryGetValue(owner, out var owned);
                if (owned >= Limit(s => s.VisitorLanePerVisitor, SiteSettings.MinVisitorLanePerVisitor, SiteSettings.MaxVisitorLanePerVisitor))
                    return null;
                _perOwner[owner] = owned + 1;
            }

            job = new Job(r, work ?? ((x, ct) => x.FetchMissAsync(r, ct)), source, owner);
            _inFlight.Add(job.Key, job);
            _waiting.Enqueue(job);
        }

        Wake();
        return job.Completion.Task;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _stop = new CancellationTokenSource();
        var token = _stop.Token;
        _dispatcher = DbLane.RunInBackgroundAsync(() => DispatchAsync(token));
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (_stop is null || _dispatcher is null)
            return;
        lock (_gate)
            _stopping = true;
        await _stop.CancelAsync().ConfigureAwait(false);
        try
        {
            await _dispatcher.WaitAsync(cancellationToken).ConfigureAwait(false);
            Task[] running;
            lock (_gate)
                running = [.. _running];
            await Task.WhenAll(running).WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { }
        finally
        {
            // Fetches that never got to start: finished here so no waiter and no key is left hanging.
            List<Job> abandoned = [];
            lock (_gate)
            {
                while (_waiting.TryDequeue(out var job))
                {
                    RemoveLocked(job);
                    abandoned.Add(job);
                }
            }

            foreach (var job in abandoned)
                job.Completion.TrySetResult(new LaneOutcome(MightPulseStatus.Unavailable));
        }
    }

    /// <summary>Takes a finished or abandoned fetch out of the map and gives its owner's slot back, once. Call with the lock held.</summary>
    private void RemoveLocked(Job job)
    {
        if (_inFlight.TryGetValue(job.Key, out var current) && ReferenceEquals(current, job))
            _inFlight.Remove(job.Key);
        if (job.Released)
            return;
        job.Released = true;
        if (job.Owner is not null && _perOwner.TryGetValue(job.Owner, out var owned))
        {
            if (owned <= 1)
                _perOwner.Remove(job.Owner);
            else
                _perOwner[job.Owner] = owned - 1;
        }
    }

    private void Wake()
    {
        try
        {
            _wake.Release();
        }
        catch (SemaphoreFullException) { } // a wake-up is already pending
    }

    /// <summary>A setting read now, from memory, and kept inside its range; a missing copy means the defaults.</summary>
    private int Limit(Func<SiteSettings, int> pick, int min, int max) => Math.Clamp(pick(settings.Peek() ?? new SiteSettings()), min, max);

    /// <summary>Starts waiting fetches whenever fewer than the worker setting are running. It survives a failed pass; only shutdown ends it.</summary>
    private async Task DispatchAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                bool started;
                bool anyWaiting;
                lock (_gate)
                {
                    started = false;
                    // The worker count is read here each time, so a change applies without a restart.
                    while (
                        _running.Count
                            < Limit(s => s.VisitorLaneWorkers, SiteSettings.MinVisitorLaneWorkers, SiteSettings.MaxVisitorLaneWorkers)
                        && _waiting.TryDequeue(out var job)
                    )
                    {
                        var starting = job;
                        var task = Task.Run(() => RunAsync(starting, stop), CancellationToken.None);
                        _running.Add(task);
                        _ = task.ContinueWith(
                            t =>
                            {
                                lock (_gate)
                                    _running.Remove(t);
                                Wake();
                            },
                            CancellationToken.None,
                            TaskContinuationOptions.ExecuteSynchronously,
                            TaskScheduler.Default
                        );
                        started = true;
                    }

                    anyWaiting = _waiting.Count > 0;
                }

                if (started)
                    continue;
                // Idle until a key arrives or a fetch ends; with keys held back by the limit, look again every second too, so a
                // raised worker setting applies to them.
                if (anyWaiting)
                    await _wake.WaitAsync(RaisedLimitCheck, stop).ConfigureAwait(false);
                else
                    await _wake.WaitAsync(stop).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger?.LogWarning(ex, "The visitor fetch lane failed a pass; it carries on");
                try
                {
                    await Task.Delay(RaisedLimitCheck, stop).ConfigureAwait(false);
                }
                catch (OperationCanceledException) { }
            }
        }
    }

    private async Task RunAsync(Job job, CancellationToken stop)
    {
        var outcome = new LaneOutcome(MightPulseStatus.Unavailable);
        try
        {
            var limit = TimeSpan.FromSeconds(
                Limit(s => s.VisitorFetchSeconds, SiteSettings.MinVisitorFetchSeconds, SiteSettings.MaxVisitorFetchSeconds)
            );
            using var source = ApiCallSource.Use(job.Source);
            using var deadline = LiveDeadline.Use(time.GetUtcNow() + limit);
            var result = await job.Work(refresher(), stop).ConfigureAwait(false);
            outcome = new LaneOutcome(result.Status, result.ErrorCode, result.RetryAfter, result.UpdateQueued);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { } // shutting down
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "The visitor fetch of {ResourceKey} failed", job.Key);
            outcome = new LaneOutcome(MightPulseStatus.Unavailable, "error");
        }
        finally
        {
            // Out of the map first: anything asking from now on starts a new fetch (and finds what this one saved).
            lock (_gate)
                RemoveLocked(job);
            job.Completion.TrySetResult(outcome);
        }
    }
}

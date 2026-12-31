using System.Threading.Channels;
using Kingshot_Utils.Data;

namespace Kingshot_Utils.MightPulse.Storage;

/// <summary>
/// Refreshes stale stored copies in the background after a visitor viewed them. <see cref="TryEnqueue"/> never blocks
/// and never fails the page: a resource already waiting is ignored, and a full queue drops the request. One consumer
/// refreshes at <see cref="CallPriority.Background"/> with no user, so quota guards keep it behind visitors.
/// The refresher is resolved lazily because the client that enqueues is the same object that refreshes.
/// Players waiting together are fetched up to 50 per call (gathered for <see cref="Settings.SiteSettings.AutoRefreshBatchSeconds"/>),
/// and nothing is fetched once the background daily budget (<see cref="Settings.SiteSettings.BackgroundMaxCallsPerDay"/>) is used.
/// </summary>
public sealed class BackgroundRefreshQueue(
    Func<IMightPulseRefresher> refresher,
    ILogger<BackgroundRefreshQueue>? logger = null,
    TimeProvider? time = null,
    Settings.ISiteSettingsService? settings = null,
    StoredResourceStore? store = null,
    ApiCallLog? callLog = null
) : IHostedService
{
    public const int Capacity = 500;

    private readonly Channel<MightPulseResource> _channel = Channel.CreateBounded<MightPulseResource>(
        new BoundedChannelOptions(Capacity) { FullMode = BoundedChannelFullMode.Wait, SingleReader = true }
    );

    private readonly HashSet<string> _queued = new(StringComparer.Ordinal);
    private const int AttemptsPruneThreshold = 2000;
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly Dictionary<string, DateTimeOffset> _attempts = new(StringComparer.Ordinal);
    private readonly object _gate = new();
    private CancellationTokenSource? _stop;
    private Task? _consumer;

    /// <summary>Resources waiting or being refreshed right now.</summary>
    public int PendingCount
    {
        get
        {
            lock (_gate)
                return _queued.Count;
        }
    }

    /// <summary>True while <paramref name="resourceKey"/> is waiting or being refreshed here.</summary>
    public bool IsQueued(string resourceKey)
    {
        lock (_gate)
            return _queued.Contains(resourceKey);
    }

    /// <summary>
    /// Queues <paramref name="r"/>. With a <paramref name="cooldown"/>, a resource attempted within it is not queued again,
    /// whatever that attempt's outcome (a failing or empty refresh must not cost an API call per view). Only one that was not
    /// fetched for a reason that is soon over (<see cref="ResilientMightPulseClient.CanRetrySoon"/>) may be queued again by the next view.
    /// </summary>
    public bool TryEnqueue(MightPulseResource r, TimeSpan? cooldown = null)
    {
        lock (_gate)
        {
            var now = _time.GetUtcNow();
            if (_queued.Contains(r.Key))
                return false;
            if (cooldown is { } c && _attempts.TryGetValue(r.Key, out var last) && now - last < c)
                return false;
            if (!_channel.Writer.TryWrite(r))
                return false;
            _queued.Add(r.Key);
            if (cooldown is { } keep)
            {
                _attempts[r.Key] = now;
                if (_attempts.Count > AttemptsPruneThreshold)
                    foreach (var k in _attempts.Where(a => now - a.Value >= keep).Select(a => a.Key).ToList())
                        _attempts.Remove(k);
            }
            return true;
        }
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _stop = new CancellationTokenSource();
        _consumer = DbLane.RunInBackgroundAsync(() => ConsumeAsync(_stop.Token));
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (_stop is null || _consumer is null)
            return;
        await _stop.CancelAsync().ConfigureAwait(false);
        try
        {
            await _consumer.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { }
    }

    private async Task ConsumeAsync(CancellationToken ct)
    {
        var reader = _channel.Reader;
        var stash = new Queue<MightPulseResource>();
        try
        {
            while (true)
            {
                MightPulseResource r;
                if (stash.Count > 0)
                    r = stash.Dequeue();
                else if (!await reader.WaitToReadAsync(ct).ConfigureAwait(false))
                    return;
                else if (!reader.TryRead(out r!))
                    continue;

                var s = settings is null ? null : await settings.GetAsync(ct).ConfigureAwait(false);
                if (r is PlayerResource { IdType: PlayerIdType.GovernorId } first && store is not null && s is not null)
                {
                    var players = new List<PlayerResource> { first };
                    await GatherPlayersAsync(players, stash, TimeSpan.FromSeconds(Math.Clamp(s.AutoRefreshBatchSeconds, 0, 60)), ct)
                        .ConfigureAwait(false);
                    await RunAsync(
                            players.Select(p => p.Key).ToList(),
                            s,
                            async () =>
                            {
                                if (players.Count == 1)
                                    return await OneAsync(first, ct).ConfigureAwait(false);
                                var sent = await PlayerBatch
                                    .RefreshAsync(refresher(), store, players.Select(p => p.Id).ToList(), _time.GetUtcNow(), ct, logger)
                                    .ConfigureAwait(false);
                                return players.Where(p => sent.NotSent.Contains(p.Id)).Select(p => p.Key).ToList();
                            },
                            ct
                        )
                        .ConfigureAwait(false);
                    continue;
                }

                await RunAsync([r.Key], s, () => OneAsync(r, ct), ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
    }

    /// <summary>Refreshes one resource. Returns its key when it was not fetched and can be asked for again soon, else nothing.</summary>
    private async Task<IReadOnlyList<string>> OneAsync(MightPulseResource r, CancellationToken ct)
    {
        var result = await refresher().RefreshAsync(r, CallPriority.Background, null, ct).ConfigureAwait(false);
        return ResilientMightPulseClient.CanRetrySoon(result) ? [r.Key] : [];
    }

    /// <summary>Adds waiting players to <paramref name="players"/> (up to 50) for at most <paramref name="wait"/>; anything else waits in <paramref name="stash"/>.</summary>
    private async Task GatherPlayersAsync(
        List<PlayerResource> players,
        Queue<MightPulseResource> stash,
        TimeSpan wait,
        CancellationToken ct
    )
    {
        var reader = _channel.Reader;
        var started = System.Diagnostics.Stopwatch.GetTimestamp(); // real time: the batch window is about wall-clock latency
        while (players.Count < PlayerBatch.MaxIds)
        {
            while (players.Count < PlayerBatch.MaxIds && reader.TryRead(out var next))
            {
                if (next is PlayerResource { IdType: PlayerIdType.GovernorId } p && players.All(x => x.Id != p.Id))
                    players.Add(p);
                else
                    stash.Enqueue(next);
            }

            var left = wait - System.Diagnostics.Stopwatch.GetElapsedTime(started);
            if (players.Count >= PlayerBatch.MaxIds || left <= TimeSpan.Zero)
                return;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(left);
            try
            {
                if (!await reader.WaitToReadAsync(timeout.Token).ConfigureAwait(false))
                    return;
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                return;
            }
        }
    }

    /// <summary>
    /// Runs one refresh (single or batch) within the background budget, always releasing its keys. <paramref name="work"/> returns the
    /// keys that were not fetched and can be asked for again soon; those lose their cooldown.
    /// </summary>
    private async Task RunAsync(
        IReadOnlyList<string> keys,
        Settings.SiteSettings? s,
        Func<Task<IReadOnlyList<string>>> work,
        CancellationToken ct
    )
    {
        try
        {
            if (
                s is not null
                && callLog is not null
                && await callLog.CallsTodayAsync(ApiCallSource.Background, ct).ConfigureAwait(false) >= s.BackgroundMaxCallsPerDay
            )
            {
                logger?.LogInformation(
                    "The background daily budget ({Budget}) is used up; skipping {Count} refresh(es)",
                    s.BackgroundMaxCallsPerDay,
                    keys.Count
                );
                return;
            }

            using var source = ApiCallSource.Use(ApiCallSource.AutoRefresh);
            var notSent = await work().ConfigureAwait(false);
            lock (_gate)
            {
                foreach (var k in notSent)
                    _attempts.Remove(k);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "Background refresh of {ResourceKeys} failed", string.Join(", ", keys));
        }
        finally
        {
            // Removed only now: a view while it refreshes must not queue it a second time.
            lock (_gate)
            {
                foreach (var k in keys)
                    _queued.Remove(k);
            }
        }
    }
}

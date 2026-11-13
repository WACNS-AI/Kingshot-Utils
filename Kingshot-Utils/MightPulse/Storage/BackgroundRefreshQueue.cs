using System.Threading.Channels;

namespace Kingshot_Utils.MightPulse.Storage;

/// <summary>
/// Refreshes stale stored copies in the background after a visitor viewed them. <see cref="TryEnqueue"/> never blocks
/// and never fails the page: a resource already waiting is ignored, and a full queue drops the request. One consumer
/// refreshes at <see cref="CallPriority.Background"/> with no user, so quota guards keep it behind visitors.
/// The refresher is resolved lazily because the client that enqueues is the same object that refreshes.
/// </summary>
public sealed class BackgroundRefreshQueue(Func<IMightPulseRefresher> refresher, ILogger<BackgroundRefreshQueue>? logger = null) : IHostedService
{
    public const int Capacity = 500;

    private readonly Channel<MightPulseResource> _channel = Channel.CreateBounded<MightPulseResource>(
        new BoundedChannelOptions(Capacity) { FullMode = BoundedChannelFullMode.Wait, SingleReader = true });

    private readonly HashSet<string> _queued = new(StringComparer.Ordinal);
    private readonly object _gate = new();
    private CancellationTokenSource? _stop;
    private Task? _consumer;

    /// <summary>Resources waiting or being refreshed right now.</summary>
    public int PendingCount
    {
        get { lock (_gate) return _queued.Count; }
    }

    public bool TryEnqueue(MightPulseResource r)
    {
        lock (_gate)
        {
            if (_queued.Contains(r.Key) || !_channel.Writer.TryWrite(r)) return false;
            _queued.Add(r.Key);
            return true;
        }
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _stop = new CancellationTokenSource();
        _consumer = Task.Run(() => ConsumeAsync(_stop.Token), CancellationToken.None);
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (_stop is null || _consumer is null) return;
        await _stop.CancelAsync().ConfigureAwait(false);
        try { await _consumer.WaitAsync(cancellationToken).ConfigureAwait(false); }
        catch (OperationCanceledException) { }
    }

    private async Task ConsumeAsync(CancellationToken ct)
    {
        try
        {
            await foreach (var r in _channel.Reader.ReadAllAsync(ct).ConfigureAwait(false))
            {
                try
                {
                    await refresher().RefreshAsync(r, CallPriority.Background, null, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception ex)
                {
                    logger?.LogWarning(ex, "Background refresh of {ResourceKey} failed", r.Key);
                }
                finally
                {
                    // Removed only now: a view while it refreshes must not queue it a second time.
                    lock (_gate) _queued.Remove(r.Key);
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
    }
}

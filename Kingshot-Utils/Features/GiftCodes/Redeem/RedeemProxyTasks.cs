using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.GiftCodes.Redeem;

/// <summary>
/// One proxy run (import, check all, remove not working) as the admin page shows it. <see cref="Done"/> and
/// <see cref="Total"/> count proxy checks.
/// </summary>
public sealed record ProxyTaskStatus(
    string Kind,
    bool Running,
    int Done,
    int Total,
    DateTime StartedUtc,
    DateTime? FinishedUtc,
    bool Stopped = false,
    GiftProxyImport? Import = null,
    int Working = 0,
    int NotWorking = 0,
    int Removed = 0,
    int Kept = 0,
    string? Error = null,
    IReadOnlyList<ProxySourceRead>? Sources = null
);

/// <summary>
/// Runs the long proxy work in the background, one run at a time, so the owner's request returns at once instead of
/// waiting minutes for every check (Cloudflare drops a request after 100 seconds). The admin page polls
/// <see cref="Status"/> while a run is going. The state lives in this process only: a restart ends a run.
/// </summary>
public sealed class RedeemProxyTasks(
    RedeemProxyList list,
    TimeProvider time,
    RedeemProxySources? sources = null,
    ISiteSettingsService? settings = null,
    IHostApplicationLifetime? lifetime = null,
    ILogger<RedeemProxyTasks>? logger = null
)
{
    public const string KindImport = "import";
    public const string KindCheck = "check";
    public const string KindPrune = "prune";

    private readonly Lock _gate = new();
    private ProxyTaskStatus? _status;
    private ProxyProgress? _progress;
    private CancellationTokenSource? _stop;
    private Task _completion = Task.CompletedTask;

    /// <summary>The run going now, or the last one; null before the first.</summary>
    public ProxyTaskStatus? Status
    {
        get
        {
            lock (_gate)
            {
                return _status is { Running: true } s && _progress is { } p ? s with { Done = p.Done, Total = p.Total } : _status;
            }
        }
    }

    public bool Running
    {
        get
        {
            lock (_gate)
                return _status is { Running: true };
        }
    }

    /// <summary>Ends when the current run ends (for tests).</summary>
    public Task Completion
    {
        get
        {
            lock (_gate)
                return _completion;
        }
    }

    /// <param name="texts">The owner's sources (an uploaded file, the pasted text), each read on its own.</param>
    /// <param name="urls">List addresses to download first (see <see cref="RedeemProxySources"/>); each downloaded list
    /// is read on its own too, before <paramref name="texts"/>.</param>
    /// <param name="maxChars">The most text the downloaded lists may add up to.</param>
    public bool TryStartImport(
        IReadOnlyList<string> texts,
        string defaultScheme,
        IReadOnlyList<string>? urls = null,
        int maxChars = int.MaxValue
    ) =>
        TryStart(
            KindImport,
            async (progress, stop) =>
            {
                List<ProxySourceRead>? reads = null;
                var all = texts;
                if (urls is { Count: > 0 } && sources is not null)
                {
                    var seconds = settings is null
                        ? 30
                        : (await settings.GetAsync(CancellationToken.None).ConfigureAwait(false)).GiftRedeemProxySourceSeconds;
                    (var fetched, reads) = await sources.FetchAsync(urls, seconds, maxChars, stop).ConfigureAwait(false);
                    all = [.. fetched, .. texts];
                }

                var import = await list.ImportAsync(all, defaultScheme, stop, progress).ConfigureAwait(false);
                return s => s with { Import = import, Stopped = import.Stopped || stop.IsCancellationRequested, Sources = reads };
            }
        );

    public bool TryStartCheck() =>
        TryStart(
            KindCheck,
            async (progress, stop) =>
            {
                var (working, notWorking, stopped) = await list.CheckAllAsync(stop, progress).ConfigureAwait(false);
                return s => s with { Working = working, NotWorking = notWorking, Stopped = stopped };
            }
        );

    public bool TryStartPrune() =>
        TryStart(
            KindPrune,
            async (progress, stop) =>
            {
                var (removed, kept, stopped) = await list.RemoveNotWorkingAsync(stop, progress).ConfigureAwait(false);
                return s => s with { Removed = removed, Kept = kept, Stopped = stopped };
            }
        );

    /// <summary>Asks the current run to stop; it keeps what it found so far. False when nothing runs.</summary>
    public bool Stop()
    {
        lock (_gate)
        {
            if (_status is not { Running: true } || _stop is null)
                return false;
            _stop.Cancel();
            return true;
        }
    }

    /// <summary>Hides the last run's report. False while a run is going.</summary>
    public bool Dismiss()
    {
        lock (_gate)
        {
            if (_status is { Running: true })
                return false;
            _status = null;
            return true;
        }
    }

    private bool TryStart(string kind, Func<ProxyProgress, CancellationToken, Task<Func<ProxyTaskStatus, ProxyTaskStatus>>> work)
    {
        lock (_gate)
        {
            if (_status is { Running: true })
                return false;
            var progress = new ProxyProgress();
            var stop = lifetime is null
                ? new CancellationTokenSource()
                : CancellationTokenSource.CreateLinkedTokenSource(lifetime.ApplicationStopping);
            _progress = progress;
            _stop = stop;
            _status = new ProxyTaskStatus(kind, true, 0, 0, time.GetUtcNow().UtcDateTime, null);
            _completion = Task.Run(() => RunAsync(progress, stop, work));
            return true;
        }
    }

    private async Task RunAsync(
        ProxyProgress progress,
        CancellationTokenSource stop,
        Func<ProxyProgress, CancellationToken, Task<Func<ProxyTaskStatus, ProxyTaskStatus>>> work
    )
    {
        Func<ProxyTaskStatus, ProxyTaskStatus> finish;
        try
        {
            finish = await work(progress, stop.Token).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger?.LogError(ex, "A gift-redeem proxy run failed");
            finish = s => s with { Error = ex.Message.Length > 200 ? ex.Message[..200] : ex.Message };
        }

        lock (_gate)
        {
            _status = finish(_status! with { Done = progress.Done, Total = progress.Total }) with
            {
                Running = false,
                FinishedUtc = time.GetUtcNow().UtcDateTime,
            };
            _progress = null;
            _stop = null;
        }

        stop.Dispose();
    }
}

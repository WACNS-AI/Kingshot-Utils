using System.Collections.Concurrent;
using System.Threading.Channels;
using Kingshot_Utils.Data;
using Kingshot_Utils.Features.Home;
using Kingshot_Utils.GiftCodes.Redeem;
using Kingshot_Utils.Jobs;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.GiftCodes.Runs;

/// <summary>
/// Redeems the codes of stored claim runs in the background, one code after another per run, writing each result as it is
/// known so the page can show it. Up to <see cref="SiteSettings.ClaimRunWorkers"/> runs go side by side. It uses the host's
/// stopping token, never a request's: a shutdown mid-run leaves the run active, and the next start marks it interrupted.
/// On start it first marks every run left active by a previous process interrupted, before it takes any new run.
/// Once an hour it deletes finished runs older than <see cref="SiteSettings.ClaimRunKeepDays"/>. Nothing here pauses or
/// un-pauses redeeming: a pause is the owner's, and a run just stops when it meets one.
/// </summary>
public sealed class ClaimRunWorker(
    ClaimRunStore store,
    IServiceScopeFactory scopes,
    ISiteSettingsService settings,
    TimeProvider time,
    ILogger<ClaimRunWorker>? logger = null
) : BackgroundService
{
    public static readonly TimeSpan PruneEvery = TimeSpan.FromHours(1);

    // How often a finish that could not be written is tried again; internal, not a limit an owner tunes.
    private static readonly TimeSpan OwedEvery = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan RetryAfter = TimeSpan.FromSeconds(5);

    // Internal retries of one database write, not a limit an owner tunes: this many tries, waiting 1 s, 2 s, 3 s... between them.
    private const int WriteAttempts = 5;

    // Runs whose finish could not be written even after the retries, with the stop to write. Retried every OwedEvery.
    // Not kept across a restart: start-up marks every active run interrupted and frees its user.
    private readonly ConcurrentDictionary<long, ClaimStop> _finishOwed = new();

    private readonly Channel<long> _queue = Channel.CreateUnbounded<long>(new UnboundedChannelOptions { SingleReader = true });
    private volatile bool _interrupted;

    /// <summary>Queues a stored run. The table is the bound: a user has at most one active run.</summary>
    public bool Enqueue(long runId) => _queue.Writer.TryWrite(runId);

    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        // Before any request can start a run on this node, so the clean-up cannot catch a fresh one.
        await DbLane.RunInBackgroundAsync(() => InterruptLeftoversAsync(cancellationToken)).ConfigureAwait(false);
        await base.StartAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task InterruptLeftoversAsync(CancellationToken ct)
    {
        try
        {
            var n = await store.InterruptActiveAsync(ct).ConfigureAwait(false);
            _interrupted = true;
            if (n > 0)
                logger?.LogInformation("{Count} claim run(s) left active by the last process were marked interrupted", n);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "Claim runs left active could not be marked interrupted; it will be tried again before any run starts");
        }
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        DbLane.RunInBackgroundAsync(async () =>
        {
            var prune = JobLoop.RunAsync("claim-run-prune", PruneEvery, time, logger, PruneAsync, stoppingToken);
            var owed = JobLoop.RunAsync("claim-run-owed", OwedEvery, time, logger, RetryOwedFinishesAsync, stoppingToken);
            try
            {
                await ProcessAsync(stoppingToken).ConfigureAwait(false);
            }
            finally
            {
                await Task.WhenAll(prune, owed).ConfigureAwait(false);
            }
        });

    private async Task PruneAsync(CancellationToken ct)
    {
        var keep = (await settings.GetAsync(ct).ConfigureAwait(false)).ClaimRunKeepDays;
        await store.PruneAsync(Math.Max(SiteSettings.MinClaimRunKeepDays, keep), ct).ConfigureAwait(false);
    }

    private async Task RetryOwedFinishesAsync(CancellationToken ct)
    {
        foreach (var (runId, stop) in _finishOwed)
        {
            try
            {
                await store.FinishAsync(runId, stop, ct).ConfigureAwait(false);
                _finishOwed.TryRemove(runId, out _);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger?.LogWarning(ex, "Claim run {RunId} still could not be finished; it will be tried again shortly", runId);
            }
        }
    }

    /// <summary>
    /// Runs one write up to <see cref="WriteAttempts"/> times, waiting a little longer after each failure. False when it never
    /// worked or the host is stopping (logged); never throws.
    /// </summary>
    private async Task<bool> WriteAsync(Func<Task> write, string what, long runId, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await write().ConfigureAwait(false);
                return true;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return false;
            }
            catch (Exception ex)
            {
                logger?.LogWarning(ex, "Claim run {RunId}: {What} failed (attempt {Attempt} of {Max})", runId, what, attempt, WriteAttempts);
                if (attempt >= WriteAttempts)
                    return false;
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(attempt), time, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return false;
            }
        }
    }

    private async Task ProcessAsync(CancellationToken ct)
    {
        var active = new List<Task>();
        try
        {
            while (!_interrupted)
            {
                await InterruptLeftoversAsync(ct).ConfigureAwait(false);
                if (!_interrupted)
                    await Task.Delay(RetryAfter, time, ct).ConfigureAwait(false);
            }

            var reader = _queue.Reader;
            while (await reader.WaitToReadAsync(ct).ConfigureAwait(false))
            {
                // The limit is read each time a run is about to start, so a changed setting applies to the next run.
                while (true)
                {
                    active.RemoveAll(t => t.IsCompleted);
                    if (active.Count < await WorkersAsync(ct).ConfigureAwait(false))
                        break;
                    await Task.WhenAny(active).WaitAsync(ct).ConfigureAwait(false);
                }

                if (reader.TryRead(out var runId))
                    active.Add(RunOneAsync(runId, ct));
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        finally
        {
            await Task.WhenAll(active).ConfigureAwait(false); // each run ends quickly once the token is cancelled
        }
    }

    private async Task<int> WorkersAsync(CancellationToken ct)
    {
        try
        {
            return Math.Clamp(
                (await settings.GetAsync(ct).ConfigureAwait(false)).ClaimRunWorkers,
                SiteSettings.MinClaimRunWorkers,
                SiteSettings.MaxClaimRunWorkers
            );
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "The claim run limit could not be read; using the default");
            return new SiteSettings().ClaimRunWorkers;
        }
    }

    /// <summary>Never throws. A cancelled host leaves the run active; any other failure still finishes it.</summary>
    private async Task RunOneAsync(long runId, CancellationToken ct)
    {
        var stop = ClaimStop.None;
        try
        {
            var run = await store.GetAsync(runId, ct).ConfigureAwait(false);
            if (run is not { Active: true })
                return;
            await store.MarkRunningAsync(runId, ct).ConfigureAwait(false);

            foreach (var code in run.Codes.Where(c => c.Result is null).OrderBy(c => c.Position))
            {
                try
                {
                    // One code at a time: the game's rate limits and the owner's pause apply between codes.
                    using var scope = scopes.CreateScope();
                    var redeem = scope.ServiceProvider.GetRequiredService<GiftRedeemService>();
                    var (result, outcome) = await redeem.RedeemNowAsync(run.GovernorId, code.CodeId, ct).ConfigureAwait(false);
                    if (result == RedeemNowResult.Paused)
                    {
                        stop = ClaimStop.Paused;
                        break;
                    }
                    if (result == RedeemNowResult.Postponed)
                    {
                        stop = ClaimStop.Postponed;
                        break;
                    }
                    if (result == RedeemNowResult.NotRegistered)
                    {
                        stop = ClaimStop.NotEligible;
                        break;
                    }

                    var written =
                        result == RedeemNowResult.CodeNotActive ? ClaimRun.Skipped : outcome?.ToString() ?? nameof(RedeemOutcome.Failed);
                    await WriteAsync(() => store.SetResultAsync(runId, code.Position, written, ct), "writing a code's result", runId, ct)
                        .ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    logger?.LogWarning(ex, "Claim run {RunId}: code at position {Position} failed", runId, code.Position);
                    await WriteAsync(
                            () => store.SetResultAsync(runId, code.Position, nameof(RedeemOutcome.Failed), ct),
                            "writing a code's result",
                            runId,
                            ct
                        )
                        .ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return; // shutting down: leave the run active; the next start marks it interrupted
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "Claim run {RunId} failed; finishing it with what it has", runId);
        }

        if (!await WriteAsync(() => store.FinishAsync(runId, stop, ct), "finishing", runId, ct).ConfigureAwait(false) && !ct.IsCancellationRequested)
            _finishOwed[runId] = stop; // the next tick tries again, so the user is not locked out until a restart
    }
}

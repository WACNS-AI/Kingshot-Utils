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
/// stopping token, never a request's. Each run it holds (queued in its channel or running) has a lease that it extends on
/// every tick and after every code; a node that has gone stops extending, and any node's next recovery (at start-up and on
/// every tick) marks a run whose lease has passed interrupted, so a node starting never touches a healthy node's runs. A
/// worker that finds its run no longer active (interrupted underneath it) stops without redeeming the rest.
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

    // How often held runs get their lease extended and expired ones are interrupted; internal liveness timing, not a limit
    // an owner tunes. It must stay well under ClaimRunStore.LeaseFor.
    private static readonly TimeSpan LeaseEvery = TimeSpan.FromSeconds(30);

    // Internal retries of one database write, not a limit an owner tunes: this many tries, waiting 1 s, 2 s, 3 s... between them.
    private const int WriteAttempts = 5;

    // Runs whose finish could not be written even after the retries, with the stop to write. Retried every OwedEvery.
    // Not kept across a restart: once its lease passes, recovery marks the run interrupted and frees its user.
    private readonly ConcurrentDictionary<long, ClaimStop> _finishOwed = new();

    private readonly Channel<long> _queue = Channel.CreateUnbounded<long>(new UnboundedChannelOptions { SingleReader = true });

    // The runs this node is responsible for: queued in its channel, running, or finished but with the finish still owed.
    private readonly ConcurrentDictionary<long, byte> _held = new();

    /// <summary>Queues a stored run on this node, which then keeps its lease alive. The table is the bound: a user has at most one active run.</summary>
    public bool Enqueue(long runId)
    {
        _held[runId] = 0;
        if (_queue.Writer.TryWrite(runId))
            return true;
        _held.TryRemove(runId, out _);
        return false;
    }

    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        // Only runs whose lease has passed: a node starting here leaves the runs of healthy nodes alone. A failure is
        // logged and the lease tick tries again.
        await DbLane.RunInBackgroundAsync(() => LeaseTickAsync(cancellationToken)).ConfigureAwait(false);
        await base.StartAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Extends the lease of every run this node holds, then interrupts the runs of nodes that have gone. Never throws.</summary>
    private async Task LeaseTickAsync(CancellationToken ct)
    {
        try
        {
            await store.ExtendLeasesAsync(_held.Keys.ToList(), ct).ConfigureAwait(false);
            var n = await store.InterruptExpiredAsync(ct).ConfigureAwait(false);
            if (n > 0)
                logger?.LogInformation("{Count} claim run(s) whose node had gone were marked interrupted", n);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "Claim run leases could not be renewed or expired runs could not be marked interrupted; it will be tried again shortly");
        }
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        DbLane.RunInBackgroundAsync(async () =>
        {
            var prune = JobLoop.RunAsync("claim-run-prune", PruneEvery, time, logger, PruneAsync, stoppingToken);
            var owed = JobLoop.RunAsync("claim-run-owed", OwedEvery, time, logger, RetryOwedFinishesAsync, stoppingToken);
            var lease = JobLoop.RunAsync("claim-run-lease", LeaseEvery, time, logger, LeaseTickAsync, stoppingToken);
            try
            {
                await ProcessAsync(stoppingToken).ConfigureAwait(false);
            }
            finally
            {
                await Task.WhenAll(prune, owed, lease).ConfigureAwait(false);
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
                _held.TryRemove(runId, out _);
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

    /// <summary>Never throws. Releases the run from this node's care unless its finish is still owed.</summary>
    private async Task RunOneAsync(long runId, CancellationToken ct)
    {
        var owed = false;
        try
        {
            owed = await ProcessRunAsync(runId, ct).ConfigureAwait(false);
        }
        finally
        {
            if (!owed)
                _held.TryRemove(runId, out _);
        }
    }

    /// <summary>
    /// A cancelled host leaves the run active (its lease then runs out); any other failure still finishes it. Stops at once
    /// when a write shows the run is no longer active. True when the finish could not be written and is owed.
    /// </summary>
    private async Task<bool> ProcessRunAsync(long runId, CancellationToken ct)
    {
        var stop = ClaimStop.None;
        try
        {
            var run = await store.GetAsync(runId, ct).ConfigureAwait(false);
            if (run is not { Active: true } || !await store.MarkRunningAsync(runId, ct).ConfigureAwait(false))
                return false;

            foreach (var code in run.Codes.Where(c => c.Result is null).OrderBy(c => c.Position))
            {
                var lost = false;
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
                    lost = await WriteResultAsync(runId, code.Position, written, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    logger?.LogWarning(ex, "Claim run {RunId}: code at position {Position} failed", runId, code.Position);
                    lost = await WriteResultAsync(runId, code.Position, nameof(RedeemOutcome.Failed), ct).ConfigureAwait(false);
                }

                if (lost || !await StillMineAfterExtendingAsync(runId, ct).ConfigureAwait(false))
                {
                    logger?.LogWarning("Claim run {RunId} is no longer active (interrupted); this node stops processing it", runId);
                    return false;
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return false; // shutting down: leave the run active; its lease runs out and a surviving node interrupts it
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "Claim run {RunId} failed; finishing it with what it has", runId);
        }

        if (!await WriteAsync(() => store.FinishAsync(runId, stop, ct), "finishing", runId, ct).ConfigureAwait(false) && !ct.IsCancellationRequested)
        {
            _finishOwed[runId] = stop; // the next tick tries again, so the user is not locked out until the lease runs out
            return true;
        }
        return false;
    }

    /// <summary>Writes a code's result (with retries). True when the run turned out to be no longer active.</summary>
    private async Task<bool> WriteResultAsync(long runId, int position, string result, CancellationToken ct)
    {
        var active = true;
        await WriteAsync(async () => active = await store.SetResultAsync(runId, position, result, ct).ConfigureAwait(false), "writing a code's result", runId, ct)
            .ConfigureAwait(false);
        return !active;
    }

    /// <summary>Extends the run's lease after a code. False only when the run is no longer active; a failed write is left to the tick.</summary>
    private async Task<bool> StillMineAfterExtendingAsync(long runId, CancellationToken ct)
    {
        try
        {
            return await store.ExtendLeaseAsync(runId, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "Claim run {RunId}: its lease could not be extended; the next tick tries again", runId);
            return true;
        }
    }
}

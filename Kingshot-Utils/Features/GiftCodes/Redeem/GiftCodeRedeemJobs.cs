using System.Globalization;
using Kingshot_Utils.Data;
using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Features.Input;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.GiftCodes.Redeem;

/// <summary>A published code is queued for every registered player.</summary>
public sealed class QueueOnGiftCodePublished(GiftRedeemService queue) : IDomainEventHandler<GiftCodePublished>
{
    public Task HandleAsync(GiftCodePublished e, CancellationToken ct) => queue.EnqueueCodeAsync(e.CodeId, ct);
}

/// <summary>
/// Works through the redeem queue on the node holding the job lock, paced to the owner's per-minute limit on each exit.
/// Stops the batch at a captcha answer, or when runs are paused because every exit is cooling down. Isolated: a failure
/// is logged and the next wake-up carries on; no page waits on it.
/// </summary>
public sealed class GiftCodeRedeemJob(
    GiftRedeemService queue,
    IRedeemExits exits,
    ISiteSettingsService settings,
    TimeProvider time,
    ILogger<GiftCodeRedeemJob>? logger = null,
    Jobs.IJobLeadership? leadership = null,
    Jobs.JobStatus? jobStatus = null
) : BackgroundService
{
    public static readonly TimeSpan Tick = TimeSpan.FromSeconds(15);

    protected override Task ExecuteAsync(CancellationToken stoppingToken) => DbLane.RunInBackgroundAsync(() => RunLoopAsync(stoppingToken));

    private async Task RunLoopAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(Tick, time, stoppingToken).ConfigureAwait(false);
                await RunBatchAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger?.LogWarning(ex, "The gift-code redeem run failed");
            }
        }
    }

    /// <summary>One batch (at most a minute's worth of calls over every exit). Returns how many rows were handled.</summary>
    internal async Task<int> RunBatchAsync(CancellationToken ct)
    {
        if (leadership is not null && !await leadership.IsLeaderAsync(ct).ConfigureAwait(false))
            return 0;
        try
        {
            return await RunLeadBatchAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (jobStatus is not null && !ct.IsCancellationRequested)
        {
            // Any break in the batch (reading the queue, a worker) is shown, then handled as before by the caller.
            await jobStatus
                .FailedAsync(Jobs.JobNames.GiftRedeem, ex, time.GetUtcNow() + Tick, CancellationToken.None)
                .ConfigureAwait(false);
            throw;
        }
    }

    private async Task<int> RunLeadBatchAsync(CancellationToken ct)
    {
        var s = await settings.GetAsync(ct).ConfigureAwait(false);
        if (!s.GiftRedeemEnabled)
        {
            await ReportStateAsync(Jobs.JobState.Off, ct).ConfigureAwait(false);
            return 0;
        }

        if ((await queue.StateAsync(ct).ConfigureAwait(false)).IsPaused(time.GetUtcNow().UtcDateTime))
        {
            await ReportStateAsync(Jobs.JobState.Paused, ct).ConfigureAwait(false);
            return 0;
        }

        var batch = Math.Clamp(s.GiftRedeemPerMinute, 1, 60) * exits.All(s).Count;
        var pending = (await queue.DueAsync(batch, ct).ConfigureAwait(false)).ToList();
        if (pending.Count == 0)
        {
            await ReportStateAsync(Jobs.JobState.Idle, ct).ConfigureAwait(false);
            return 0;
        }

        if (jobStatus is not null)
            await jobStatus.StartedAsync(Jobs.JobNames.GiftRedeem, ct).ConfigureAwait(false);
        // A call needs an exit of its own, so more workers than exits would only wait for one.
        var workers = Math.Min(RedeemLimits.Parallel(s), Math.Max(1, exits.All(s).Count));

        var gate = new Lock();
        var inFlight = new HashSet<string>(StringComparer.Ordinal);
        var signal = NewSignal();
        var stop = false;
        var handled = 0;
        Exception? failure = null;

        void Finished(string governorId)
        {
            lock (gate)
            {
                inFlight.Remove(governorId);
                var old = signal;
                signal = NewSignal();
                old.TrySetResult();
            }
        }

        async Task WorkerAsync()
        {
            while (true)
            {
                DueRedemption? row = null;
                Task? wait = null;
                lock (gate)
                {
                    if (stop || pending.Count == 0)
                        return;
                    // Never two rows of one governor at once: a row whose governor is in flight is taken later.
                    var i = pending.FindIndex(r => !inFlight.Contains(r.GovernorId));
                    if (i >= 0)
                    {
                        row = pending[i];
                        pending.RemoveAt(i);
                        inFlight.Add(row.GovernorId);
                    }
                    else
                        wait = signal.Task;
                }

                if (row is null)
                {
                    await wait!.WaitAsync(ct).ConfigureAwait(false);
                    continue;
                }

                try
                {
                    var outcome = await queue.ProcessAsync(row, ct).ConfigureAwait(false);
                    Interlocked.Increment(ref handled);
                    var halt =
                        outcome is RedeemOutcome.NeedsManual
                        || (
                            outcome is null or RedeemOutcome.RateLimited or RedeemOutcome.Failed
                            && (await queue.StateAsync(ct).ConfigureAwait(false)).IsPaused(time.GetUtcNow().UtcDateTime)
                        );
                    if (halt)
                        lock (gate)
                            stop = true;
                }
                finally
                {
                    Finished(row.GovernorId);
                }
            }
        }

        // A worker that fails stops the others from taking new rows; rows already in flight finish, then it is rethrown.
        async Task GuardedAsync()
        {
            try
            {
                await WorkerAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                lock (gate)
                {
                    failure ??= ex;
                    stop = true;
                    var old = signal;
                    signal = NewSignal();
                    old.TrySetResult();
                }
            }
        }

        await Task.WhenAll(Enumerable.Range(0, workers).Select(_ => GuardedAsync())).ConfigureAwait(false);
        if (failure is not null)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();

        if (jobStatus is not null)
        {
            await jobStatus
                .SucceededAsync(Jobs.JobNames.GiftRedeem, time.GetUtcNow() + Tick, await BacklogAsync(ct).ConfigureAwait(false), ct)
                .ConfigureAwait(false);
            // A captcha or a cooling-down exit can pause the run in the middle of the batch.
            if ((await queue.StateAsync(ct).ConfigureAwait(false)).IsPaused(time.GetUtcNow().UtcDateTime))
                await ReportStateAsync(Jobs.JobState.Paused, ct).ConfigureAwait(false);
        }

        return handled;
    }

    /// <summary>Queued redemptions a run would take, or null when they cannot be counted.</summary>
    private async Task<long?> BacklogAsync(CancellationToken ct)
    {
        try
        {
            return await queue.PendingWorkAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogWarning(ex, "Counting the queued redemptions failed");
            return null;
        }
    }

    /// <summary>Records Off, Paused or Idle (also the heartbeat of a quiet job). Never throws.</summary>
    private async Task ReportStateAsync(Jobs.JobState state, CancellationToken ct)
    {
        if (jobStatus is null)
            return;
        var backlog = state == Jobs.JobState.Off ? null : await BacklogAsync(ct).ConfigureAwait(false);
        var next = state == Jobs.JobState.Idle ? time.GetUtcNow() + Tick : (DateTimeOffset?)null;
        // A quiet Idle tick is a heartbeat: it must not wipe the Failed of an earlier batch.
        if (state == Jobs.JobState.Idle)
            await jobStatus.HeartbeatAsync(Jobs.JobNames.GiftRedeem, next, backlog, ct).ConfigureAwait(false);
        else
            await jobStatus.SetStateAsync(Jobs.JobNames.GiftRedeem, state, next, backlog, ct).ConfigureAwait(false);
    }

    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);
}

/// <summary>Registers new members of the owner's chosen alliances every <see cref="SiteSettings.GiftRedeemSyncHours"/>.</summary>
public sealed class GiftCodeRosterSync(
    GiftCodePlayers players,
    GiftRedeemService queue,
    ISiteSettingsService settings,
    TimeProvider time,
    ILogger<GiftCodeRosterSync>? logger = null,
    Jobs.IJobLeadership? leadership = null,
    Jobs.JobStatus? jobStatus = null
) : BackgroundService
{
    public static readonly TimeSpan Tick = TimeSpan.FromMinutes(5);

    protected override Task ExecuteAsync(CancellationToken stoppingToken) => DbLane.RunInBackgroundAsync(() => RunLoopAsync(stoppingToken));

    private async Task RunLoopAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(Tick, time, stoppingToken).ConfigureAwait(false);
                if (leadership is not null && !await leadership.IsLeaderAsync(stoppingToken).ConfigureAwait(false))
                    continue;
                await SyncIfDueAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger?.LogWarning(ex, "The gift-code roster sync failed");
            }
        }
    }

    /// <summary>Syncs when the last sync is older than the owner's interval. True when it ran.</summary>
    internal async Task<bool> SyncIfDueAsync(CancellationToken ct)
    {
        var s = await settings.GetAsync(ct).ConfigureAwait(false);
        // The owner's pause (scheduled runs only: the explicit "Sync now" button does not come through here).
        if (s.RosterSyncPaused)
        {
            if (jobStatus is not null)
                await jobStatus.SetStateAsync(Jobs.JobNames.RosterSync, Jobs.JobState.Paused, null, null, ct).ConfigureAwait(false);
            return false;
        }

        if (s.GiftRedeemSyncAlliances.Count == 0)
        {
            if (jobStatus is not null)
                await jobStatus.SetStateAsync(Jobs.JobNames.RosterSync, Jobs.JobState.Off, null, null, ct).ConfigureAwait(false);
            return false;
        }

        var last = (await queue.StateAsync(ct).ConfigureAwait(false)).LastSyncUtc;
        var every = TimeSpan.FromHours(Math.Clamp(s.GiftRedeemSyncHours, 1, 720));
        if (last is { } l && time.GetUtcNow().UtcDateTime - l < every)
        {
            if (jobStatus is not null)
            {
                var due = new DateTimeOffset(DateTime.SpecifyKind(l, DateTimeKind.Utc)) + every;
                await jobStatus.HeartbeatAsync(Jobs.JobNames.RosterSync, due, null, ct).ConfigureAwait(false);
            }

            return false;
        }
        // The scheduled run is background work: its calls count toward the background budget and show up under their own source.
        using var source = ApiCallSource.Use(ApiCallSource.RosterSync);
        await SyncNowAsync(s, CallPriority.Background, ct).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// Registers the members of every chosen alliance now, and pauses or removes those who left (the owner's
    /// <see cref="SiteSettings.GiftRedeemSyncLeavers"/>). Returns the totals of new and departed IDs.
    /// </summary>
    public async Task<SyncTotals> SyncNowAsync(SiteSettings s, CallPriority priority, CancellationToken ct)
    {
        var every = TimeSpan.FromHours(Math.Clamp(s.GiftRedeemSyncHours, 1, 720));
        if (jobStatus is not null)
            await jobStatus.StartedAsync(Jobs.JobNames.RosterSync, ct).ConfigureAwait(false);
        try
        {
            var added = 0;
            var left = 0;
            var rosters = new List<SyncedRoster>();
            var complete = true;
            string? problem = null;
            foreach (var entry in s.GiftRedeemSyncAlliances)
            {
                if (!TryParseAlliance(entry, out var kid, out var tag))
                    continue;
                var (result, roster) = await players
                    .RefreshRosterAsync(kid, tag, GiftCodePlayers.SourceSync, priority, ct)
                    .ConfigureAwait(false);
                added += result.Added;
                if (roster is not null)
                    rosters.Add(roster);
                else
                {
                    complete = false;
                    problem ??= $"The roster of {entry} could not be read ({result.Status}).";
                }

                if (result.Status != MightPulseStatus.Ok)
                    logger?.LogInformation("Roster sync of {Alliance} got {Status}", entry, result.Status);
            }

            if (complete && s.GiftRedeemSyncLeavers != GiftRedeemLeaverAction.Keep)
                foreach (var roster in rosters)
                    left += await players.ApplyLeaversAsync(roster, s.GiftRedeemSyncLeavers, ct).ConfigureAwait(false);

            await queue.MarkSyncedAsync(ct).ConfigureAwait(false);
            if (jobStatus is not null)
            {
                var next = time.GetUtcNow() + every;
                if (problem is null)
                    await jobStatus.SucceededAsync(Jobs.JobNames.RosterSync, next, null, ct).ConfigureAwait(false);
                else
                    await jobStatus.FailedAsync(Jobs.JobNames.RosterSync, problem, next, ct).ConfigureAwait(false);
            }

            return new SyncTotals(added, left);
        }
        catch (Exception ex) when (jobStatus is not null && !ct.IsCancellationRequested)
        {
            await jobStatus.FailedAsync(Jobs.JobNames.RosterSync, ex, time.GetUtcNow() + every, CancellationToken.None).ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>"1241/NAM" → (1241, "NAM").</summary>
    public static bool TryParseAlliance(string? entry, out int kid, out string tag)
    {
        kid = 0;
        tag = "";
        var slash = entry?.IndexOf('/') ?? -1;
        if (slash <= 0 || !IdParsing.TryParseKingdomId(entry![..slash], out kid))
            return false;
        tag = entry[(slash + 1)..].Trim();
        return tag.Length is > 0 and <= IdParsing.AllianceTagMaxLength;
    }

    public static string Format(int kid, string tag) => kid.ToString(CultureInfo.InvariantCulture) + "/" + tag;
}

/// <summary>What one roster sync did: new IDs registered, and IDs paused or removed for leaving.</summary>
public sealed record SyncTotals(int Added, int Left);

using System.Globalization;
using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Features.Input;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.GiftCodes.Redeem;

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
    Jobs.IJobLeadership? leadership = null
) : BackgroundService
{
    public static readonly TimeSpan Tick = TimeSpan.FromSeconds(15);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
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
        var s = await settings.GetAsync(ct).ConfigureAwait(false);
        if (!s.GiftRedeemEnabled || (await queue.StateAsync(ct).ConfigureAwait(false)).IsPaused(time.GetUtcNow().UtcDateTime))
            return 0;

        var batch = Math.Clamp(s.GiftRedeemPerMinute, 1, 60) * exits.All(s).Count;
        var pending = (await queue.DueAsync(batch, ct).ConfigureAwait(false)).ToList();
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
        return handled;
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
    Jobs.IJobLeadership? leadership = null
) : BackgroundService
{
    public static readonly TimeSpan Tick = TimeSpan.FromMinutes(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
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
        if (s.GiftRedeemSyncAlliances.Count == 0)
            return false;
        var last = (await queue.StateAsync(ct).ConfigureAwait(false)).LastSyncUtc;
        if (last is { } l && time.GetUtcNow().UtcDateTime - l < TimeSpan.FromHours(Math.Clamp(s.GiftRedeemSyncHours, 1, 720)))
            return false;
        await SyncNowAsync(s, CallPriority.Background, ct).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// Registers the members of every chosen alliance now, and pauses or removes those who left (the owner's
    /// <see cref="SiteSettings.GiftRedeemSyncLeavers"/>). Returns the totals of new and departed IDs.
    /// </summary>
    public async Task<SyncTotals> SyncNowAsync(SiteSettings s, CallPriority priority, CancellationToken ct)
    {
        var added = 0;
        var left = 0;
        var rosters = new List<SyncedRoster>();
        var complete = true;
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
                complete = false;
            if (result.Status != MightPulseStatus.Ok)
                logger?.LogInformation("Roster sync of {Alliance} got {Status}", entry, result.Status);
        }

        if (complete && s.GiftRedeemSyncLeavers != GiftRedeemLeaverAction.Keep)
            foreach (var roster in rosters)
                left += await players.ApplyLeaversAsync(roster, s.GiftRedeemSyncLeavers, ct).ConfigureAwait(false);

        await queue.MarkSyncedAsync(ct).ConfigureAwait(false);
        return new SyncTotals(added, left);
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

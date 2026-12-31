using Kingshot_Utils.Jobs;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Transfers;

/// <summary>
/// Keeps the stored transfers current (kingdom feeds spec §4). Leader only, a tick a minute: the list of transfers every
/// <c>transfers.index_hours</c>, then the groups <see cref="TransferSchedule.Due"/> names, one after another, within the background daily
/// budget. A failed read waits for its next interval and the others go on; the job stays Failed while any read is still waiting. Once a
/// day, also while the feed is off, it deletes the months past <c>transfers.keep_months</c> and the moves of removed players. It writes no
/// change event and sends no alert.
/// </summary>
public sealed class TransferFeedJob(
    TransferFeedReader reader,
    TransferStore store,
    TransferKingdoms kingdoms,
    ISettings settings,
    ISiteSettingsService site,
    TimeProvider time,
    ILogger<TransferFeedJob>? logger = null,
    ApiCallLog? callLog = null,
    IJobLeadership? leadership = null,
    JobStatus? jobStatus = null
) : BackgroundService
{
    public static readonly TimeSpan Tick = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan CleanUpEvery = TimeSpan.FromDays(1);

    /// <summary>The groups whose last read failed: when it was tried, and the error to report until it is read.</summary>
    private readonly Dictionary<(string Month, int Group), (DateTimeOffset At, string Error)> _failed = [];
    private DateTimeOffset? _indexAttempt;
    private string? _indexError;
    private DateTimeOffset? _lastCleanUp;
    private string? _cleanUpError;

    private enum Outcome
    {
        Read,
        Failed,

        /// <summary>Nothing more can be asked in this tick.</summary>
        Stop,
    }

    /// <summary>What one tick did, for the job's status.</summary>
    private sealed class Report
    {
        public bool Started;
        public int Read;

        /// <summary>A failure of the tick itself, not of one read.</summary>
        public string? Error;
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        JobLoop.RunAsync(JobNames.Transfers, Tick, time, logger, ct => RunOnceAsync(time.GetUtcNow(), ct), stoppingToken);

    internal async Task RunOnceAsync(DateTimeOffset now, CancellationToken ct)
    {
        if (leadership is not null && !await leadership.IsLeaderAsync(ct).ConfigureAwait(false))
            return;
        var o = TransferOptions.From(settings);
        var cleanUpFailed = await CleanUpAsync(now, o, ct).ConfigureAwait(false);
        if (!o.Enabled)
        {
            // The note is the clean-up's error; an empty one clears it.
            if (jobStatus is not null)
                await jobStatus.SetStateAsync(JobNames.Transfers, JobState.Off, null, null, _cleanUpError ?? "", ct).ConfigureAwait(false);
            return;
        }

        using var activity = Diagnostics.Telemetry.StartRoot("TransferFeedJob tick");
        var report = new Report();
        try
        {
            await ReadDueAsync(report, now, o, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested) // a timed-out call is a cancellation too
        {
            // Without this a started run would stay "running" until the next tick called it idle.
            logger?.LogWarning(ex, "The transfers job failed; it will run again at the next tick");
            report.Error = ex.Message;
        }

        if (jobStatus is null)
            return;

        string[] errors =
        [
            .. new[] { report.Error, _cleanUpError, _indexError }.OfType<string>(),
            .. _failed.OrderByDescending(f => f.Key.Month, StringComparer.Ordinal).ThenBy(f => f.Key.Group).Select(f => f.Value.Error),
        ];
        var next = time.GetUtcNow() + Tick;
        // A tick that asked for nothing only beats: that keeps an earlier Failed.
        if (errors.Length > 0 && (report.Started || cleanUpFailed || report.Error is not null))
            await jobStatus.FailedAsync(JobNames.Transfers, string.Join("; ", errors), next, ct).ConfigureAwait(false);
        else if (errors.Length == 0 && report.Read > 0)
            await jobStatus.SucceededAsync(JobNames.Transfers, next, null, ct).ConfigureAwait(false);
        else
            await jobStatus.HeartbeatAsync(JobNames.Transfers, next, null, ct).ConfigureAwait(false);
    }

    private async Task ReadDueAsync(Report report, DateTimeOffset now, TransferOptions o, CancellationToken ct)
    {
        // The stored time makes a restart wait; the attempt time stops an empty or failed answer being asked for every tick.
        DateTimeOffset? last = await store.IndexSeenAsync(ct).ConfigureAwait(false) is { } seen ? new DateTimeOffset(seen) : null;
        if (_indexAttempt is { } tried && (last is null || tried > last))
            last = tried;
        if (last is null || now - last >= TimeSpan.FromHours(o.IndexHours))
        {
            var attempt = time.GetUtcNow();
            var keptFrom = TransferSchedule.PurgeBefore(now.UtcDateTime, o.KeepMonths);
            var (outcome, error) = await ReadAsync(report, "transfer list", () => reader.ReadIndexAsync(keptFrom, ct), ct)
                .ConfigureAwait(false);
            if (outcome == Outcome.Stop)
                return;
            _indexAttempt = attempt;
            _indexError = error;
        }

        var windows = await store.WindowsAsync(ct).ConfigureAwait(false);
        var selected = await kingdoms.SelectedAsync(o, ct).ConfigureAwait(false);

        // A failure of a group the job reads no more has no retry to wait for.
        var pending = TransferSchedule
            .Pending(windows, now.UtcDateTime, o, selected)
            .Select(p => (p.Window.Month, p.Group.Group))
            .ToHashSet();
        foreach (var key in _failed.Keys.Where(k => !pending.Contains(k)).ToList())
            _failed.Remove(key);

        foreach (var (month, group) in TransferSchedule.Due(windows, now.UtcDateTime, o, selected))
        {
            ct.ThrowIfCancellationRequested();
            var attempt = time.GetUtcNow();
            var window = windows.First(w => w.Month == month);
            if (
                _failed.TryGetValue((month, group.Group), out var failed)
                && attempt - failed.At < TransferSchedule.RetryAfter(window, now.UtcDateTime, o)
            )
                continue;

            var (outcome, error) = await ReadAsync(
                    report,
                    $"{month} group {group.Group}",
                    () => reader.ReadGroupAsync(month, group, ct),
                    ct
                )
                .ConfigureAwait(false);
            if (outcome == Outcome.Stop)
                return;
            if (error is not null)
                _failed[(month, group.Group)] = (attempt, error);
            else
                _failed.Remove((month, group.Group));
        }
    }

    /// <summary>The error is set exactly when the outcome is <see cref="Outcome.Failed"/>.</summary>
    private async Task<(Outcome Outcome, string? Error)> ReadAsync(
        Report report,
        string what,
        Func<Task<MightPulseResult<object>>> read,
        CancellationToken ct
    )
    {
        var budget = (await site.GetAsync(ct).ConfigureAwait(false)).BackgroundMaxCallsPerDay;
        if (callLog is not null && await callLog.CallsTodayAsync(ApiCallSource.Background, ct).ConfigureAwait(false) >= budget)
        {
            logger?.LogInformation("The background daily budget ({Budget}) is used up; the transfers job waits for tomorrow", budget);
            return (Outcome.Stop, null);
        }

        if (!report.Started && jobStatus is not null)
            await jobStatus.StartedAsync(JobNames.Transfers, ct).ConfigureAwait(false);
        report.Started = true;

        string error;
        Exception? thrown = null;
        try
        {
            using var source = ApiCallSource.Use(ApiCallSource.Transfers);
            var result = await read().ConfigureAwait(false);
            if (ResilientMightPulseClient.CanRetrySoon(result))
                return (Outcome.Stop, null); // nothing was fetched: the next tick asks again, not the next interval
            if (result.Status == MightPulseStatus.Ok)
            {
                report.Read++;
                return (Outcome.Read, null);
            }

            error = result.ErrorCode ?? result.Status.ToString();
        }
        catch (Exception ex) when (!ct.IsCancellationRequested) // a timed-out call is a cancellation too
        {
            thrown = ex;
            error = ex.Message;
        }

        logger?.LogWarning(thrown, "Transfers: {What} was not read ({Error})", what, error);
        return (Outcome.Failed, $"{what}: {error}");
    }

    /// <summary>True when the clean-up ran in this tick and a step failed. Its error stays until a clean-up works.</summary>
    private async Task<bool> CleanUpAsync(DateTimeOffset now, TransferOptions o, CancellationToken ct)
    {
        if (_lastCleanUp is { } last && now - last < CleanUpEvery)
            return false;
        _lastCleanUp = now; // also when it fails: a failing clean-up retries tomorrow, not every minute

        var errors = new List<string>();
        async Task StepAsync(Func<Task> step)
        {
            try
            {
                await step().ConfigureAwait(false);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                logger?.LogWarning(ex, "Cleaning up the stored transfers failed");
                errors.Add($"clean-up: {ex.Message}");
            }
        }

        if (TransferSchedule.PurgeBefore(now.UtcDateTime, o.KeepMonths) is { } before)
            await StepAsync(() => store.PurgeAsync(before, ct)).ConfigureAwait(false);
        await StepAsync(() => store.DeleteRemovedAsync(ct)).ConfigureAwait(false);
        _cleanUpError = errors.Count == 0 ? null : string.Join("; ", errors);
        return _cleanUpError is not null;
    }
}

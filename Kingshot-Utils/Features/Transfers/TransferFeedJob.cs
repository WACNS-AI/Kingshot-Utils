using Kingshot_Utils.Jobs;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Transfers;

/// <summary>
/// Keeps the stored transfers current (kingdom feeds spec §4). Leader only, a tick a minute: the list of transfers every
/// <c>transfers.index_hours</c>, then the groups <see cref="TransferSchedule.Due"/> names, one after another, within the background daily
/// budget. A failed read waits for its next interval and the others go on. Once a day, also while the feed is off, it deletes the months
/// past <c>transfers.keep_months</c> and the moves of removed players. It writes no change event and sends no alert.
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

    /// <summary>The groups whose last read failed, and when it was tried.</summary>
    private readonly Dictionary<(string Month, int Group), DateTimeOffset> _failed = [];
    private DateTimeOffset? _indexAttempt;
    private DateTimeOffset? _lastCleanUp;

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
        public readonly List<string> Failures = [];
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        JobLoop.RunAsync(JobNames.Transfers, Tick, time, logger, ct => RunOnceAsync(time.GetUtcNow(), ct), stoppingToken);

    internal async Task RunOnceAsync(DateTimeOffset now, CancellationToken ct)
    {
        if (leadership is not null && !await leadership.IsLeaderAsync(ct).ConfigureAwait(false))
            return;
        var o = TransferOptions.From(settings);
        await CleanUpAsync(now, o, ct).ConfigureAwait(false);
        if (!o.Enabled)
        {
            if (jobStatus is not null)
                await jobStatus.SetStateAsync(JobNames.Transfers, JobState.Off, null, null, ct).ConfigureAwait(false);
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
            report.Failures.Add(ex.Message);
        }

        if (jobStatus is null)
            return;

        var next = time.GetUtcNow() + Tick;
        if (report.Failures.Count > 0)
            await jobStatus.FailedAsync(JobNames.Transfers, string.Join("; ", report.Failures), next, ct).ConfigureAwait(false);
        else if (report.Read > 0)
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
            var outcome = await ReadAsync(report, "transfer list", () => reader.ReadIndexAsync(ct), ct).ConfigureAwait(false);
            if (outcome == Outcome.Stop)
                return;
            _indexAttempt = attempt;
        }

        var windows = await store.WindowsAsync(ct).ConfigureAwait(false);
        var selected = await kingdoms.SelectedAsync(o, ct).ConfigureAwait(false);
        foreach (var (month, group) in TransferSchedule.Due(windows, now.UtcDateTime, o, selected))
        {
            ct.ThrowIfCancellationRequested();
            var attempt = time.GetUtcNow();
            var window = windows.First(w => w.Month == month);
            if (
                _failed.TryGetValue((month, group.Group), out var failed)
                && attempt - failed < TransferSchedule.RetryAfter(window, now.UtcDateTime, o)
            )
                continue;

            var outcome = await ReadAsync(report, $"{month} group {group.Group}", () => reader.ReadGroupAsync(month, group, ct), ct)
                .ConfigureAwait(false);
            if (outcome == Outcome.Stop)
                return;
            if (outcome == Outcome.Failed)
                _failed[(month, group.Group)] = attempt;
            else
                _failed.Remove((month, group.Group));
        }
    }

    private async Task<Outcome> ReadAsync(Report report, string what, Func<Task<MightPulseResult<object>>> read, CancellationToken ct)
    {
        var budget = (await site.GetAsync(ct).ConfigureAwait(false)).BackgroundMaxCallsPerDay;
        if (callLog is not null && await callLog.CallsTodayAsync(ApiCallSource.Background, ct).ConfigureAwait(false) >= budget)
        {
            logger?.LogInformation("The background daily budget ({Budget}) is used up; the transfers job waits for tomorrow", budget);
            return Outcome.Stop;
        }

        if (!report.Started && jobStatus is not null)
            await jobStatus.StartedAsync(JobNames.Transfers, ct).ConfigureAwait(false);
        report.Started = true;

        string error;
        try
        {
            using var source = ApiCallSource.Use(ApiCallSource.Transfers);
            var result = await read().ConfigureAwait(false);
            if (ResilientMightPulseClient.CanRetrySoon(result))
                return Outcome.Stop; // nothing was fetched: the next tick asks again, not the next interval
            if (result.Status == MightPulseStatus.Ok)
            {
                report.Read++;
                return Outcome.Read;
            }

            error = result.ErrorCode ?? result.Status.ToString();
        }
        catch (Exception ex) when (!ct.IsCancellationRequested) // a timed-out call is a cancellation too
        {
            logger?.LogWarning(ex, "Reading {What} failed", what);
            error = ex.Message;
        }

        logger?.LogWarning("Transfers: {What} was not read ({Error})", what, error);
        report.Failures.Add($"{what}: {error}");
        return Outcome.Failed;
    }

    private async Task CleanUpAsync(DateTimeOffset now, TransferOptions o, CancellationToken ct)
    {
        if (_lastCleanUp is { } last && now - last < CleanUpEvery)
            return;
        _lastCleanUp = now; // also when it fails: a failing clean-up retries tomorrow, not every minute
        try
        {
            if (TransferSchedule.PurgeBefore(now.UtcDateTime, o.KeepMonths) is { } before)
                await store.PurgeAsync(before, ct).ConfigureAwait(false);
            await store.DeleteRemovedAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested) // a timed-out call is a cancellation too
        {
            logger?.LogWarning(ex, "Cleaning up the stored transfers failed");
        }
    }
}

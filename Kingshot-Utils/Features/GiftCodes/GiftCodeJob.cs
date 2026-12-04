using Kingshot_Utils.Data;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.GiftCodes;

/// <summary>
/// Checks the gift-code sources every <see cref="SiteSettings.GiftCodeCheckIntervalMinutes"/>, on the node that holds
/// the job lock. Wakes once a minute and runs when the last run is old enough, so
/// a restart neither skips a check nor runs an extra one.
/// </summary>
public sealed class GiftCodeJob(
    GiftCodeCheckService checks,
    ISiteSettingsService settings,
    TimeProvider time,
    ILogger<GiftCodeJob>? logger = null,
    Jobs.IJobLeadership? leadership = null,
    Jobs.JobStatus? jobStatus = null
) : BackgroundService
{
    public static readonly TimeSpan Tick = TimeSpan.FromMinutes(1);

    protected override Task ExecuteAsync(CancellationToken stoppingToken) => DbLane.RunInBackgroundAsync(() => RunLoopAsync(stoppingToken));

    private async Task RunLoopAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(Tick, time, stoppingToken).ConfigureAwait(false);
                if (stoppingToken.IsCancellationRequested)
                    break;
                await TickAsync(time.GetUtcNow(), stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger?.LogWarning(ex, "The gift-code check failed");
            }
        }
    }

    /// <summary>One wake-up. True when a check ran.</summary>
    internal async Task<bool> TickAsync(DateTimeOffset now, CancellationToken ct)
    {
        if (leadership is not null && !await leadership.IsLeaderAsync(ct).ConfigureAwait(false))
            return false;
        var s = await settings.GetAsync(ct).ConfigureAwait(false);
        if (!s.GiftCodeCheckEnabled)
        {
            if (jobStatus is not null)
                await jobStatus.SetOffUnlessPausedAsync(Jobs.JobNames.GiftCodes, ct).ConfigureAwait(false);
            return false;
        }

        var interval = TimeSpan.FromMinutes(Math.Clamp(s.GiftCodeCheckIntervalMinutes, 5, 1440));
        if (await checks.LastStartedAsync(ct).ConfigureAwait(false) is { } last && now.UtcDateTime - last < interval)
        {
            // Nothing to do yet: a heartbeat, so a quiet job is told apart from a stalled one. A failed run stays shown as failed.
            if (jobStatus is not null)
            {
                var due = new DateTimeOffset(DateTime.SpecifyKind(last, DateTimeKind.Utc)) + interval;
                await jobStatus.HeartbeatAsync(Jobs.JobNames.GiftCodes, due, null, ct).ConfigureAwait(false);
            }

            return false;
        }

        if (jobStatus is not null)
            await jobStatus.StartedAsync(Jobs.JobNames.GiftCodes, ct).ConfigureAwait(false);
        try
        {
            var run = await checks.RunAsync(GiftCodeCheckService.TriggerSchedule, ct).ConfigureAwait(false);
            if (jobStatus is not null)
            {
                var next = now + interval;
                // Every source held back as unavailable is not a recovery: nothing was fetched, so the failure stays.
                var onlySkipped = run.SourcesChecked == 0 && run.SourcesSkipped > 0;
                if (onlySkipped || (run.SourcesChecked > 0 && run.SourcesFailed >= run.SourcesChecked))
                {
                    var why = run.Details.FirstOrDefault(d => d.Outcome is "failed" or "unavailable" or "skipped");
                    await jobStatus
                        .FailedAsync(
                            Jobs.JobNames.GiftCodes,
                            why is null ? "Every source failed."
                            : onlySkipped ? $"{why.Name}: {why.Error ?? "unavailable"} (every source is unavailable; not retried yet)"
                            : $"{why.Name}: {why.Error ?? why.Outcome}",
                            next,
                            ct
                        )
                        .ConfigureAwait(false);
                }
                else
                    await jobStatus.SucceededAsync(Jobs.JobNames.GiftCodes, next, null, ct).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (jobStatus is not null && !ct.IsCancellationRequested)
        {
            await jobStatus.FailedAsync(Jobs.JobNames.GiftCodes, ex, now + interval, CancellationToken.None).ConfigureAwait(false);
            throw;
        }

        return true;
    }
}

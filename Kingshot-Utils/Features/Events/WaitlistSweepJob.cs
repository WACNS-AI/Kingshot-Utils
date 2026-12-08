using Kingshot_Utils.Data;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Events;

/// <summary>
/// Every <see cref="EventSettings.WaitlistSweepMinutes"/> minutes, on the node that holds the job lock: fills free places from
/// the waitlists of events that are still open or not yet started. It catches what the direct triggers (a withdrawal, an owner
/// removal) cannot see, such as a cap raised or a type switched back on. Promotion is idempotent and runs under the event lock.
/// </summary>
public sealed class WaitlistSweepJob(
    SignupService signups,
    ISettings catalog,
    TimeProvider time,
    ILogger<WaitlistSweepJob>? logger = null,
    Jobs.IJobLeadership? leadership = null
) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => DbLane.RunInBackgroundAsync(() => RunLoopAsync(stoppingToken));

    private async Task RunLoopAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var minutes = await catalog.GetAsync(EventSettings.WaitlistSweepMinutes, stoppingToken).ConfigureAwait(false);
                await Task.Delay(TimeSpan.FromMinutes(Math.Clamp(minutes, 1, 60)), time, stoppingToken).ConfigureAwait(false);
                if (stoppingToken.IsCancellationRequested)
                    break;
                await TickAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger?.LogWarning(ex, "The waitlist sweep failed");
                try
                {
                    await Task.Delay(TimeSpan.FromMinutes(1), time, stoppingToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
    }

    /// <summary>One wake-up. Returns how many entries moved in; 0 on a node that is not the leader.</summary>
    internal async Task<int> TickAsync(CancellationToken ct)
    {
        if (leadership is not null && !await leadership.IsLeaderAsync(ct).ConfigureAwait(false))
            return 0;
        return await signups.SweepAsync(null, ct).ConfigureAwait(false);
    }
}

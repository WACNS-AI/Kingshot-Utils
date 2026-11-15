using Kingshot_Utils.Settings;

namespace Kingshot_Utils.GiftCodes;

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
    Jobs.IJobLeadership? leadership = null
) : BackgroundService
{
    public static readonly TimeSpan Tick = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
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
            return false;
        var interval = TimeSpan.FromMinutes(Math.Clamp(s.GiftCodeCheckIntervalMinutes, 5, 1440));
        if (await checks.LastStartedAsync(ct).ConfigureAwait(false) is { } last && now.UtcDateTime - last < interval)
            return false;

        await checks.RunAsync(GiftCodeCheckService.TriggerSchedule, ct).ConfigureAwait(false);
        return true;
    }
}

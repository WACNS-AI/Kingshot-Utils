using Kingshot_Utils.Features.SitePages;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Privacy;

/// <summary>
/// The receipt sweep (<c>privacy.sweep.interval_minutes</c>, leader only): clears the contact and address of a decided removal request
/// <c>privacy.removal.contact_keep_days</c> after the decision, and deletes the request row <c>privacy.removal.receipt_keep_days</c> after it.
/// The <c>player_removals</c> entry stays, because it is what keeps the player opted out. Logs the counts only.
/// </summary>
public sealed class RemovalReceiptSweep(
    PlayerRemovals removals,
    ISettings settings,
    TimeProvider time,
    ILogger<RemovalReceiptSweep>? logger = null,
    Kingshot_Utils.Jobs.IJobLeadership? leadership = null
) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var minutes = await settings.GetAsync(PrivacySettings.SweepIntervalMinutes, stoppingToken).ConfigureAwait(false);
                await Task.Delay(TimeSpan.FromMinutes(Math.Clamp(minutes, 5, 1440)), time, stoppingToken).ConfigureAwait(false);
                await Kingshot_Utils.Data.DbLane.RunInBackgroundAsync(() => RunOnceAsync(stoppingToken)).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger?.LogWarning(ex, "The removal receipt sweep failed; it will run again at the next tick");
            }
        }
    }

    /// <summary>
    /// Right after a decision: when <c>privacy.removal.contact_keep_days</c> is 0 ("at once") the contact and address of every decided request are
    /// cleared now, not at the next sweep. Returns how many rows changed (0 when the setting keeps them for a while).
    /// </summary>
    public async Task<int> AfterDecisionAsync(CancellationToken ct)
    {
        if (await settings.GetAsync(PrivacySettings.RemovalContactKeepDays, ct).ConfigureAwait(false) > 0)
            return 0;
        return await removals.ScrubContactsAsync(time.GetUtcNow().UtcDateTime, ct).ConfigureAwait(false);
    }

    /// <summary>One pass; returns (contacts cleared, rows deleted). Zero when this node is not the leader.</summary>
    public async Task<(int Scrubbed, int Deleted)> RunOnceAsync(CancellationToken ct)
    {
        if (leadership is not null && !await leadership.IsLeaderAsync(ct).ConfigureAwait(false))
            return default;
        var now = time.GetUtcNow().UtcDateTime;
        var contactDays = await settings.GetAsync(PrivacySettings.RemovalContactKeepDays, ct).ConfigureAwait(false);
        var receiptDays = await settings.GetAsync(PrivacySettings.RemovalReceiptKeepDays, ct).ConfigureAwait(false);
        var scrubbed = await removals.ScrubContactsAsync(now.AddDays(-contactDays), ct).ConfigureAwait(false);
        var deleted = await removals.DeleteDecidedAsync(now.AddDays(-receiptDays), ct).ConfigureAwait(false);
        if (scrubbed + deleted > 0)
            logger?.LogInformation("Removal receipt sweep: {Scrubbed} contact(s) cleared, {Deleted} decided request(s) deleted", scrubbed, deleted);
        return (scrubbed, deleted);
    }
}

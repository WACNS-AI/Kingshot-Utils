using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Verification;

/// <summary>
/// The verification sweep (<c>verify.sweep.interval_minutes</c>, leader only): deletes pictures past their delete time, ends open attempts
/// past their end or whose pair no longer holds, deletes old attempts (<c>verify.attempt.keep_days</c>), and prunes the screenshots of decided
/// claims (which used to happen only when the owner opened the Claims page). It never calls the API and logs the counts.
/// </summary>
public sealed class VerificationAttemptSweep(
    VerificationAttemptStore attempts,
    GovernorClaimStore claims,
    ISettings settings,
    ISiteSettingsService siteSettings,
    TimeProvider time,
    ILogger<VerificationAttemptSweep>? logger = null,
    Kingshot_Utils.Jobs.IJobLeadership? leadership = null
) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var minutes = await settings.GetAsync(VerifySettings.SweepIntervalMinutes, stoppingToken).ConfigureAwait(false);
                await Task.Delay(TimeSpan.FromMinutes(Math.Clamp(minutes, 1, 60)), time, stoppingToken).ConfigureAwait(false);
                await Kingshot_Utils.Data.DbLane.RunInBackgroundAsync(() => RunOnceAsync(stoppingToken)).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger?.LogWarning(ex, "The verification sweep failed; it will run again at the next tick");
            }
        }
    }

    /// <summary>One pass; returns the counts (images, expired, cancelled, old attempts, claim screenshots). All zero when this node is not the leader.</summary>
    public async Task<(int Images, int Expired, int Cancelled, int Old, int Screenshots)> RunOnceAsync(CancellationToken ct)
    {
        if (leadership is not null && !await leadership.IsLeaderAsync(ct).ConfigureAwait(false))
            return default;
        var now = time.GetUtcNow().UtcDateTime;
        var images = await attempts.DeleteExpiredImagesAsync(now, ct).ConfigureAwait(false);
        var expired = await attempts.ExpireOpenAsync(now, ct).ConfigureAwait(false);
        var cancelled = await attempts.CancelOrphanedAsync(now, ct).ConfigureAwait(false);
        var keep = await settings.GetAsync(VerifySettings.AttemptKeepDays, ct).ConfigureAwait(false);
        var old = await attempts.DeleteOldAsync(now.AddDays(-keep), ct).ConfigureAwait(false);
        var site = await siteSettings.GetAsync(ct).ConfigureAwait(false);
        var shots = await claims.PruneScreenshotsAsync(now.AddDays(-site.ClaimScreenshotKeepDays), ct).ConfigureAwait(false);
        if (images + expired + cancelled + old + shots > 0)
            logger?.LogInformation(
                "Verification sweep: {Images} picture(s) deleted, {Expired} attempt(s) expired, {Cancelled} cancelled, {Old} old attempt(s) deleted, {Shots} claim screenshot(s) pruned",
                images,
                expired,
                cancelled,
                old,
                shots
            );
        return (images, expired, cancelled, old, shots);
    }
}

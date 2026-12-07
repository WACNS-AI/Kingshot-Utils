using Kingshot_Utils.Features.GiftCodes.Redeem;
using Kingshot_Utils.Jobs;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.AdminSite;

/// <summary>
/// The owner's Pause and Resume for the background jobs, driven from the Overview. Each job is flipped through the switch it
/// already has (the crawler's and the gift-code fetch's "enabled" setting, the auto-redeem owner pause, the roster sync's
/// <see cref="SiteSettings.RosterSyncPaused"/>), so the job's own page and the panel always agree. The new state is also
/// written to the job's report right away, so the panel is right before the job's next wake-up. Nothing here runs on its
/// own: it is called only from the owner's POST action.
/// </summary>
public sealed class JobControl(ISiteSettingsService settings, GiftRedeemService redeem, JobStatus jobStatus)
{
    /// <summary>The jobs the owner may pause. The search rebuild has no pause (it only runs when started, and has Stop).</summary>
    public static readonly IReadOnlyList<string> Pausable = [JobNames.Crawler, JobNames.RosterSync, JobNames.GiftRedeem, JobNames.GiftCodes, JobNames.ScheduleMapping];

    public static bool IsPausable(string? job) => job is not null && Pausable.Contains(job, StringComparer.Ordinal);

    /// <summary>Pauses the job. False (and nothing written) when <paramref name="job"/> is not a pausable job.</summary>
    public async Task<bool> PauseAsync(string? job, CancellationToken ct)
    {
        if (!IsPausable(job))
            return false;

        switch (job)
        {
            case JobNames.Crawler:
                await settings.SaveAsync((await settings.GetAsync(ct)) with { CrawlerEnabled = false }, ct);
                break;
            case JobNames.GiftCodes:
                await settings.SaveAsync((await settings.GetAsync(ct)) with { GiftCodeCheckEnabled = false }, ct);
                break;
            case JobNames.RosterSync:
                await settings.SaveAsync((await settings.GetAsync(ct)) with { RosterSyncPaused = true }, ct);
                break;
            case JobNames.GiftRedeem:
                // The auto-redeem page's own Pause button, so the two always agree.
                await redeem.PauseAsync(GiftRedeemService.PauseOwner, null, ct);
                break;
        }

        await jobStatus.SetStateAsync(job!, JobState.Paused, null, null, ct);
        return true;
    }

    /// <summary>Resumes the job. False (and nothing written) when <paramref name="job"/> is not a pausable job.</summary>
    public async Task<bool> ResumeAsync(string? job, CancellationToken ct)
    {
        if (!IsPausable(job))
            return false;

        var s = await settings.GetAsync(ct);
        var reportIdle = true;
        switch (job)
        {
            case JobNames.Crawler:
                await settings.SaveAsync(s with { CrawlerEnabled = true }, ct);
                break;
            case JobNames.GiftCodes:
                await settings.SaveAsync(s with { GiftCodeCheckEnabled = true }, ct);
                break;
            case JobNames.RosterSync:
                await settings.SaveAsync(s with { RosterSyncPaused = false }, ct);
                if (s.GiftRedeemSyncAlliances.Count == 0)
                {
                    // Nothing to sync: it is Off, not Idle.
                    await jobStatus.SetStateAsync(JobNames.RosterSync, JobState.Off, null, null, ct);
                    reportIdle = false;
                }

                break;
            case JobNames.GiftRedeem:
                await redeem.ResumeAsync(ct);
                // Still switched off on its own page: the job reports Off on its next wake-up, never Idle.
                reportIdle = s.GiftRedeemEnabled;
                break;
        }

        if (reportIdle)
            await jobStatus.HeartbeatAsync(job!, null, null, ct);
        return true;
    }
}

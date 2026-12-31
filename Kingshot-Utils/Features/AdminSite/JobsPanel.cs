using Kingshot_Utils.Features.GiftCodes;
using Kingshot_Utils.Features.GiftCodes.Redeem;
using Kingshot_Utils.Features.Schedule;
using Kingshot_Utils.Jobs;

namespace Kingshot_Utils.Features.AdminSite;

/// <summary>What the Overview shows for a job. Stalled is worked out from the age of the report, never stored.</summary>
public enum JobDisplay
{
    Running,
    Idle,
    Paused,
    Off,
    Failed,
    Stalled,

    /// <summary>The job has never reported on this install, so nothing is known about it.</summary>
    NotRun,
}

public enum NextRunKind
{
    /// <summary>The job gave a time.</summary>
    At,

    /// <summary>The job runs only when the owner starts it.</summary>
    OnDemand,

    /// <summary>The job cannot say.</summary>
    Unknown,
}

/// <summary>One row of the Background jobs panel.</summary>
public sealed record JobRowView(
    string Job,
    JobDisplay State,
    DateTimeOffset? LastSuccessUtc,
    NextRunKind Next,
    DateTimeOffset? NextRunUtc,
    long? Backlog,
    string? LastError,
    string Href,
    string? PausedBy = null
)
{
    /// <summary>The owner may pause this job from the panel (the search rebuild has no pause).</summary>
    public bool CanPause => JobControl.IsPausable(Job);

    /// <summary>Pause is offered while the job could be running: not paused, and not switched off on its own page.</summary>
    public bool ShowPause => CanPause && State is not (JobDisplay.Paused or JobDisplay.Off);

    public bool ShowResume => CanPause && State == JobDisplay.Paused;

    /// <summary>The rebuild can be stopped only while it runs.</summary>
    public bool ShowStop => Job == JobNames.SearchRebuild && State == JobDisplay.Running;

    /// <summary>True when the owner's own pause is what holds the job (a captcha or cooling-down exits hold auto-redeem otherwise).</summary>
    public bool PausedByOwner => State == JobDisplay.Paused && (Job != JobNames.GiftRedeem || PausedBy == "owner");

    /// <summary>A crawler or gift-code fetch whose own switch is off: the panel offers the button that turns it on.</summary>
    public bool ShowTurnOn => State == JobDisplay.Off && Job is JobNames.Crawler or JobNames.GiftCodes;

    public bool NeedsAttention => State is JobDisplay.Failed or JobDisplay.Stalled;

    /// <summary>The stored text is a failure only while the job is failed, stalled or running; for a stopped, paused or off job it is a note.</summary>
    public bool TextIsNote => State is JobDisplay.Idle or JobDisplay.Paused or JobDisplay.Off;
}

/// <summary>The panel: one row per covered job, or <see cref="Unknown"/> when the stored reports could not be read.</summary>
public sealed record JobsPanel(IReadOnlyList<JobRowView> Rows, bool Unknown = false);

public static class JobRows
{
    public static string HrefOf(string job) =>
        job switch
        {
            JobNames.Crawler or JobNames.SearchRebuild => "/admin/crawler",
            JobNames.GiftCodes => "/admin/gift-codes",
            JobNames.ChangeDetection => "/admin/history",
            JobNames.ScheduleMapping => "/admin/schedule-mapping",
            JobNames.Transfers => "/admin/kingdom-feeds",
            _ => "/admin/gift-redeem",
        };

    /// <summary>One row for each covered job, in the panel's order. A job that has never reported shows as not run yet.</summary>
    public static IReadOnlyList<JobRowView> Build(
        IReadOnlyList<JobStatusRow> stored,
        DateTimeOffset now,
        TimeSpan stall,
        string? redeemPauseReason = null,
        int crawlerTickSeconds = 30
    ) =>
        JobNames
            .All.Select(job =>
            {
                var row = stored.FirstOrDefault(r => r.Job == job);
                if (row is null)
                    return new JobRowView(job, JobDisplay.NotRun, null, NextFor(job, null), null, null, null, HrefOf(job));

                // A job that only runs on demand is idle most of the time; only a running one can stall.
                var stalled =
                    row.IsStalled(now, EffectiveStall(job, stall, crawlerTickSeconds))
                    && (!JobNames.IsOnDemand(job) || row.State == JobState.Running);
                var display = stalled ? JobDisplay.Stalled : Enum.Parse<JobDisplay>(row.State.ToString());
                return new JobRowView(
                    job,
                    display,
                    row.LastSuccessUtc,
                    NextFor(job, row.NextRunUtc),
                    row.NextRunUtc,
                    row.Backlog,
                    row.LastError,
                    HrefOf(job),
                    display == JobDisplay.Paused && job == JobNames.GiftRedeem ? redeemPauseReason : null
                );
            })
            .ToList();

    /// <summary>
    /// The owner's stall time, but never shorter than two wake-ups of the job itself, so a job that only reports once per
    /// wake-up (an hourly crawler tick, say) is not called stalled between two reports. The rebuild has no wake-up.
    /// </summary>
    public static TimeSpan EffectiveStall(string job, TimeSpan stall, int crawlerTickSeconds)
    {
        var wake = job switch
        {
            JobNames.Crawler => TimeSpan.FromSeconds(Math.Clamp(crawlerTickSeconds, 5, 3600)),
            JobNames.RosterSync => GiftCodeRosterSync.Tick,
            JobNames.GiftCodes => GiftCodeJob.Tick,
            JobNames.GiftRedeem => GiftCodeRedeemJob.Tick,
            JobNames.ChangeDetection => Features.Intel.Changes.ChangeDetectionJob.Tick,
            JobNames.ScheduleMapping => ScheduleMappingJob.Tick,
            JobNames.Transfers => Features.Transfers.TransferFeedJob.Tick,
            _ => TimeSpan.Zero,
        };
        var twice = wake * 2;
        return twice > stall ? twice : stall;
    }

    private static NextRunKind NextFor(string job, DateTimeOffset? next) =>
        next is not null ? NextRunKind.At
        : JobNames.IsOnDemand(job) ? NextRunKind.OnDemand
        : NextRunKind.Unknown;
}

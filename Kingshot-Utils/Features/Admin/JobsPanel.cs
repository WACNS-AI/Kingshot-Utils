using Kingshot_Utils.Jobs;

namespace Kingshot_Utils.Features.Admin;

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
    string Href
)
{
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
            _ => "/admin/gift-redeem",
        };

    /// <summary>One row for each covered job, in the panel's order. A job that has never reported shows as not run yet.</summary>
    public static IReadOnlyList<JobRowView> Build(IReadOnlyList<JobStatusRow> stored, DateTimeOffset now, TimeSpan stall) =>
        JobNames
            .All.Select(job =>
            {
                var row = stored.FirstOrDefault(r => r.Job == job);
                if (row is null)
                    return new JobRowView(job, JobDisplay.NotRun, null, NextFor(job, null), null, null, null, HrefOf(job));

                // A job that only runs on demand is idle most of the time; only a running one can stall.
                var stalled = row.IsStalled(now, stall) && (!JobNames.IsOnDemand(job) || row.State == JobState.Running);
                var display = stalled ? JobDisplay.Stalled : Enum.Parse<JobDisplay>(row.State.ToString());
                return new JobRowView(
                    job,
                    display,
                    row.LastSuccessUtc,
                    NextFor(job, row.NextRunUtc),
                    row.NextRunUtc,
                    row.Backlog,
                    row.LastError,
                    HrefOf(job)
                );
            })
            .ToList();

    private static NextRunKind NextFor(string job, DateTimeOffset? next) =>
        next is not null ? NextRunKind.At
        : JobNames.IsOnDemand(job) ? NextRunKind.OnDemand
        : NextRunKind.Unknown;
}

namespace Kingshot_Utils.Features.Feedback;

/// <summary>
/// Deletes old "Was this useful?" days and old notes (<c>feedback.verdict.keep_days</c>, <c>feedback.notes.keep_days</c>) once an hour (a
/// delete that finds nothing costs one indexed statement). SQL only, no API call. A failure is logged and tried again at the next tick; the job never stops itself.
/// </summary>
public sealed class FeedbackPurgeJob(FeedbackService feedback, TimeProvider time, ILogger<FeedbackPurgeJob>? logger = null) : BackgroundService
{
    public static readonly TimeSpan Tick = TimeSpan.FromHours(1);

    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        Jobs.JobLoop.RunAsync("feedback-purge", Tick, time, logger, feedback.PurgeAsync, stoppingToken);
}

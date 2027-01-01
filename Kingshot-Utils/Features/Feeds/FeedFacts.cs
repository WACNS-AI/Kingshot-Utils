using System.Globalization;
using Kingshot_Utils.Jobs;
using Kingshot_Utils.MightPulse;
using Microsoft.Extensions.Localization;

namespace Kingshot_Utils.Features.Feeds;

/// <summary>
/// What a feed tells the shared facts. <see cref="LastStoredReadUtc"/>: the newest read in its own tables. <see cref="NextReadUtc"/>:
/// when something is next due, not earlier than now; not asked for while the feed is off. <see cref="PageCap"/>: its daily page loads.
/// </summary>
public sealed record FeedState(bool Enabled, DateTime? LastStoredReadUtc, DateTime? NextReadUtc, int PageCap);

/// <summary>The lines every feed's panel has: state, last and next read, last error and today's requests.</summary>
public sealed class FeedFacts(JobStatus jobs, ApiCallLog callLog, TimeProvider time, IStringLocalizer<SharedResource> l)
{
    public async Task<IReadOnlyList<FeedFact>> SharedAsync(IFeedPanel panel, FeedState state, CancellationToken ct)
    {
        var job = (await jobs.AllAsync(ct).ConfigureAwait(false)).FirstOrDefault(r => r.Job == panel.JobName);
        // The first source is the job's, the others are page loads.
        var jobToday = await callLog.CallsTodayAsync([panel.SourceTags[0]], ct).ConfigureAwait(false);
        var pageToday = await callLog.CallsTodayAsync([.. panel.SourceTags.Skip(1)], ct).ConfigureAwait(false);

        // Not everything a job reads leaves a read time in the feed's tables, so its last success counts too.
        DateTimeOffset? read = state.LastStoredReadUtc is { } stored ? new DateTimeOffset(stored) : null;
        if (job?.LastSuccessUtc is { } success && (read is null || success > read))
            read = success;

        var next =
            !state.Enabled ? l["Admin.Feeds.NextOff"].Value
            : state.NextReadUtc is { } due && due > time.GetUtcNow().UtcDateTime ? Time(new DateTimeOffset(due))
            : l["Admin.Feeds.NextNow"].Value;

        // A job that is off notes an empty error at every tick: that is no error.
        var error = string.IsNullOrWhiteSpace(job?.LastError) ? l["Admin.Feeds.NoError"].Value
            : job.LastErrorUtc is { } at ? $"{Time(at)}: {job.LastError}"
            : job.LastError;

        return
        [
            new("Admin.Feeds.Fact.State", l[state.Enabled ? "Admin.Feeds.On" : "Admin.Feeds.Off"].Value),
            new("Admin.Feeds.Fact.LastRead", read is { } last ? Time(last) : l["Admin.Feeds.Never"].Value),
            new("Admin.Feeds.Fact.NextRead", next),
            new("Admin.Feeds.Fact.LastError", error),
            new("Admin.Feeds.Fact.JobToday", Number(jobToday)),
            new(
                "Admin.Feeds.Fact.PageToday",
                string.Format(CultureInfo.CurrentCulture, l["Admin.Feeds.Capped"].Value, Number(pageToday), Number(state.PageCap))
            ),
        ];
    }

    public static string Number(long n) => n.ToString("N0", CultureInfo.InvariantCulture);

    private static string Time(DateTimeOffset at) => at.UtcDateTime.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture);
}

using System.Globalization;
using Kingshot_Utils.Features.Feeds;
using Kingshot_Utils.Jobs;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Settings;
using Microsoft.Extensions.Localization;

namespace Kingshot_Utils.Features.Transfers;

/// <summary>The transfers feed on the kingdom feeds admin page: its state, and the two calls of its test read.</summary>
public sealed class TransferFeedPanel(
    TransferStore store,
    JobStatus jobs,
    ApiCallLog callLog,
    ISettings settings,
    ISiteSettingsService site,
    TimeProvider time,
    IStringLocalizer<SharedResource> l
) : IFeedPanel
{
    public string Key => TransferSettings.Group;

    public string TitleKey => "Admin.Feeds.Transfers.Title";

    public string JobName => JobNames.Transfers;

    public IReadOnlyList<string> SourceTags { get; } = [ApiCallSource.Transfers, ApiCallSource.TransfersPage];

    public async Task<IReadOnlyList<FeedFact>> FactsAsync(CancellationToken ct)
    {
        var counts = await store.CountsAsync(ct).ConfigureAwait(false);
        var job = (await jobs.AllAsync(ct).ConfigureAwait(false)).FirstOrDefault(r => r.Job == JobName);
        var jobToday = await callLog.CallsTodayAsync([ApiCallSource.Transfers], ct).ConfigureAwait(false);
        var pageToday = await callLog.CallsTodayAsync([ApiCallSource.TransfersPage], ct).ConfigureAwait(false);

        // The list of transfers stores no read time of a group, so the job's last success counts too.
        DateTimeOffset? read = counts.LastReadUtc is { } stored ? new DateTimeOffset(stored) : null;
        if (job?.LastSuccessUtc is { } success && (read is null || success > read))
            read = success;

        // A job that is off notes an empty error at every tick: that is no error.
        var error = string.IsNullOrWhiteSpace(job?.LastError) ? l["Admin.Feeds.NoError"].Value
            : job.LastErrorUtc is { } at ? $"{Time(at)}: {job.LastError}"
            : job.LastError;

        return
        [
            new("Admin.Feeds.Fact.State", l[settings.Current(TransferSettings.Enabled) ? "Admin.Feeds.On" : "Admin.Feeds.Off"].Value),
            new("Admin.Feeds.Fact.LastRead", read is { } last ? Time(last) : l["Admin.Feeds.Never"].Value),
            new("Admin.Feeds.Fact.NextCheck", job?.NextRunUtc is { } next ? Time(next) : l["Admin.Feeds.NoCheck"].Value),
            new("Admin.Feeds.Fact.LastError", error),
            new("Admin.Feeds.Transfers.Months", Number(counts.Months)),
            new("Admin.Feeds.Transfers.Groups", Number(counts.Groups)),
            new("Admin.Feeds.Transfers.Moves", Number(counts.Moves)),
            new("Admin.Feeds.Fact.JobToday", Number(jobToday)),
            new(
                "Admin.Feeds.Fact.PageToday",
                Format("Admin.Feeds.Capped", Number(pageToday), Number(settings.Current(TransferSettings.PageLoadMaxPerDay)))
            ),
        ];
    }

    /// <summary>The list of transfers, then one group of the newest one that is over: the home kingdom's, else its first.</summary>
    public async Task<MightPulseResource?> NextProbeAsync(IReadOnlyList<FeedProbeAnswer> done, CancellationToken ct)
    {
        if (done.Count == 0)
            return new TransfersResource();
        if (done is not [{ Result: { Status: MightPulseStatus.Ok, Value: TransferIndexDto index } }])
            return null;

        var now = time.GetUtcNow().UtcDateTime;
        var window = TransferFeedReader
            .Windows(index)
            .Where(w => w.EndsUtc <= now && w.Groups.Count > 0)
            .MaxBy(w => w.Month, StringComparer.Ordinal);
        if (window is null)
            return null;

        var home = (await site.GetAsync(ct).ConfigureAwait(false)).HomeKingdomId;
        var group = window.Groups.FirstOrDefault(g => home >= g.FirstKid && home <= g.LastKid) ?? window.Groups[0];
        return new TransferGroupResource(window.Month, group.Group);
    }

    /// <summary>For the list of transfers: each month with its number of groups.</summary>
    public IReadOnlyList<FeedFact> ProbeFacts(FeedProbeAnswer answer) =>
        answer.Result.Value is TransferIndexDto index
            ?
            [
                .. (index.Transfers ?? [])
                    .Where(t => t?.Month is not null)
                    .Select(t => new FeedFact(
                        "Admin.Feeds.Transfers.Month",
                        t.Groups is { Count: > 0 } groups
                            ? Format("Admin.Feeds.Transfers.MonthGroups", t.Month!, Number(groups.Count))
                            : Format("Admin.Feeds.Transfers.MonthNoGroups", t.Month!)
                    )),
            ]
            : [];

    private string Format(string key, params object[] args) => string.Format(CultureInfo.CurrentCulture, l[key].Value, args);

    private static string Number(long n) => n.ToString("N0", CultureInfo.InvariantCulture);

    private static string Time(DateTimeOffset at) => at.UtcDateTime.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture);
}

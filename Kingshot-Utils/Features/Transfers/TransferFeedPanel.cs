using System.Globalization;
using Kingshot_Utils.Features.Feeds;
using Kingshot_Utils.Jobs;
using Kingshot_Utils.Localization;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Settings;
using Microsoft.Extensions.Localization;

namespace Kingshot_Utils.Features.Transfers;

/// <summary>The transfers feed on the kingdom feeds admin page: its state, and the two calls of its test read.</summary>
public sealed class TransferFeedPanel(
    TransferStore store,
    TransferKingdoms kingdoms,
    FeedFacts shared,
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
        var o = TransferOptions.From(settings);
        DateTime? next = null;
        if (o.Enabled)
        {
            next = TransferSchedule.NextDue(
                await store.WindowsAsync(ct).ConfigureAwait(false),
                await store.IndexSeenAsync(ct).ConfigureAwait(false),
                time.GetUtcNow().UtcDateTime,
                o,
                await kingdoms.SelectedAsync(o, ct).ConfigureAwait(false)
            );
        }

        var state = new FeedState(o.Enabled, counts.LastReadUtc, next, settings.Current(TransferSettings.PageLoadMaxPerDay));
        return
        [
            .. await shared.SharedAsync(this, state, ct).ConfigureAwait(false),
            new("Admin.Feeds.Transfers.Months", FeedFacts.Number(counts.Months)),
            new("Admin.Feeds.Transfers.Groups", FeedFacts.Number(counts.Groups)),
            new("Admin.Feeds.Transfers.Moves", FeedFacts.Number(counts.Moves)),
        ];
    }

    public string? Reject(FeedProbeAnswer answer) =>
        answer.Result.Value switch
        {
            TransferIndexDto index => TransferFeedReader.Reject(index),
            TransferGroupDto group => TransferFeedReader.Reject(group),
            _ => null,
        };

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
                    .Select(t => new FeedFact("Admin.Feeds.Transfers.Month", Month(t.Month!, t.Groups?.Count))),
            ]
            : [];

    /// <summary>A month with its groups; the source sending no list and sending an empty one are told apart.</summary>
    private string Month(string month, int? groups) =>
        string.Format(
            CultureInfo.CurrentCulture,
            l[
                groups switch
                {
                    null => "Admin.Feeds.Transfers.MonthNoGroupsField",
                    0 => "Admin.Feeds.Transfers.MonthEmptyGroups",
                    { } n => Plural.Key("Admin.Feeds.Transfers.MonthGroups", n),
                }
            ].Value,
            month,
            FeedFacts.Number(groups ?? 0)
        );
}

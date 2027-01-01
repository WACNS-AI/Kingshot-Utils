using System.Globalization;
using Kingshot_Utils.Features.Feeds;
using Kingshot_Utils.Features.Privacy;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Transfers;

/// <summary>
/// What the transfers pages are given (kingdom feeds spec §4): the stored moves, and for one kingdom a load from the source when
/// nothing stored covers it or the copy is old. Removed players are left out before saving and filtered again when read.
/// </summary>
[ListsPlayers(PrivacySurface.Feed)]
public sealed class TransferService(
    TransferStore store,
    TransferKingdoms kingdoms,
    FeedPageLoader loader,
    IPlayerPrivacy privacy,
    ISettings settings,
    TimeProvider time
)
{
    /// <summary>The access feature of the transfers pages.</summary>
    public const string Feature = "kingdom.transfers";

    /// <summary>
    /// Null when the feed is off or there is no such month (<paramref name="month"/> null: the newest that has started). A
    /// transfer that has not started is no month of the pages.
    /// <paramref name="wait"/>: whether this page waits for a load it causes.
    /// </summary>
    public async Task<KingdomTransfersVm?> KingdomAsync(int kid, string? month, bool wait, CancellationToken ct)
    {
        var o = TransferOptions.From(settings);
        if (!o.Enabled)
            return null;
        var windows = await store.WindowsAsync(ct);
        var now = time.GetUtcNow().UtcDateTime;
        if (Pick(windows, month, now) is not { } window)
            return null;

        var coverage = await store.CoverageAsync(window.Month, kid, ct);
        FeedLoad? load = null;
        // The cheap checks first: the selected kingdoms are looked up only when a load is otherwise due.
        if (
            IsDue(window, coverage, now, o.SettleDays)
            && !TransferSchedule.Covers(windows, window.Month, kid, now, o, await kingdoms.SelectedAsync(o, ct))
        )
        {
            var rules = new FeedLoadRules(
                ApiCallSource.TransfersPage,
                settings.Current(TransferSettings.PageLoad),
                settings.Current(TransferSettings.PageLoadMaxPerDay),
                settings.Current(TransferSettings.PageLoadMaxPerVisitor)
            );
            // A read counts from when it started, as the job's do.
            var save = Save(store, privacy, window.Month, kid, time.GetUtcNow().UtcDateTime);
            load = await loader.LoadAsync(new KingdomTransfersResource(kid, window.Month), rules, save, wait, ct);
            if (load.State is FeedLoadState.Loaded or FeedLoadState.Failed)
                coverage = await store.CoverageAsync(window.Month, kid, ct);
        }

        var moves = await privacy.FilterAsync(await store.MovesOfAsync(window.Month, kid, ct), m => TransferRows.Ref(m), PrivacySurface.Feed, ct);
        IReadOnlyList<TransferMoveVm> arrivals = [.. moves.Where(m => m.ToKid == kid).Select(m => Vm(m, m.FromKid))];
        IReadOnlyList<TransferMoveVm> departures = [.. moves.Where(m => m.FromKid == kid).Select(m => Vm(m, m.ToKid))];
        return new KingdomTransfersVm(
            kid,
            window,
            Started(windows, now),
            arrivals,
            departures,
            arrivals.Count - departures.Count,
            arrivals.Sum(m => m.Power ?? 0) - departures.Sum(m => m.Power ?? 0),
            coverage.ReadUtc,
            IsFinal(window, coverage, o.SettleDays),
            coverage.Outcome,
            load,
            o.SettleDays
        );
    }

    /// <summary>The newest month that has started; null when there is none.</summary>
    public async Task<string?> NewestMonthAsync(CancellationToken ct) =>
        Pick(await store.WindowsAsync(ct), null, time.GetUtcNow().UtcDateTime)?.Month;

    /// <summary>Stored data only. Null when the feed is off or there is no such month or group.</summary>
    public async Task<TransferRankingVm?> RankingAsync(string? month, int? group, CancellationToken ct)
    {
        var o = TransferOptions.From(settings);
        if (!o.Enabled)
            return null;
        var windows = await store.WindowsAsync(ct);
        var now = time.GetUtcNow().UtcDateTime;
        if (Pick(windows, month, now) is not { } window || group is not null && !window.Groups.Any(g => g.Group == group))
            return null;

        // Totals carry no names, so the facade cannot filter the rows; a save that raced a removal must not be counted either.
        var removed = (await privacy.OptedOutGovernorIdsAsync(ct))
            .Select(id => long.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : (long?)null)
            .OfType<long>()
            .ToList();
        var rows = await store.RankingAsync(window.Month, group, removed, ct);
        var shown = window.Groups.Where(g => group is null || g.Group == group).ToList();
        var read = shown.Where(g => g.ReadUtc is not null).Select(g => g.ReadUtc!.Value).ToList();
        return new TransferRankingVm(
            window,
            Started(windows, now),
            group,
            rows,
            shown.Min(g => g.ReadUtc),
            read.Count,
            shown.Count,
            read.Count > 0 && read.All(at => TransferSchedule.IsFinal(window, at, o.SettleDays)),
            o.SettleDays
        );
    }

    private static List<TransferWindow> Started(IReadOnlyList<TransferWindow> windows, DateTime now) =>
        [.. windows.Where(w => TransferSchedule.HasStarted(w, now))]; // newest first, as given

    private static TransferWindow? Pick(IReadOnlyList<TransferWindow> windows, string? month, DateTime now) =>
        Started(windows, now).FirstOrDefault(w => month is null || w.Month == month);

    /// <summary>A final answer, or "not recorded" said when the transfer had settled: never asked again.</summary>
    private static bool IsFinal(TransferWindow window, TransferCoverage c, int settleDays) =>
        c.ReadUtc is { } read && TransferSchedule.IsFinal(window, read, settleDays)
        || c.Outcome == TransferLoadOutcome.NotFound && c.TriedUtc is { } tried && TransferSchedule.IsFinal(window, tried, settleDays);

    private bool IsDue(TransferWindow window, TransferCoverage c, DateTime now, int settleDays)
    {
        if (IsFinal(window, c, settleDays))
            return false;
        if (c.TriedUtc is not { } tried)
            return true;
        var wait = c.Outcome == TransferLoadOutcome.Failed ? TransferSettings.PageRetryMinutes : TransferSettings.PageReloadMinutes;
        return now - tried >= TimeSpan.FromMinutes(settings.Current(wait));
    }

    /// <summary>
    /// What becomes of a load's answer. It runs after the request may be gone, so it is static and holds singletons only. A refusal
    /// that is soon over spent no request and stores nothing: the next view asks again. True when the answer was stored, as moves or
    /// as "not recorded".
    /// </summary>
    private static Func<MightPulseResult<object>, CancellationToken, Task<bool>> Save(
        TransferStore store,
        IPlayerPrivacy privacy,
        string month,
        int kid,
        DateTime started
    ) =>
        async (result, ct) =>
        {
            if (ResilientMightPulseClient.CanRetrySoon(result))
                return false;
            // A list that is missing although players moved is no answer: saving it would delete the stored moves.
            if (result is { Status: MightPulseStatus.Ok, Value: KingdomTransfersDto answer } && !Lacks(answer))
            {
                var moves = await privacy.FilterAsync(
                    TransferRows.From((answer.In ?? []).Concat(answer.Out ?? [])),
                    m => TransferRows.Ref(m),
                    PrivacySurface.Feed,
                    ct
                );
                await store.SaveKingdomAsync(month, kid, moves, TransferRows.Utc(answer.UpdatedAt), started, ct);
                return true;
            }

            var outcome = result.Status == MightPulseStatus.NotFound ? TransferLoadOutcome.NotFound : TransferLoadOutcome.Failed;
            await store.SaveLoadResultAsync(month, kid, outcome, started, ct);
            return outcome == TransferLoadOutcome.NotFound;
        };

    private static bool Lacks(KingdomTransfersDto answer) =>
        answer.In is null && answer.Totals?.In != 0 || answer.Out is null && answer.Totals?.Out != 0;

    private static TransferMoveVm Vm(TransferMove m, int other) =>
        new(m.GovernorId.ToString(CultureInfo.InvariantCulture), m.Name, m.Tag, m.Power, m.TownCenter, other, m.SeenUtc);
}

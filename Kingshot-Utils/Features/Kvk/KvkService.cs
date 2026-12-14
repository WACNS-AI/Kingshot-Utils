using System.Data.Common;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.Paging;
using Kingshot_Utils.Settings;
using Microsoft.Extensions.Logging;

namespace Kingshot_Utils.Features.Kvk;

/// <summary>
/// The KvK matchup, prep-day scores and head-to-head snapshot. The matchup comes first, then the scores and both kingdoms together; the resilient
/// client caches, so repeated page views cost little. Task 14 (home) reuses <see cref="GetAsync"/>.
/// </summary>
public sealed class KvkService(
    IMightPulseClient client,
    KvkMatchupIndex? index = null,
    ILogger<KvkService>? log = null,
    Kingshot_Utils.Settings.ISettings? catalog = null,
    IKvkDayThemes? themes = null,
    TimeProvider? time = null
)
{
    /// <summary>
    /// The matchup for <paramref name="kid"/>. Unpublished scores (NotFound) are not an error: ScoresAvailable is false.
    /// A failing matchup call (Forbidden, NotFound, ...) is returned as the page status. A bye makes no further calls.
    /// </summary>
    public async Task<PageResult<KvkVm>> GetAsync(int kid, CancellationToken ct)
    {
        var matchup = await client.GetKvkAsync(kid, ct: ct);
        if (matchup.Status != MightPulseStatus.Ok || matchup.Value is null)
        {
            return PageResult.From(matchup, _ => (KvkVm?)null);
        }

        var m = matchup.Value;
        int? opponentKid = m.Bye == true || m.Opponent?.Kid is not > 0 ? null : (int)m.Opponent.Kid.Value;
        if (opponentKid is null)
        {
            return PageResult.From(
                matchup,
                _ => new KvkVm
                {
                    Kid = kid,
                    Name = m.Kingdom?.Name,
                    Season = m.Season,
                    Stage = m.Stage,
                    Bye = m.Bye == true,
                    PreviousSeason = m.PreviousSeason,
                    ScoresStatus = MightPulseStatus.NotFound,
                }
            );
        }

        // The three follow-up calls do not depend on each other, so they are started together and awaited together. They still
        // share the page's one wait budget. WhenAll waits for all three before it rethrows, so a failure in one is never left
        // unobserved and none of the others is abandoned half-way.
        var scoresCall = client.GetKvkScoresAsync(kid, ct: ct);
        var homeCall = client.GetKingdomAsync(kid, ct: ct);
        var oppCall = client.GetKingdomAsync(opponentKid.Value, ct: ct);
        await Task.WhenAll(scoresCall, homeCall, oppCall).ConfigureAwait(false);
        var scores = await scoresCall.ConfigureAwait(false);
        var home = await homeCall.ConfigureAwait(false);
        var opp = await oppCall.ConfigureAwait(false);
        var scoresOk = scores.Status == MightPulseStatus.Ok && scores.Value is not null;
        var s = scoresOk ? scores.Value : null;
        var homeStats = home.Status == MightPulseStatus.Ok ? home.Value?.Kingdom : null;
        var oppStats = opp.Status == MightPulseStatus.Ok ? opp.Value?.Kingdom : null;

        // A resource the lane is still fetching is said so on the page; a failed one just leaves its part out.
        var scoresFetching = SecondaryFetching.From(scores);

        var now = (time ?? TimeProvider.System).GetUtcNow();
        // A saved or cached copy keeps the day statuses of its last read, so settle them against the clock before anything reads them.
        var days = KvkDaySettler.Settle(new KvkVm { Days = PrepDays.Build(s?.Days, themes is null ? null : themes.ThemeKey) }, now).Days;
        var vm = new KvkVm
        {
            Kid = kid,
            Name = m.Kingdom?.Name ?? homeStats?.Name,
            OpponentKid = opponentKid,
            OpponentName = m.Opponent?.Name ?? oppStats?.Name,
            Season = m.Season,
            Stage = m.Stage,
            Bye = false,
            PreviousSeason = m.PreviousSeason,
            ScoresAvailable = scoresOk,
            ScoresStatus = scores.Status,
            HomeScore = s?.Score ?? Total(days.Select(d => d.HomeScore)),
            OpponentScore = s?.OpponentScore ?? Total(days.Select(d => d.OpponentScore)),
            UpdatedAt = s?.UpdatedAt,
            Days = days,
            HeadToHead = HeadToHead.Build(homeStats, oppStats, catalog.ValueOf(KvkSettings.HeadToHeadMetrics)),
            ScoresFetching = scoresFetching,
            HeadToHeadFetching = scoresFetching is null ? SecondaryFetching.From(home) ?? SecondaryFetching.From(opp) : null,
        };

        // The verdict line reads only what is already in the model (the stored scores' copy and the day names), so it costs no call.
        vm = vm with { Verdict = KvkVerdictBuilder.Build(vm, now, d => themes?.ThemeKey(d), VerdictSettings()) };

        // Freshness of the page is that of the scores when we have them: they are what changes during a KvK day.
        return new PageResult<KvkVm>(
            MightPulseStatus.Ok,
            vm,
            matchup.IsStale || (scoresOk && scores.IsStale),
            scoresOk ? scores.AgeSeconds ?? matchup.AgeSeconds : matchup.AgeSeconds,
            scores.Status == MightPulseStatus.Pending ? scores.RetryAfter : matchup.RetryAfter,
            scoresOk ? scores.ResourceKey : matchup.ResourceKey,
            scoresOk ? scores.DataTime : matchup.DataTime,
            // The oldest saved copy among what the page shows decides the saved line.
            SavedCopyPolicy.OldestCode(
                (matchup.ErrorCode, matchup.AgeSeconds),
                (scoresOk ? scores.ErrorCode : null, scores.AgeSeconds),
                (home.Status == MightPulseStatus.Ok ? home.ErrorCode : null, home.AgeSeconds),
                (opp.Status == MightPulseStatus.Ok ? opp.ErrorCode : null, opp.AgeSeconds)
            )
        );
    }

    /// <summary>
    /// One page of the season's matchups, bounded in SQL. A successful call syncs the table when its data time changes,
    /// then pages it; <paramref name="filterKid"/> keeps the pairings where that kingdom is either side. A failing call
    /// keeps its status and shows no rows.
    /// </summary>
    public async Task<KvkMatchupsPageResult> GetMatchupsPageAsync(PageRequest request, int? filterKid, CancellationToken ct)
    {
        var matchupIndex = RequireIndex();
        var result = await client.GetKvkMatchupsAsync(ct: ct);
        var season = PageResult.From(result, d => new KvkSeasonVm(d.Season, d.Stage));
        if (result.Status != MightPulseStatus.Ok || result.Value is null)
            return new KvkMatchupsPageResult(season, new Paged<KvkMatchupRowVm>([], 1, request.Size, 0));

        await matchupIndex.SyncAsync(result.Value, result.DataTime ?? DateTimeOffset.UtcNow, ct);
        var rows = await matchupIndex.PageAsync(request, filterKid, ct);
        return new KvkMatchupsPageResult(season, rows);
    }

    /// <summary>
    /// The "Live now" list on the KvK entry page: stored pairings only, so the page spends no API call. Empty when there are none
    /// or the table cannot be read (logged as a warning).
    /// </summary>
    public async Task<IReadOnlyList<KvkMatchupRowVm>> LiveNowAsync(int limit, CancellationToken ct)
    {
        if (limit <= 0)
            return [];
        try
        {
            return await RequireIndex().LiveAsync(limit, ct);
        }
        catch (DbException ex)
        {
            log?.LogWarning(ex, "KvK live pairings could not be read from the matchup table");
            return [];
        }
    }

    /// <summary>
    /// What the empty state may say about the kingdom's season. Reads the table only, never the API, so the empty state
    /// spends no call. Null when the table is empty or cannot be read (a database failure is logged as a warning).
    /// </summary>
    public async Task<KvkEmptyFacts?> EmptyFactsAsync(int kid, CancellationToken ct)
    {
        var matchupIndex = RequireIndex();
        try
        {
            var facts = await matchupIndex.FactsAsync(ct);
            if (facts is null)
                return null;

            var inDraw = await matchupIndex.FindAsync(kid, ct) is not null;
            return new KvkEmptyFacts(facts.Season, facts.Stage, facts.Pairings, inDraw);
        }
        catch (DbException ex)
        {
            log?.LogWarning(ex, "KvK season facts could not be read from the matchup table");
            return null;
        }
    }

    private KvkVerdictSettings VerdictSettings() =>
        new(
            catalog.ValueOf(KvkSettings.VerdictShowTheme),
            catalog.ValueOf(KvkSettings.VerdictShowPace),
            catalog.ValueOf(KvkSettings.VerdictStaleMinutes),
            catalog.ValueOf(Kingshot_Utils.Features.Insights.InsightSettings.KvkMinElapsedPercent)
        );

    private KvkMatchupIndex RequireIndex() =>
        index ?? throw new InvalidOperationException("KvkService needs the matchup index to read the season matchups.");

    private static long? Total(IEnumerable<long?> values)
    {
        var list = values.Where(v => v is not null).ToList();
        return list.Count == 0 ? null : list.Sum(v => v!.Value);
    }
}

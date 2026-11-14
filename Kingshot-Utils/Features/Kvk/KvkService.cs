using Kingshot_Utils.MightPulse;

namespace Kingshot_Utils.Features.Kvk;

/// <summary>
/// The KvK matchup, prep-day scores and head-to-head snapshot. The calls run one after another; the resilient
/// client caches, so repeated page views cost little. Task 14 (home) reuses <see cref="GetAsync"/>.
/// </summary>
public sealed class KvkService(IMightPulseClient client)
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

        var scores = await client.GetKvkScoresAsync(kid, ct: ct);
        var scoresOk = scores.Status == MightPulseStatus.Ok && scores.Value is not null;
        var s = scoresOk ? scores.Value : null;

        var home = await client.GetKingdomAsync(kid, ct: ct);
        var opp = await client.GetKingdomAsync(opponentKid.Value, ct: ct);
        var homeStats = home.Status == MightPulseStatus.Ok ? home.Value?.Kingdom : null;
        var oppStats = opp.Status == MightPulseStatus.Ok ? opp.Value?.Kingdom : null;

        var days = PrepDays.Build(s?.Days);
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
            HeadToHead = HeadToHead.Build(homeStats, oppStats),
        };

        // Freshness of the page is that of the scores when we have them: they are what changes during a KvK day.
        return new PageResult<KvkVm>(
            MightPulseStatus.Ok,
            vm,
            matchup.IsStale || (scoresOk && scores.IsStale),
            scoresOk ? scores.AgeSeconds ?? matchup.AgeSeconds : matchup.AgeSeconds,
            scores.Status == MightPulseStatus.Pending ? scores.RetryAfter : matchup.RetryAfter,
            scoresOk ? scores.ResourceKey : matchup.ResourceKey,
            scoresOk ? scores.DataTime : matchup.DataTime
        );
    }

    /// <summary>All matchups of the current season, sorted by kingdom. Use <see cref="KvkMatchupsVm.Slice"/> to page and filter.</summary>
    public async Task<PageResult<KvkMatchupsVm>> GetMatchupsAsync(CancellationToken ct)
    {
        var result = await client.GetKvkMatchupsAsync(ct: ct);
        return PageResult.From(
            result,
            dto => new KvkMatchupsVm(
                dto.Season,
                dto.Stage,
                (dto.Matchups ?? [])
                    .Where(x => x.Kingdom is > 0)
                    .OrderBy(x => x.Kingdom)
                    .Select(x => new KvkMatchupRowVm(
                        (int)x.Kingdom!.Value,
                        x.KingdomName,
                        x.Opponent is > 0 ? (int)x.Opponent.Value : null,
                        x.OpponentName
                    ))
                    .ToList()
            )
        );
    }

    private static long? Total(IEnumerable<long?> values)
    {
        var list = values.Where(v => v is not null).ToList();
        return list.Count == 0 ? null : list.Sum(v => v!.Value);
    }
}

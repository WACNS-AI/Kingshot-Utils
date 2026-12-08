using Kingshot_Utils.Features.Alliances;
using Kingshot_Utils.Features.History;
using Kingshot_Utils.Features.Sensitive;
using Kingshot_Utils.MightPulse.Dtos;

namespace Kingshot_Utils.Features.Kvk.Dossier;

/// <summary>The dossier's numbers (spec S5 4.3 and 6.4): pure, no clock, no settings, no I/O, so each rule is tested on its own.</summary>
public static class KvkDossierMath
{
    /// <summary>
    /// One series' change over at most <paramref name="windowDays"/>: the last stored value against the first stored value inside the window.
    /// Returns the percent and the real gap in days; null without two usable points or a positive base.
    /// </summary>
    public static (double Pct, int Days)? Change(IReadOnlyList<Point> points, int windowDays)
    {
        var usable = points.Where(p => p.Value is not null).OrderBy(p => p.Day).ToList();
        if (usable.Count < 2)
            return null;
        var last = usable[^1];
        var from = last.Day.AddDays(-Math.Max(1, windowDays));
        var first = usable.First(p => p.Day >= from);
        var days = last.Day.DayNumber - first.Day.DayNumber;
        if (days < 1 || first.Value is not > 0)
            return null;
        return ((last.Value!.Value - first.Value.Value) * 100.0 / first.Value.Value, days);
    }

    /// <summary>
    /// Growth of both kingdoms over the same interval, so the two percentages compare like with like: the interval ends on the last day both
    /// series have a value and starts on the earliest shared day no more than <paramref name="windowDays"/> before it. Fewer than
    /// <paramref name="minDays"/> shared days in that interval (or no shared interval at all) makes the call Unknown ("Not enough history yet").
    /// A gap within <paramref name="similarPoints"/> percentage points reads as a similar pace.
    /// </summary>
    public static DossierGrowthVm Growth(IReadOnlyList<Point> us, IReadOnlyList<Point> them, int windowDays, double similarPoints, int minDays)
    {
        static Dictionary<DateOnly, long> Values(IReadOnlyList<Point> s) =>
            s.Where(p => p.Value is not null).GroupBy(p => p.Day).ToDictionary(g => g.Key, g => g.Last().Value!.Value);
        var u = Values(us);
        var t = Values(them);
        var shared = u.Keys.Where(t.ContainsKey).Order().ToList();
        var asOf = u.Keys.Concat(t.Keys).Select(d => (DateOnly?)d).DefaultIfEmpty(null).Max();
        if (shared.Count == 0)
            return new DossierGrowthVm(null, null, 0, GrowthCall.Unknown, 0, us, them, asOf);

        var end = shared[^1];
        var window = shared.Where(d => d >= end.AddDays(-Math.Max(1, windowDays))).ToList();
        var start = window[0];
        var days = end.DayNumber - start.DayNumber;
        static double? Pct(long from, long to) => from > 0 ? (to - from) * 100.0 / from : null;
        var ours = days >= 1 ? Pct(u[start], u[end]) : null;
        var theirs = days >= 1 ? Pct(t[start], t[end]) : null;

        var call = GrowthCall.Unknown;
        if (window.Count >= minDays && ours is { } o && theirs is { } th)
        {
            var gap = th - o;
            call =
                Math.Abs(gap) <= similarPoints ? GrowthCall.Similar
                : gap > 0 ? GrowthCall.TheyFaster
                : GrowthCall.WeFaster;
        }

        return new DossierGrowthVm(ours, theirs, days, call, window.Count, us, them, asOf);
    }

    /// <summary>The top <paramref name="shown"/> rows of the alliance power board, with each one's share of the kingdom's power and its kills rank.</summary>
    public static IReadOnlyList<DossierAllianceVm> Alliances(
        IReadOnlyList<RankRowDto>? powerBoard,
        IReadOnlyList<RankRowDto>? killsBoard,
        long? kingdomPower,
        int shown,
        Func<string, double?>? growthOf = null
    )
    {
        var kills = (killsBoard ?? [])
            .Where(r => r.Aid is not null)
            .GroupBy(r => r.Aid!.Value)
            .ToDictionary(g => g.Key, g => g.Min(r => r.Rank));
        return (powerBoard ?? [])
            .Where(r => !string.IsNullOrWhiteSpace(r.Abbr))
            .OrderBy(r => r.Rank)
            .Take(Math.Max(0, shown))
            .Select(r => new DossierAllianceVm(
                r.Rank,
                r.Aid,
                r.Abbr!,
                r.Name,
                r.Score,
                r.MemberCount,
                kingdomPower is > 0 ? r.Score / (double)kingdomPower.Value : null,
                growthOf?.Invoke(r.Abbr!),
                r.Aid is { } aid && kills.TryGetValue(aid, out var k) ? k : null
            ))
            .ToList();
    }

    /// <summary>Top-N shares of the kingdom's power, one per cut-off. Empty without a positive total or any score.</summary>
    public static IReadOnlyList<DossierShare> Concentration(long? kingdomPower, IReadOnlyList<long> scores, IReadOnlyList<int> tops)
    {
        if (kingdomPower is not > 0 || scores.Count == 0)
            return [];
        var sorted = scores.OrderByDescending(s => s).ToList();
        return tops.Where(t => t > 0)
            .Select(t => new DossierShare(t, Math.Min(1, sorted.Take(t).Sum() / (double)kingdomPower.Value)))
            .ToList();
    }

    /// <summary>The share of the kingdom's power held by its <paramref name="top"/> strongest alliances; null without a positive total or rows.</summary>
    public static double? Spread(long? kingdomPower, IReadOnlyList<long> alliancePowers, int top)
    {
        if (kingdomPower is not > 0 || alliancePowers.Count == 0)
            return null;
        return Math.Min(1, alliancePowers.OrderByDescending(p => p).Take(Math.Max(1, top)).Sum() / (double)kingdomPower.Value);
    }

    /// <summary>
    /// Town-centre divisions from the bounds (<c>alliance.tc_bucket_bounds</c>), highest division first, and the <paramref name="levelsShown"/>
    /// commonest levels (ties: the higher level first). Players with no level are not counted.
    /// </summary>
    public static (IReadOnlyList<DossierDivision> Divisions, IReadOnlyList<DossierLevelCount> Levels, int Counted) TownCenters(
        IEnumerable<int?> levels,
        IReadOnlyList<int> bounds,
        int levelsShown
    )
    {
        var known = levels.Where(l => l is > 0).Select(l => l!.Value).ToList();
        var labels = AllianceCompare.TcBucketLabels(bounds);
        var counts = new int[labels.Count];
        foreach (var level in known)
            counts[AllianceCompare.BucketIndex(level, bounds)]++;
        var divisions = labels.Select((label, i) => new DossierDivision(label, counts[i])).Reverse().ToList();
        var top = known
            .GroupBy(l => l)
            .Select(g => new DossierLevelCount(g.Key, g.Count()))
            .OrderByDescending(c => c.Count)
            .ThenByDescending(c => c.Level)
            .Take(Math.Max(0, levelsShown))
            .ToList();
        return (known.Count == 0 ? [] : divisions, top, known.Count);
    }

    /// <summary>
    /// The shield chip of a row (spec S5 4.3.1): no stored copy reads Unknown; a copy older than the shield limit reads "may have" or "as of".
    /// </summary>
    public static ShieldChip ChipOf(ShieldState? state, DateTimeOffset now)
    {
        if (state is null || state.DataAsOfUtc is null)
            return ShieldChip.Unknown;
        var fresh = state.IsFresh(now);
        return state.Kind switch
        {
            ShieldKind.Shield => fresh ? ShieldChip.Active : ShieldChip.Maybe,
            ShieldKind.Burn => ShieldChip.Burning,
            _ => fresh ? ShieldChip.None : ShieldChip.NoneOld,
        };
    }
}

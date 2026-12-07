using Kingshot_Utils.Crawler;
using Kingshot_Utils.Features.Kingdoms;
using Kingshot_Utils.Features.History;
using Kingshot_Utils.Settings;
using Microsoft.Extensions.Caching.Memory;

namespace Kingshot_Utils.Features.Insights;

/// <summary>
/// Composes <see cref="InsightMath"/> over stored series into the insights of spec S2 §5 and §6.2. Reads stored snapshots, baselines
/// and the stored board only; makes no MightPulse call. Results are cached per entity and UTC day for <c>insights.cache_minutes</c>.
/// </summary>
public sealed class InsightEngine(
    InsightSeriesLoader loader,
    ISettings settings,
    ISiteSettingsService siteSettings,
    TimeProvider time,
    IMemoryCache cache
) : IInsightEngine
{
    public const string Power = "power";
    public const string Kills = "kills";
    public const string TcLevel = "tc_level";

    private DateOnly Today => DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);

    private static IReadOnlyDictionary<string, object?> Args(params (string Key, object? Value)[] args) =>
        args.ToDictionary(a => a.Key, a => a.Value);

    private static double R1(double v) => Math.Round(v, 1);

    // ---- cache -------------------------------------------------------------------------------------------------------

    private async Task<T> CachedAsync<T>(InsightOptions o, string key, Func<Task<T>> build)
    {
        if (o.CacheMinutes <= 0)
            return await build();
        var full = $"insight|{key}|{Today:yyyy-MM-dd}";
        if (cache.TryGetValue(full, out T? hit) && hit is not null)
            return hit;
        var value = await build();
        cache.Set(full, value, TimeSpan.FromMinutes(o.CacheMinutes));
        return value;
    }

    private static int Lookback(InsightOptions o, int tolerance) => Math.Max(Math.Max(o.TrendWindowDays * 2, 30), o.ProjectionWindowDays) + tolerance + 1;

    private static TrendThresholds Thresholds(InsightOptions o, EntityKind kind) =>
        kind switch
        {
            EntityKind.Player => new((double)o.TrendPlayerSurge, (double)o.TrendPlayerGrow, (double)o.TrendPlayerDrop),
            EntityKind.Alliance => new((double)o.TrendAllianceSurge, (double)o.TrendAllianceGrow, (double)o.TrendAllianceDrop),
            _ => new((double)o.TrendKingdomSurge, (double)o.TrendKingdomGrow, (double)o.TrendKingdomDrop),
        };

    private static AnomalyRules Rules(InsightOptions o) =>
        new((double)o.AnomalyDropPercent, (double)o.AnomalyJumpPercent, o.AnomalyMinPower, o.AnomalyMinPowerJump, (double)o.AnomalyMinZ, o.AnomalyMaxGapDays);

    private static DataCoverage Coverage(IReadOnlyList<Point> series, DateOnly today)
    {
        var usable = series.Where(p => p.Value is not null).ToList();
        if (usable.Count == 0)
            return new DataCoverage(null, null, 0, null);
        var last = usable.Max(p => p.Day);
        return new DataCoverage(usable.Min(p => p.Day), last, usable.Count, today.DayNumber - last.DayNumber);
    }

    // ---- one series --------------------------------------------------------------------------------------------------

    private sealed record Built(SeriesInsight Series, GrowthResult? TrendGrowth, double? Prior, bool Enough, KingdomRelative? RelTrend);

    private async Task<Built> BuildSeriesAsync(
        string metric,
        IReadOnlyList<Point> pts,
        DateOnly today,
        InsightOptions o,
        int tol,
        EntityKind kind,
        int? kid,
        bool withTrend,
        CancellationToken ct
    )
    {
        var latest = InsightMath.Latest(pts, today, tol)?.Value;
        var enough = InsightMath.HasEnoughHistory(pts, o.MinPoints, o.MinSpanDays);
        var w = o.TrendWindowDays;
        var growth = InsightMath.Growth(pts, today, w, tol);
        if (growth is null && w > 7)
        {
            w = 7; // falls back to 7 days when only a week exists
            growth = InsightMath.Growth(pts, today, w, tol);
        }

        var prior = InsightMath.Growth(pts, today.AddDays(-w), w, tol)?.GrowthPctWeek;
        var trend = withTrend ? InsightMath.Trend(growth?.GrowthPctWeek, prior, Thresholds(o, kind), enough) : TrendLabel.Unknown;

        KingdomRelative? rel7 = null,
            rel30 = null,
            relTrend = null;
        if (withTrend && kid is { } k)
        {
            rel7 = await RelativeAsync(pts, today, 7, tol, o, kind, k, metric, ct);
            rel30 = await RelativeAsync(pts, today, 30, tol, o, kind, k, metric, ct);
            relTrend = w == 7 ? rel7 : w == 30 ? rel30 : await RelativeAsync(pts, today, w, tol, o, kind, k, metric, ct);
        }

        var spark = pts.Where(p => p.Day >= today.AddDays(-30)).OrderBy(p => p.Day).ToList();
        var series = new SeriesInsight(
            metric,
            latest,
            HistoryMath.Change(pts, today, 7, tol),
            HistoryMath.Change(pts, today, 30, tol),
            withTrend ? growth?.GrowthPctWeek : null,
            trend,
            spark,
            rel7,
            rel30
        );
        return new Built(series, growth, prior, enough, relTrend);
    }

    private async Task<KingdomRelative?> RelativeAsync(
        IReadOnlyList<Point> pts,
        DateOnly today,
        int window,
        int tol,
        InsightOptions o,
        EntityKind kind,
        int kid,
        string metric,
        CancellationToken ct
    )
    {
        if (InsightMath.Growth(pts, today, window, tol)?.GrowthPctWeek is not { } g)
            return null;
        var row = await loader.BaselineAsync(kid, kind, metric, window, today.AddDays(-o.PercentileMaxAgeDays), ct);
        if (row is not { MedianGrowthPct: { } median } || (row.GrowthSampleCount ?? 0) < o.MedianMinSamples)
            return null;
        return InsightMath.Relative(window, g, median, (double)o.RelativeMarginPoints);
    }

    private static Verdict TrendVerdict(string id, Built b, string metric, EntityKind kind, int windowDays, int storedDays, int priority)
    {
        var s = b.Series;
        var label = s.Trend;
        var args = new Dictionary<string, object?>
        {
            ["pct"] = s.GrowthPctWeek is { } g ? R1(g) : null,
            ["prior"] = b.Prior is { } p ? R1(p) : null,
            ["days"] = label == TrendLabel.Unknown ? storedDays : windowDays,
            ["kind"] = kind.ToString().ToLowerInvariant(),
        };
        if (b.RelTrend is { } rel)
        {
            args["rel"] = rel.Label.ToString().ToLowerInvariant();
            args["relPts"] = R1(rel.RelPoints);
        }

        var severity = label switch
        {
            TrendLabel.Surging or TrendLabel.Growing => VerdictSeverity.Good,
            TrendLabel.Stalling => VerdictSeverity.Warn,
            TrendLabel.Dropping => VerdictSeverity.Bad,
            _ => VerdictSeverity.Neutral,
        };
        return VerdictFactory.Create(id, severity, "Insight.Trend." + label, args, priority, metric);
    }

    private static int StoredDays(IReadOnlyList<Point> pts)
    {
        var usable = pts.Where(p => p.Value is not null).ToList();
        return usable.Count == 0 ? 0 : usable.Max(p => p.Day).DayNumber - usable.Min(p => p.Day).DayNumber + 1;
    }

    // ---- player ------------------------------------------------------------------------------------------------------

    public async Task<PlayerInsight> PlayerAsync(PlayerInsightRequest r, CancellationToken ct)
    {
        var o = InsightOptions.From(settings);
        if (!o.Enabled)
            return PlayerInsight.Empty(InsightStatus.NoData);
        if (await loader.ResolveUidAsync(r, ct) is not { } uid)
            return PlayerInsight.Empty(InsightStatus.NoData);
        // A cache hit must not outlive an opt-out: the (cached, cheap) privacy check runs on every call.
        var governor = r.GovernorId ?? (cache.TryGetValue($"insight|gid|{uid}", out long g) ? g : (long?)null);
        if (await loader.IsHiddenAsync(uid, governor, ct))
            return PlayerInsight.Empty(InsightStatus.Removed);
        return await CachedAsync(o, $"player|{uid}", () => BuildPlayerAsync(uid, r, o, ct));
    }

    private async Task<PlayerInsight> BuildPlayerAsync(long uid, PlayerInsightRequest r, InsightOptions o, CancellationToken ct)
    {
        var today = Today;
        var tol = (await siteSettings.GetAsync(ct)).HistoryBaselineToleranceDays;
        var days = await loader.PlayerAsync(uid, today.AddDays(-Lookback(o, tol)), ct);
        var governor = r.GovernorId ?? days.LastOrDefault(d => d.GovernorId is not null)?.GovernorId;
        if (governor is { } gid)
            cache.Set($"insight|gid|{uid}", gid, TimeSpan.FromHours(24));
        if (await loader.IsHiddenAsync(uid, governor, ct))
            return PlayerInsight.Empty(InsightStatus.Removed);
        if (days.Count == 0)
            return PlayerInsight.Empty(InsightStatus.NoData);

        var power = days.Select(d => new Point(d.Day, d.Power)).ToList();
        var kills = days.Select(d => new Point(d.Day, d.Kills)).ToList();
        var tc = days.Select(d => new Point(d.Day, (long?)d.TcLevel)).ToList();
        var last = days[^1];
        var kid = last.Kid ?? r.Kid;

        // A level is a step, not a rate: the town centre series keeps its latest value, changes and sparkline but gets no trend.
        var bp = await BuildSeriesAsync(Power, power, today, o, tol, EntityKind.Player, kid, true, ct);
        var bk = await BuildSeriesAsync(Kills, kills, today, o, tol, EntityKind.Player, kid, true, ct);
        var bt = await BuildSeriesAsync(TcLevel, tc, today, o, tol, EntityKind.Player, kid, false, ct);
        var candidates = new List<Verdict>();
        var coverage = Coverage(power, today);
        var ownPower = bp.Series.Latest;

        // Anomaly or move (90).
        var anomaly = FindPlayerAnomaly(days, today, o);
        if (anomaly is not null)
            candidates.Add(AnomalyVerdict(anomaly));

        // Trend (80).
        candidates.Add(TrendVerdict("trend", bp, Power, EntityKind.Player, o.TrendWindowDays, StoredDays(power), 80));

        // Percentile (70) and neighbours (30).
        PercentileInsight? percentile = null;
        var neighbours = new List<Neighbour>();
        var sample = Array.Empty<SamplePlayer>() as IReadOnlyList<SamplePlayer>;
        if (kid is { } k && ownPower is { } mine)
        {
            percentile = await PercentileAsync(k, mine, uid, today, o, ct);
            if (percentile is { Basis: PercentileBasis.Snapshots } || o.NeighbourCount > 0)
                sample = await loader.KingdomSampleAsync(k, today.AddDays(-o.PercentileSampleDays), ct);
            if (percentile is { Basis: PercentileBasis.Snapshots } && o.NeighbourCount > 0)
                neighbours.AddRange(NeighboursOf(sample, uid, mine, o.NeighbourCount));
        }

        if (percentile is { } pc && (pc.Pct is not null || pc.OutsideTop100))
            candidates.Add(PercentileVerdict(pc));

        // Alliance rank (60) and projection (50).
        AllianceRankInsight? rank = null;
        ProjectionInsight? projection = null;
        if (last.AllianceAid is { } aid && last.AllianceTag is { Length: > 0 } tag && ownPower is { } own)
        {
            var members = await loader.AllianceMembersAsync(aid, ct);
            var powers = members.Where(m => m.Uid != uid && m.Power is not null).Select(m => m.Power!.Value).ToList();
            var count = members.Count(m => m.Uid != uid) + 1;
            rank = new AllianceRankInsight(1 + powers.Count(p => p > own), count, tag);
            candidates.Add(
                VerdictFactory.Create("alliance-rank", VerdictSeverity.Neutral, "Insight.Rank.Alliance", Args(("rank", rank.Rank), ("count", rank.Count), ("tag", tag)), 60)
            );
            var above = members.Where(m => m.Uid != uid && m.Power > own).OrderBy(m => m.Power).FirstOrDefault();
            projection = await ProjectPlayerAsync(above, power, today, tol, o, ct);
        }

        if (projection is null && kid is not null && ownPower is { } mineNow && sample.Count > 0)
        {
            var above = sample.Where(m => m.Uid != uid && m.Power > mineNow).OrderBy(m => m.Power).FirstOrDefault();
            projection = await ProjectPlayerAsync(above, power, today, tol, o, ct);
        }

        if (projection is not null)
        {
            candidates.Add(
                VerdictFactory.Create(
                    "projection",
                    VerdictSeverity.Neutral,
                    "Insight.Project.Pass",
                    Args(("tag", projection.TargetName ?? projection.TargetTag), ("days", projection.Days), ("date", projection.Date)),
                    50,
                    Power
                )
            );
        }

        if (neighbours.Count >= 2)
        {
            candidates.Add(
                VerdictFactory.Create(
                    "neighbours",
                    VerdictSeverity.Neutral,
                    "Insight.Neighbours",
                    Args(("a", neighbours[0].Name), ("b", neighbours[1].Name)),
                    30
                )
            );
        }

        var status = bp.Enough ? InsightStatus.Ok : InsightStatus.Thin;
        return new PlayerInsight(
            status,
            VerdictFactory.Top(candidates, o.MaxVerdicts),
            [bp.Series, bk.Series, bt.Series],
            percentile,
            rank,
            neighbours,
            projection,
            anomaly,
            coverage
        );
    }

    private async Task<ProjectionInsight?> ProjectPlayerAsync(
        SamplePlayer? target,
        IReadOnlyList<Point> own,
        DateOnly today,
        int tol,
        InsightOptions o,
        CancellationToken ct
    )
    {
        if (target is null)
            return null;
        var series = await loader.PowerOfAsync([target.Uid], today.AddDays(-Lookback(o, tol)), ct);
        if (!series.TryGetValue(target.Uid, out var theirs))
            return null;
        if (InsightMath.DaysToPass(own, theirs, today, o.ProjectionWindowDays, tol, o.ProjectionMaxDays) is not { } d)
            return null;
        return new ProjectionInsight("", target.Name, d, today.AddDays(d));
    }

    private async Task<PercentileInsight?> PercentileAsync(int kid, long value, long uid, DateOnly today, InsightOptions o, CancellationToken ct)
    {
        _ = uid;
        var row = await loader.BaselineAsync(kid, EntityKind.Player, Power, 7, today.AddDays(-o.PercentileMaxAgeDays), ct);
        if (row is { Quantiles.Length: 101, PlayerCount: > 0 } && row.SampleCount / (double)row.PlayerCount >= (double)o.PercentileMinCoverage)
        {
            var pct = InsightMath.PercentileFromQuantiles(row.Quantiles, value);
            return Shape(PercentileBasis.Snapshots, kid, pct, row.SampleCount, row.PlayerCount.Value, false, o);
        }

        // The stored board holds the top 100 only: on it the rank gives a mid-rank percentile, off it there is no number.
        var total = row?.PlayerCount ?? (await loader.KingdomAsync(kid, today.AddDays(-o.PercentileMaxAgeDays), ct)).LastOrDefault(d => d.PlayerCount > 0)?.PlayerCount;
        var board = await loader.BoardAsync(kid, CrawlerJob.PlayerBoard, ct);
        if (board is null || total is not > 0)
            return null;
        var onBoard = board.FirstOrDefault(b => b.Uid == uid);
        return onBoard is null
            ? new PercentileInsight(PercentileBasis.Board, Power, kid, null, null, false, board.Count, total.Value, true)
            : Shape(PercentileBasis.Board, kid, InsightMath.PercentileFromRank(onBoard.Rank, total.Value), board.Count, total.Value, false, o);
    }

    private static PercentileInsight Shape(PercentileBasis basis, int kid, double pct, int sample, long total, bool outside, InsightOptions o)
    {
        pct = Math.Clamp(pct, 0, 100);
        var top = InsightMath.TopPercent(pct);
        return new PercentileInsight(basis, Power, kid, pct, top, top <= o.PercentileTopCutoff, sample, total, outside);
    }

    private static Verdict PercentileVerdict(PercentileInsight p)
    {
        if (p.OutsideTop100)
            return VerdictFactory.Create("percentile", VerdictSeverity.Neutral, "Insight.Pct.Outside", Args(("kid", p.Kid)), 70, p.Metric);
        return p.ShowTop
            ? VerdictFactory.Create("percentile", VerdictSeverity.Neutral, "Insight.Pct.Top", Args(("top", p.Top), ("kid", p.Kid), ("metric", p.Metric)), 70, p.Metric)
            : VerdictFactory.Create("percentile", VerdictSeverity.Neutral, "Insight.Pct.Above", Args(("pct", (int)Math.Floor(p.Pct!.Value)), ("kid", p.Kid)), 70, p.Metric);
    }

    private static IEnumerable<Neighbour> NeighboursOf(IReadOnlyList<SamplePlayer> sample, long uid, long mine, int perSide)
    {
        var others = sample.Where(p => p.Uid != uid && p.Power is not null).ToList();
        // Ranks are counted over everyone visible, the player included, so a neighbour just below has a gap of +1.
        int RankOf(long v) => 1 + sample.Count(p => p.Power > v);
        var myRank = RankOf(mine);
        var above = others.Where(p => p.Power > mine).OrderBy(p => p.Power).Take(perSide);
        var below = others.Where(p => p.Power <= mine).OrderByDescending(p => p.Power).Take(perSide);
        return above.Concat(below).OrderByDescending(p => p.Power).Select(p => new Neighbour(p.Uid, p.Name, p.Power!.Value, RankOf(p.Power.Value) - myRank));
    }

    private static AnomalyInsight? FindPlayerAnomaly(IReadOnlyList<PlayerDay> days, DateOnly today, InsightOptions o)
    {
        var since = today.AddDays(-o.AnomalyShowDays);
        var power = days.Select(d => new Point(d.Day, d.Power)).ToList();
        var candidates = new List<AnomalyInsight>();
        for (var i = 1; i < days.Count; i++)
        {
            // A kingdom change is a move, not an anomaly.
            if (days[i].Day >= since && days[i].Kid is { } now && days[i - 1].Kid is { } before && now != before)
                candidates.Add(new AnomalyInsight(AnomalyKind.None, days[i].Day, 0, AnomalyCause.Transfer, now));
        }

        var moved = candidates.Select(c => c.Day).ToHashSet();
        foreach (var hit in InsightMath.FindAnomalies(power, Rules(o)).Where(h => h.Day >= since && !moved.Contains(h.Day)))
        {
            var cur = days.First(d => d.Day == hit.Day);
            var prev = days.First(d => d.Day == hit.PrevDay);
            var cause = prev.AllianceAid != cur.AllianceAid ? AnomalyCause.AllianceMove : AnomalyCause.Unknown;
            candidates.Add(new AnomalyInsight(hit.Kind, hit.Day, hit.Pct, cause));
        }

        return candidates.OrderByDescending(c => c.Day).FirstOrDefault();
    }

    private static Verdict AnomalyVerdict(AnomalyInsight a) =>
        a.Cause == AnomalyCause.Transfer
            ? VerdictFactory.Create("anomaly", VerdictSeverity.Neutral, "Insight.Anomaly.Transfer", Args(("kid", a.MovedToKid), ("date", a.Day)), 90, Power)
            : VerdictFactory.Create(
                "anomaly",
                a.Kind == AnomalyKind.Drop ? VerdictSeverity.Warn : VerdictSeverity.Neutral,
                a.Kind == AnomalyKind.Drop ? "Insight.Anomaly.Drop" : "Insight.Anomaly.Jump",
                Args(("pct", R1(Math.Abs(a.Pct))), ("date", a.Day)),
                90,
                Power
            );

    // ---- alliance ----------------------------------------------------------------------------------------------------

    public async Task<AllianceInsight> AllianceAsync(int kid, string tag, CancellationToken ct)
    {
        var o = InsightOptions.From(settings);
        if (!o.Enabled)
            return AllianceInsight.Empty(InsightStatus.NoData);
        return await CachedAsync(o, $"alliance|{kid}|{tag.ToUpperInvariant()}", () => BuildAllianceAsync(kid, tag, o, ct));
    }

    private async Task<AllianceInsight> BuildAllianceAsync(int kid, string tag, InsightOptions o, CancellationToken ct)
    {
        var today = Today;
        var site = await siteSettings.GetAsync(ct);
        var tol = site.HistoryBaselineToleranceDays;
        if (await loader.AidOfAsync(kid, tag, ct) is not { } aid)
            return AllianceInsight.Empty(InsightStatus.NoData);
        var from = today.AddDays(-Lookback(o, tol));
        var days = await loader.AllianceAsync(aid, from, ct);
        if (days.Count == 0)
            return AllianceInsight.Empty(InsightStatus.NoData);

        var power = days.Select(d => new Point(d.Day, d.Power)).ToList();
        var b = await BuildSeriesAsync(Power, power, today, o, tol, EntityKind.Alliance, kid, true, ct);
        var candidates = new List<Verdict>();

        // Power swing as members come and go (90).
        AnomalyInsight? anomaly = null;
        for (var i = days.Count - 1; i >= 1 && anomaly is null; i--)
        {
            var (prev, cur) = (days[i - 1], days[i]);
            if (cur.Day < today.AddDays(-o.AnomalyShowDays))
                break;
            if (prev.Power is { } pp && cur.Power is { } cp
                && InsightMath.IsAllianceSwing(pp, cp, prev.MemberCount, cur.MemberCount, (double)o.AnomalyAlliancePercent, cur.Day.DayNumber - prev.Day.DayNumber, o.AnomalyMaxGapDays))
                anomaly = new AnomalyInsight(cp >= pp ? AnomalyKind.Jump : AnomalyKind.Drop, cur.Day, (cp - pp) / (double)pp * 100, AnomalyCause.MembershipChange);
        }

        if (anomaly is not null)
            candidates.Add(VerdictFactory.Create("anomaly", VerdictSeverity.Warn, "Insight.Anomaly.Alliance", Args(("pct", R1(Math.Abs(anomaly.Pct))), ("date", anomaly.Day)), 90, Power));

        candidates.Add(TrendVerdict("growth", b, Power, EntityKind.Alliance, o.TrendWindowDays, StoredDays(power), 80));

        // Share of the kingdom's power (70).
        double? share = null;
        var kingdom = await loader.KingdomAsync(kid, from, ct);
        var kPower = kingdom.LastOrDefault(d => d.Power > 0)?.Power;
        if (b.Series.Latest is { } ap && kPower is > 0)
        {
            share = ap / (double)kPower.Value * 100;
            candidates.Add(VerdictFactory.Create("share", VerdictSeverity.Neutral, "Insight.Share", Args(("pct", R1(share.Value)), ("kid", kid)), 70, Power));
        }

        // Members: active ratio (60), strongest and fastest (50).
        double? ratio = null;
        var memberSeries = await loader.MemberPowerAsync(aid, from, ct);
        var latestMembers = await loader.AllianceMembersAsync(aid, ct);
        var names = latestMembers.ToDictionary(m => m.Uid, m => m.Name);
        var strongest = latestMembers.Where(m => m.Power is not null).OrderByDescending(m => m.Power).FirstOrDefault();
        if (strongest is not null)
            candidates.Add(VerdictFactory.Create("strongest", VerdictSeverity.Neutral, "Insight.Alliance.Strongest", Args(("name", strongest.Name)), 50, Power));
        var fast = memberSeries
            .Select(kv => (Uid: kv.Key, Growth: InsightMath.Growth(kv.Value, today, 7, tol)?.GrowthPctWeek))
            .Where(x => x.Growth is > 0 && names.ContainsKey(x.Uid))
            .OrderByDescending(x => x.Growth)
            .ThenBy(x => x.Uid)
            .FirstOrDefault();
        if (fast.Growth is { } fg)
            candidates.Add(VerdictFactory.Create("fastest", VerdictSeverity.Good, "Insight.Alliance.Fastest", Args(("name", names[fast.Uid]), ("pct", R1(fg))), 49, Power));

        var rosters = await loader.RosterDaysAsync(aid, from, ct);
        if (rosters.Count > 0 && rosters[^1].Day == days[^1].Day)
        {
            var roster = new List<long>();
            foreach (var uid in rosters[^1].Members)
            {
                if (!await loader.IsHiddenAsync(uid, null, ct))
                    roster.Add(uid);
            }

            if (roster.Count > 0)
            {
                var signals = await loader.SignalsOfAsync(roster, from, ct);
                var powers = await loader.PowerOfAsync(roster, from, ct);
                // Only a known answer counts: a member we cannot judge is left out of both numbers.
                var statuses = roster.Select(uid =>
                {
                    var lists = new List<IReadOnlyList<Point>> { powers.GetValueOrDefault(uid) ?? [] };
                    if (signals.TryGetValue(uid, out var s))
                    {
                        lists.Add(s.Kills);
                        lists.Add(s.TcLevel);
                    }

                    return HistoryMath.Quietness(lists, today, site.QuietMembersDays, tol).Status;
                }).Where(s => s != QuietStatus.NotEnoughData).ToList();
                if (statuses.Count > 0)
                {
                    var active = statuses.Count(s => s == QuietStatus.RecentSignals);
                    ratio = active / (double)statuses.Count;
                    candidates.Add(VerdictFactory.Create("active", VerdictSeverity.Neutral, "Insight.Active", Args(("n", active), ("count", statuses.Count), ("days", site.QuietMembersDays)), 60));
                }
            }
        }

        // The next alliance above in the kingdom (50).
        ProjectionInsight? projection = null;
        if (b.Series.Latest is { } mine)
        {
            var above = (await loader.KingdomAlliancesAsync(kid, today.AddDays(-tol - 1), ct)).Where(a => a.Aid != aid && a.Power > mine).OrderBy(a => a.Power).FirstOrDefault();
            if (above is not null)
            {
                var theirs = await loader.AllianceSeriesAsync([above.Aid], from, ct);
                if (theirs.TryGetValue(above.Aid, out var rows)
                    && InsightMath.DaysToPass(power, rows.Select(r => new Point(r.Day, r.Power)).ToList(), today, o.ProjectionWindowDays, tol, o.ProjectionMaxDays) is { } d)
                {
                    projection = new ProjectionInsight(above.Tag, above.Name, d, today.AddDays(d));
                    candidates.Add(VerdictFactory.Create("projection", VerdictSeverity.Neutral, "Insight.Project.Pass", Args(("tag", above.Tag), ("days", d), ("date", projection.Date)), 50, Power));
                }
            }
        }

        return new AllianceInsight(b.Enough ? InsightStatus.Ok : InsightStatus.Thin, VerdictFactory.Top(candidates, o.MaxVerdicts), [b.Series], projection, anomaly, share, ratio, Coverage(power, today));
    }

    // ---- kingdom -----------------------------------------------------------------------------------------------------

    public async Task<KingdomInsight> KingdomAsync(int kid, CancellationToken ct)
    {
        var o = InsightOptions.From(settings);
        if (!o.Enabled)
            return KingdomInsight.Empty(InsightStatus.NoData);
        return await CachedAsync(o, $"kingdom|{kid}", () => BuildKingdomAsync(kid, o, ct));
    }

    private async Task<KingdomInsight> BuildKingdomAsync(int kid, InsightOptions o, CancellationToken ct)
    {
        var today = Today;
        var tol = (await siteSettings.GetAsync(ct)).HistoryBaselineToleranceDays;
        var days = await loader.KingdomAsync(kid, today.AddDays(-Lookback(o, tol)), ct);
        if (days.Count == 0)
            return KingdomInsight.Empty(InsightStatus.NoData);
        var power = days.Select(d => new Point(d.Day, d.Power)).ToList();
        var players = days.Select(d => new Point(d.Day, d.PlayerCount)).ToList();
        var b = await BuildSeriesAsync(Power, power, today, o, tol, EntityKind.Kingdom, kid, true, ct);
        var bp = await BuildSeriesAsync("players", players, today, o, tol, EntityKind.Kingdom, kid, false, ct);
        var candidates = new List<Verdict> { TrendVerdict("growth", b, Power, EntityKind.Kingdom, o.TrendWindowDays, StoredDays(power), 80) };

        // The data source's own active count, named as such.
        double? ratio = null;
        var withActive = days.LastOrDefault(d => d.ActivePlayers is not null && d.PlayerCount > 0);
        if (withActive is not null)
        {
            ratio = withActive.ActivePlayers!.Value / (double)withActive.PlayerCount!.Value;
            candidates.Add(VerdictFactory.Create("active", VerdictSeverity.Neutral, "Insight.Kingdom.Active", Args(("n", withActive.ActivePlayers.Value)), 70));
        }

        // "TC pushers" (60) joins here when S4-a records its column; until then no candidate is made.
        if (b.Series.Latest is > 0 and var total && await loader.BoardAsync(kid, CrawlerJob.PlayerBoard, ct) is { Count: > 0 } board)
        {
            var share = PowerConcentration.Compute(total, board.Select(r => r.Score).ToList());
            if (share is not null)
                candidates.Add(VerdictFactory.Create("concentration", VerdictSeverity.Neutral, "Insight.Kingdom.Concentration", Args(("pct", R1(share.Top10 * 100))), 40, Power));
        }

        return new KingdomInsight(b.Enough ? InsightStatus.Ok : InsightStatus.Thin, VerdictFactory.Top(candidates, o.MaxVerdicts), [b.Series, bp.Series], ratio, Coverage(power, today));
    }

    public CompareInsight Compare(IReadOnlyList<CompareSide> sides) => InsightMath.Compare(sides, (double)InsightOptions.From(settings).EvenFightPercent);
}

using Kingshot_Utils.Features.History;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Insights;

/// <summary>
/// Once per UTC day, from <c>insights.baseline_hour_utc</c>, leader only: for every kingdom with a stored snapshot in the last 3 days it
/// writes the <c>insight_baselines</c> rows the engine's percentiles and "faster than the kingdom median" lines read (spec S2 §6.2).
/// SQL only, no API call, so it spends no quota and needs no <c>IQuotaConsumer</c>. One kingdom at a time; a kingdom that fails is logged
/// and skipped, never retried in a loop, and the day is marked done like <see cref="SnapshotJob"/> does.
/// </summary>
public sealed class InsightBaselineJob(
    InsightStore store,
    ISettings settings,
    ISiteSettingsService siteSettings,
    IInsightPrivacy privacy,
    TimeProvider time,
    ILogger<InsightBaselineJob>? logger = null,
    Jobs.IJobLeadership? leadership = null
) : BackgroundService
{
    public static readonly TimeSpan Tick = TimeSpan.FromMinutes(1);

    /// <summary>How far back a kingdom must have a snapshot to be worked on.</summary>
    public const int ActiveKingdomDays = 3;

    public const string Players = "player";

    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        Jobs.JobLoop.RunAsync("insight-baseline", Tick, time, logger, ct => RunOnceAsync(time.GetUtcNow(), ct), stoppingToken);

    internal async Task RunOnceAsync(DateTimeOffset now, CancellationToken ct)
    {
        if (leadership is not null && !await leadership.IsLeaderAsync(ct).ConfigureAwait(false))
            return;
        var o = InsightOptions.From(settings);
        var utc = now.UtcDateTime;
        var today = DateOnly.FromDateTime(utc);
        if (!o.Enabled || utc.Hour < o.BaselineHourUtc)
            return;
        if (await store.LastJobDayAsync(ct).ConfigureAwait(false) is { } last && last >= today)
            return;

        using var activity = Diagnostics.Telemetry.StartRoot("InsightBaselineJob tick");
        await ComputeAsync(today, now, o, ct).ConfigureAwait(false);
        await store.SetLastJobDayAsync(today, now, ct).ConfigureAwait(false);
        var pruned = await store.PruneBaselinesAsync(today.AddDays(-o.BaselineKeepDays), ct).ConfigureAwait(false);
        if (pruned > 0)
            logger?.LogInformation("Pruned {Rows} insight baseline rows older than {Days} days", pruned, o.BaselineKeepDays);
    }

    /// <summary>Computes and stores the baselines for <paramref name="today"/>. Returns how many kingdoms were written.</summary>
    internal async Task<int> ComputeAsync(DateOnly today, DateTimeOffset now, InsightOptions o, CancellationToken ct)
    {
        var tol = (await siteSettings.GetAsync(ct).ConfigureAwait(false)).HistoryBaselineToleranceDays;
        var windows = new[] { 7, o.TrendWindowDays, 30 }.Distinct().Order().ToList();
        var from = today.AddDays(-(windows.Max() + tol + 1));
        var kingdoms = await store.KingdomsWithSnapshotsAsync(today.AddDays(-ActiveKingdomDays), ct).ConfigureAwait(false);
        var kingdomDays = await store.AllKingdomDaysAsync(from, ct).ConfigureAwait(false);
        var medians = KingdomMedians(kingdomDays, today, windows, tol);
        var playerCounts = kingdomDays
            .Where(d => d.PlayerCount > 0 && d.Day >= today.AddDays(-tol - 1))
            .GroupBy(d => d.Kid)
            .ToDictionary(g => g.Key, g => g.MaxBy(d => d.Day)!.PlayerCount);
        var written = 0;
        foreach (var kid in kingdoms)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var rows = await ComputeKingdomAsync(kid, today, from, windows, tol, o, medians, playerCounts.GetValueOrDefault(kid), ct).ConfigureAwait(false);
                if (rows.Count == 0)
                    continue;
                await store.UpsertBaselinesAsync(rows, now.UtcDateTime, ct).ConfigureAwait(false);
                written++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger?.LogWarning(ex, "Insight baselines for kingdom {Kid} failed", kid);
            }
        }

        return written;
    }

    private sealed record Spread(int Count, double? Median, double? P10, double? P90);

    private static Spread SpreadOf(IReadOnlyList<double> growths)
    {
        if (growths.Count == 0)
            return new Spread(0, null, null, null);
        var sorted = growths.Order().ToArray();
        return new Spread(sorted.Length, InsightMath.Percentile(sorted, 50), InsightMath.Percentile(sorted, 10), InsightMath.Percentile(sorted, 90));
    }

    /// <summary>The median weekly power growth across all kingdoms, per window (the "kingdom" baseline rows carry it on every kingdom).</summary>
    private static Dictionary<int, Spread> KingdomMedians(IReadOnlyList<KingdomDayRow> days, DateOnly today, IReadOnlyList<int> windows, int tol)
    {
        var series = days.GroupBy(d => d.Kid).Select(g => (IReadOnlyList<Point>)g.Select(d => new Point(d.Day, d.Power)).ToList()).ToList();
        return windows.ToDictionary(
            w => w,
            w => SpreadOf(series.Select(s => InsightMath.Growth(s, today, w, tol)?.GrowthPctWeek).Where(g => g is not null).Select(g => g!.Value).ToList())
        );
    }

    private async Task<List<BaselineRow>> ComputeKingdomAsync(
        int kid,
        DateOnly today,
        DateOnly from,
        IReadOnlyList<int> windows,
        int tol,
        InsightOptions o,
        IReadOnlyDictionary<int, Spread> kingdomMedians,
        long? playerCount,
        CancellationToken ct
    )
    {
        var rows = new List<BaselineRow>();
        var playerDays = await store.KingdomPlayerDaysAsync(kid, from, ct).ConfigureAwait(false);
        var perPlayer = new Dictionary<long, (long? Gid, List<KingdomPlayerDay> Days)>();
        foreach (var d in playerDays)
        {
            if (!perPlayer.TryGetValue(d.Uid, out var entry))
                perPlayer[d.Uid] = entry = (d.GovernorId, []);
            entry.Days.Add(d);
        }

        var visible = new Dictionary<long, List<KingdomPlayerDay>>();
        foreach (var (uid, (gid, list)) in perPlayer)
        {
            if (!await privacy.IsHiddenAsync(uid, gid, ct).ConfigureAwait(false))
                visible[uid] = list;
        }

        // Too few sampled players: the kingdom is skipped altogether (a median of three is noise).
        var sampled = visible.Values.Count(l => InsightMath.Latest(l.Select(d => new Point(d.Day, d.Power)).ToList(), today, o.PercentileSampleDays) is not null);
        if (sampled < o.MedianMinSamples)
            return rows;

        foreach (var (metric, pick) in new (string, Func<KingdomPlayerDay, long?>)[] { (InsightEngine.Power, d => d.Power), (InsightEngine.Kills, d => d.Kills) })
        {
            var series = visible.Values.Select(l => (IReadOnlyList<Point>)l.Select(d => new Point(d.Day, pick(d))).ToList()).ToList();
            var latest = series.Select(s => InsightMath.Latest(s, today, o.PercentileSampleDays)?.Value).Where(v => v is not null).Select(v => (double)v!.Value).ToList();
            foreach (var w in windows)
            {
                var spread = SpreadOf(series.Select(s => InsightMath.Growth(s, today, w, tol)?.GrowthPctWeek).Where(g => g is not null).Select(g => g!.Value).ToList());
                var carriesQuantiles = w == windows[0] && latest.Count > 0;
                if (spread.Count == 0 && !carriesQuantiles)
                    continue;
                rows.Add(
                    new BaselineRow(
                        kid,
                        EntityKind.Player,
                        metric,
                        today,
                        w,
                        carriesQuantiles ? latest.Count : spread.Count,
                        playerCount,
                        spread.Median,
                        spread.P10,
                        spread.P90,
                        carriesQuantiles ? InsightMath.Quantiles(latest) : null,
                        spread.Count
                    )
                );
            }
        }

        // Alliances of this kingdom (power only).
        var allianceDays = await store.KingdomAllianceDaysAsync(kid, from, ct).ConfigureAwait(false);
        var allianceSeries = allianceDays.GroupBy(d => d.Aid).Select(g => (IReadOnlyList<Point>)g.Select(d => new Point(d.Day, d.Power)).ToList()).ToList();
        foreach (var w in windows)
        {
            var spread = SpreadOf(allianceSeries.Select(s => InsightMath.Growth(s, today, w, tol)?.GrowthPctWeek).Where(g => g is not null).Select(g => g!.Value).ToList());
            if (spread.Count > 0)
                rows.Add(new BaselineRow(kid, EntityKind.Alliance, InsightEngine.Power, today, w, spread.Count, playerCount, spread.Median, spread.P10, spread.P90, null, spread.Count));
        }

        foreach (var w in windows)
        {
            if (kingdomMedians.TryGetValue(w, out var spread) && spread.Count > 0)
                rows.Add(new BaselineRow(kid, EntityKind.Kingdom, InsightEngine.Power, today, w, spread.Count, playerCount, spread.Median, spread.P10, spread.P90, null, spread.Count));
        }

        return rows;
    }
}

using Kingshot_Utils.Features.Insights;
using Kingshot_Utils.Features.History;
using Kingshot_Utils.Data;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Insights;

public class InsightEngineTests : IClassFixture<SiteFactory>
{
    private readonly IMySqlDb _db;
    public InsightEngineTests(SiteFactory f)
    {
        _db = f.Services.GetRequiredService<IMySqlDb>();
    }

    private InsightKit Kit() => new(_db);

    private static PlayerInsightRequest By(long uid) => new(uid, null);

    [Fact]
    public async Task A_player_growing_eight_percent_a_week_is_surging_and_the_trend_leads_the_verdicts()
    {
        var k = Kit();
        await k.Player(1, 240, InsightKit.Weekly(8, 10_000_000, 28));

        var insight = await k.Engine.PlayerAsync(By(1), CancellationToken.None);

        Assert.Equal(InsightStatus.Ok, insight.Status);
        var power = insight.Series.Single(s => s.Metric == "power");
        Assert.Equal(TrendLabel.Surging, power.Trend);
        Assert.Equal(8.0, power.GrowthPctWeek!.Value, 1);
        Assert.Equal(10_000_000, power.Latest);
        Assert.Equal(TrendLabel.Unknown, insight.Series.Single(s => s.Metric == "tc_level").Trend); // a level is a step, not a rate
        var trend = Assert.Single(insight.Verdicts, v => v.Id == "trend");
        Assert.Equal("Insight.Trend.Surging", trend.TextKey);
        Assert.Equal(VerdictSeverity.Good, trend.Severity);
        Assert.Equal(28, insight.Coverage.Points - 1);
        Assert.Equal(0, insight.Coverage.AgeDays);
    }

    [Fact]
    public async Task Minus_three_a_week_drops_and_a_flat_player_is_flat()
    {
        var k = Kit();
        await k.Player(1, 240, InsightKit.Weekly(-3, 10_000_000, 28));
        await k.Player(2, 240, InsightKit.Weekly(0.2, 10_000_000, 28));

        Assert.Equal(TrendLabel.Dropping, (await k.Engine.PlayerAsync(By(1), CancellationToken.None)).Series[0].Trend);
        Assert.Equal(TrendLabel.Flat, (await k.Engine.PlayerAsync(By(2), CancellationToken.None)).Series[0].Trend);
    }

    [Fact]
    public async Task Fewer_than_four_points_is_thin_and_says_how_many_days_are_stored()
    {
        var k = Kit();
        await k.Player(1, 240, [(20, 100L), (10, 110L), (0, 150L)]);

        var insight = await k.Engine.PlayerAsync(By(1), CancellationToken.None);

        Assert.Equal(InsightStatus.Thin, insight.Status);
        Assert.Equal(TrendLabel.Unknown, insight.Series[0].Trend);
        var trend = insight.Verdicts.Single(v => v.Id == "trend");
        Assert.Equal("Insight.Trend.Unknown", trend.TextKey);
        Assert.Equal(21, trend.Args["days"]);
    }

    [Fact]
    public async Task An_unknown_player_has_no_data_and_a_disabled_engine_returns_nothing()
    {
        var k = Kit();
        Assert.Equal(InsightStatus.NoData, (await k.Engine.PlayerAsync(By(999), CancellationToken.None)).Status);
        await k.Player(1, 240, InsightKit.Weekly(1, 10_000_000, 14));
        k.Settings.Overrides["insights.enabled"] = false;
        Assert.Equal(InsightStatus.NoData, (await k.Engine.PlayerAsync(By(1), CancellationToken.None)).Status);
    }

    [Fact]
    public async Task A_governor_id_finds_the_player()
    {
        var k = Kit();
        await k.Player(7, 240, InsightKit.Weekly(1, 10_000_000, 14));
        var insight = await k.Engine.PlayerAsync(new PlayerInsightRequest(null, 1_000_007), CancellationToken.None);
        Assert.NotEqual(InsightStatus.NoData, insight.Status);
    }

    [Fact]
    public async Task The_percentile_comes_from_the_baseline_quantiles_when_coverage_is_enough()
    {
        var k = Kit();
        await k.Player(1, 240, [(7, 96_000_000L), (0, 96_000_000L)]);
        await k.Player(2, 240, [(7, 25_500_000L), (0, 25_500_000L)]);
        await k.Baseline(240, EntityKind.Player, "power", 7, 70, 100, 1.0, InsightKit.LinearQuantiles());

        var top = (await k.Engine.PlayerAsync(By(1), CancellationToken.None)).Percentile!;
        Assert.Equal(PercentileBasis.Snapshots, top.Basis);
        Assert.Equal(96, top.Pct!.Value, 6);
        Assert.Equal(4, top.Top);
        Assert.True(top.ShowTop);
        Assert.Equal((70, 100L), (top.Sample, top.Total));

        var middle = await k.Engine.PlayerAsync(By(2), CancellationToken.None);
        Assert.False(middle.Percentile!.ShowTop);
        var verdict = middle.Verdicts.Single(v => v.Id == "percentile");
        Assert.Equal("Insight.Pct.Above", verdict.TextKey);
        Assert.Equal(25, verdict.Args["pct"]);
    }

    [Fact]
    public async Task Low_coverage_falls_back_to_the_stored_board_then_to_nothing()
    {
        var k = Kit();
        await k.Player(1, 240, [(7, 96_000_000L), (0, 96_000_000L)]);
        await k.Player(2, 240, [(7, 5_000_000L), (0, 5_000_000L)]);
        await k.Baseline(240, EntityKind.Player, "power", 7, 50, 100, 1.0, InsightKit.LinearQuantiles()); // 0.5 < 0.6

        // no stored board: nothing
        Assert.Null((await k.Engine.PlayerAsync(By(1), CancellationToken.None)).Percentile);

        var store = new StoredResourceStore(_db);
        var rows = string.Join(",", Enumerable.Range(1, 5).Select(r => $"{{\"uid\":{(r == 5 ? 1 : 500 + r)},\"governor_id\":{9000 + r},\"rank\":{r},\"score\":{100 - r}}}"));
        await store.SaveAsync(new StoredCopy("ranks:240:personal_power", "{\"ok\":true,\"kid\":240,\"board\":{\"key\":\"personal_power\",\"rows\":[" + rows + "]}}", MightPulseStatus.Ok, InsightKit.NoonToday, 0, null, null));

        var onBoard = await Kit2(k).PlayerAsync(By(1), CancellationToken.None);
        Assert.Equal(PercentileBasis.Board, onBoard.Percentile!.Basis);
        Assert.Equal(95.5, onBoard.Percentile.Pct!.Value, 6); // rank 5 of 100: mid-rank
        var off = (await Kit2(k).PlayerAsync(By(2), CancellationToken.None)).Percentile!;
        Assert.True(off.OutsideTop100);
        Assert.Null(off.Pct);
        Assert.Equal("Insight.Pct.Outside", (await Kit2(k).PlayerAsync(By(2), CancellationToken.None)).Verdicts.Single(v => v.Id == "percentile").TextKey);
    }

    /// <summary>The same data with an empty result cache.</summary>
    private InsightEngine Kit2(InsightKit k) =>
        new(k.Loader, k.Settings, new FakeSiteSettings(), new Microsoft.Extensions.Time.Testing.FakeTimeProvider(InsightKit.NoonToday), new Microsoft.Extensions.Caching.Memory.MemoryCache(new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions()));

    [Fact]
    public async Task A_hidden_player_never_appears_in_neighbours_and_their_own_insight_is_removed()
    {
        var k = Kit();
        for (var i = 0; i < 7; i++)
            await k.Player(20 + i, 240, [(7, 50_000_000L + i * 1_000_000), (0, 50_000_000L + i * 1_000_000)]);
        await k.Baseline(240, EntityKind.Player, "power", 7, 7, 7, 1.0, InsightKit.LinearQuantiles());
        k.Hidden.Uids.Add(22);

        var insight = await k.Engine.PlayerAsync(By(23), CancellationToken.None);

        Assert.Equal(4, insight.Neighbours.Count);
        Assert.DoesNotContain(insight.Neighbours, n => n.Uid == 22);
        Assert.Contains(insight.Neighbours, n => n.Uid == 24 && n.RankGap < 0);
        Assert.Contains(insight.Neighbours, n => n.Uid == 21 && n.RankGap > 0);
        Assert.Equal(InsightStatus.Removed, (await k.Engine.PlayerAsync(By(22), CancellationToken.None)).Status);
        Assert.Empty((await k.Engine.PlayerAsync(By(22), CancellationToken.None)).Series);
    }

    [Fact]
    public async Task The_verdict_count_never_exceeds_the_setting()
    {
        var k = Kit();
        for (var i = 0; i < 6; i++)
            await k.Player(30 + i, 240, InsightKit.Weekly(8, 50_000_000L + i * 1_000_000, 28), 77, "AAA");
        await k.Baseline(240, EntityKind.Player, "power", 7, 6, 6, 1.0, InsightKit.LinearQuantiles());

        Assert.True((await k.Engine.PlayerAsync(By(33), CancellationToken.None)).Verdicts.Count <= 3);
        k.Settings.Overrides["insights.max_verdicts"] = 1;
        var one = await Kit2(k).PlayerAsync(By(33), CancellationToken.None);
        Assert.Single(one.Verdicts);
        Assert.Equal("trend", one.Verdicts[0].Id); // the highest priority present
    }

    [Fact]
    public async Task A_twelve_percent_drop_of_two_million_is_an_anomaly_but_a_move_is_reported_as_a_move()
    {
        var k = Kit();
        var rows = Enumerable.Range(0, 21).Select(i => (Ago: 20 - i, Power: 16_666_667L)).Where(r => r.Ago >= 2).Concat([(1, 14_666_667L), (0, 14_666_667L)]);
        await k.Player(1, 240, rows);
        var drop = (await k.Engine.PlayerAsync(By(1), CancellationToken.None)).Anomaly!;
        Assert.Equal(AnomalyKind.Drop, drop.Kind);
        Assert.Equal(InsightKit.Today.AddDays(-1), drop.Day);
        Assert.Equal(-12.0, drop.Pct, 1);

        var moved = Enumerable.Range(0, 21).Select(i => (Ago: 20 - i, Kid: i < 15 ? 240 : 241, (long?)null, (string?)null, Power: 16_666_667L)).Select(r => (r.Ago, r.Kid, r.Item3, r.Item4, r.Power));
        await k.PlayerRows(2, moved);
        var m = await Kit2(k).PlayerAsync(By(2), CancellationToken.None);
        Assert.Equal(AnomalyCause.Transfer, m.Anomaly!.Cause);
        Assert.Equal(241, m.Anomaly.MovedToKid);
        Assert.Equal("Insight.Anomaly.Transfer", m.Verdicts[0].TextKey);
    }

    [Fact]
    public async Task A_member_at_9m_plus_200k_a_day_passes_the_one_above_at_10m_plus_100k_in_10_days()
    {
        var k = Kit();
        await k.Player(10, 240, Enumerable.Range(0, 29).Select(i => (i, 9_000_000L - 200_000L * i)), 77, "AAA");
        await k.Player(11, 240, Enumerable.Range(0, 29).Select(i => (i, 10_000_000L - 100_000L * i)), 77, "AAA", name: "Rival");

        var insight = await k.Engine.PlayerAsync(By(10), CancellationToken.None);

        Assert.Equal(new AllianceRankInsight(2, 2, "AAA"), insight.AllianceRank);
        Assert.Equal(10, insight.Projection!.Days);
        Assert.Equal(InsightKit.Today.AddDays(10), insight.Projection.Date);
        var verdict = insight.Verdicts.Single(v => v.Id == "projection");
        Assert.Equal("Rival", verdict.Args["tag"]);
        Assert.Equal(10, verdict.Args["days"]);
    }

    [Fact]
    public async Task Kingdom_relative_fills_both_windows_only_when_the_median_has_enough_samples()
    {
        var k = Kit();
        await k.Player(1, 240, InsightKit.Weekly(3, 10_000_000, 40));
        foreach (var w in new[] { 7, 14, 30 })
            await k.Baseline(240, EntityKind.Player, "power", w, 10, 100, 1.0);
        var rich = (await k.Engine.PlayerAsync(By(1), CancellationToken.None)).Series.Single(s => s.Metric == "power");
        Assert.Equal(RelLabel.Faster, rich.Rel7!.Label);
        Assert.Equal(7, rich.Rel7.WindowDays);
        Assert.Equal(30, rich.Rel30!.WindowDays);
        Assert.Equal(2.0, rich.Rel7.RelPoints, 1);
        Assert.Equal(1.0, rich.Rel7.KingdomMedianPctWeek);

        // kills have no baseline row at all
        Assert.Null((await Kit2(k).PlayerAsync(By(1), CancellationToken.None)).Series.Single(s => s.Metric == "kills").Rel7);

        await k.Store.UpsertBaselinesAsync([new BaselineRow(240, EntityKind.Player, "power", InsightKit.Today, 7, 10, 100, 1.0, null, null, null, 3)], DateTime.UtcNow, CancellationToken.None);
        Assert.Null((await Kit2(k).PlayerAsync(By(1), CancellationToken.None)).Series.Single(s => s.Metric == "power").Rel7); // 3 usable growth rates < 5 samples, although 10 values were sampled
    }

    [Fact]
    public async Task An_alliance_gets_a_growth_line_a_share_of_the_kingdom_and_an_active_ratio_from_a_complete_roster()
    {
        var k = Kit();
        await k.Alliance(77, 240, "AAA", InsightKit.Weekly(1.5, 10_000_000, 28)); // alliance thresholds: grow 0.5, surge 2.5
        await k.Kingdom(240, InsightKit.Weekly(1, 100_000_000, 28));
        for (var i = 0; i < 4; i++)
            await k.Player(40 + i, 240, Enumerable.Range(0, 29).Select(d => (d, 1_000_000L + (i < 3 ? 10_000L * (28 - d) : 0))), 77, "AAA", killsPerDay: i < 3 ? 1000 : 0); // the fourth member changes nothing
        await k.Player(44, 240, [(0, 1_000_000L)], 77, "AAA"); // one day only: cannot be judged
        foreach (var i in Enumerable.Range(40, 5))
        {
            await _db.ExecuteAsync("INSERT INTO alliance_roster_days (aid, day, uid) VALUES (77, @d, @u)", new { d = InsightKit.Today.ToDateTime(TimeOnly.MinValue), u = i });
        }

        await _db.ExecuteAsync("INSERT INTO alliance_roster_complete (aid, day, data_utc) VALUES (77, @d, @d)", new { d = InsightKit.Today.ToDateTime(TimeOnly.MinValue) });

        var insight = await k.Engine.AllianceAsync(240, "AAA", CancellationToken.None);

        Assert.Equal(InsightStatus.Ok, insight.Status);
        Assert.Equal(TrendLabel.Growing, insight.Series[0].Trend);
        Assert.Equal(10.0, insight.PowerShareOfKingdomPct!.Value, 1);
        Assert.Equal(0.75, insight.ActiveRatio); // the unjudgeable fifth member is in neither number
        Assert.Contains(insight.Verdicts, v => v.TextKey == "Insight.Trend.Growing");
        Assert.True(insight.Verdicts.Count <= 3);
    }

    [Fact]
    public async Task A_cached_insight_is_not_served_once_the_player_opts_out()
    {
        var k = Kit();
        await k.Player(1, 240, InsightKit.Weekly(8, 10_000_000, 28));
        Assert.Equal(InsightStatus.Ok, (await k.Engine.PlayerAsync(By(1), CancellationToken.None)).Status); // now cached
        k.Hidden.Uids.Add(1);
        var after = await k.Engine.PlayerAsync(By(1), CancellationToken.None);
        Assert.Equal(InsightStatus.Removed, after.Status);
        Assert.Empty(after.Series);
    }

    [Fact]
    public async Task A_kingdom_names_the_sources_active_count_and_a_missing_one_is_simply_absent()
    {
        var k = Kit();
        await k.Kingdom(240, InsightKit.Weekly(1, 100_000_000, 28), 200, 120);
        var insight = await k.Engine.KingdomAsync(240, CancellationToken.None);
        Assert.Equal(0.6, insight.ActiveRatio);
        Assert.Contains(insight.Verdicts, v => v.TextKey == "Insight.Kingdom.Active" && (long)v.Args["n"]! == 120);
        Assert.Equal(InsightStatus.NoData, (await k.Engine.KingdomAsync(999, CancellationToken.None)).Status);
    }

    [Fact]
    public void The_engine_the_loader_and_the_job_cannot_call_MightPulse()
    {
        var forbidden = new[] { typeof(IMightPulseClient), typeof(IMightPulseRefresher) };
        foreach (var type in new[] { typeof(InsightEngine), typeof(InsightSeriesLoader), typeof(InsightStore), typeof(InsightBaselineJob) })
        {
            var ctorParams = type.GetConstructors().SelectMany(c => c.GetParameters()).Select(p => p.ParameterType);
            Assert.DoesNotContain(ctorParams, forbidden.Contains);
        }
    }

    [Fact]
    public void Compare_is_exposed_on_the_engine_with_the_even_fight_band_from_settings()
    {
        var k = Kit();
        CompareSide S(string n, double top20) => new(n, new Dictionary<string, double?> { ["power"] = 1 }, top20, 10);
        Assert.Equal("Insight.Compare.Even", k.Engine.Compare([S("A", 100), S("B", 96)]).Verdict!.TextKey);
        k.Settings.Overrides["insights.even_fight_percent"] = 1m;
        Assert.Equal("Insight.Compare.Favoured", Kit2(k).Compare([S("A", 100), S("B", 96)]).Verdict!.TextKey);
    }
}

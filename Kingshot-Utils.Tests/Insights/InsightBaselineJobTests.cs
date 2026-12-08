using System.Text.Json;
using Kingshot_Utils.Data;
using Kingshot_Utils.Features.History;
using Kingshot_Utils.Features.Insights;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace Kingshot_Utils.Tests.Insights;

public class InsightBaselineJobTests : IClassFixture<SiteFactory>
{
    private sealed class NotLeader : Kingshot_Utils.Jobs.IJobLeadership
    {
        public bool IsLeader => false;

        public Task<bool> IsLeaderAsync(CancellationToken ct) => Task.FromResult(false);
    }

    private readonly IMySqlDb _db;

    public InsightBaselineJobTests(SiteFactory f) => _db = f.Services.GetRequiredService<IMySqlDb>();

    private static InsightBaselineJob Job(InsightKit k, DateTimeOffset now, Kingshot_Utils.Jobs.IJobLeadership? leader = null) =>
        new(k.Store, k.Settings, new FakeSiteSettings(), k.Hidden, new FakeTimeProvider(now), leadership: leader);

    /// <summary>Six players in kingdom 240, each growing at a different pace, two alliances, two kingdoms.</summary>
    private static async Task SeedAsync(InsightKit k)
    {
        for (var i = 0; i < 6; i++)
            await k.Player(100 + i, 240, InsightKit.Weekly(i + 1, 10_000_000L * (i + 1), 35), 500 + i % 2, i % 2 == 0 ? "AAA" : "BBB");
        await k.Alliance(500, 240, "AAA", InsightKit.Weekly(2, 30_000_000, 35));
        await k.Alliance(501, 240, "BBB", InsightKit.Weekly(4, 30_000_000, 35));
        await k.Kingdom(240, InsightKit.Weekly(1, 100_000_000, 35), 100);
        await k.Kingdom(241, InsightKit.Weekly(3, 100_000_000, 35), 80);
        // a kingdom with only three sampled players is skipped
        for (var i = 0; i < 3; i++)
            await k.Player(200 + i, 241, InsightKit.Weekly(2, 5_000_000, 35));
    }

    private Task<long> Count(string where) => _db.ExecuteScalarAsync<long>($"SELECT COUNT(*) FROM insight_baselines WHERE {where}");

    [Fact]
    public async Task The_job_writes_player_alliance_and_kingdom_baselines_and_skips_thin_kingdoms()
    {
        var k = new InsightKit(_db);
        await SeedAsync(k);

        await Job(k, InsightKit.FourAm).RunOnceAsync(InsightKit.FourAm, CancellationToken.None);

        // windows 7, 14 and 30 for power and kills
        Assert.Equal(6, await Count("kid = 240 AND entity_kind = 'player'"));
        Assert.Equal(3, await Count("kid = 240 AND entity_kind = 'alliance' AND metric = 'power'"));
        Assert.Equal(3, await Count("kid = 240 AND entity_kind = 'kingdom' AND metric = 'power'"));
        Assert.Equal(0, await Count("kid = 241"));

        var row = await k.Store.BaselineAsync(240, EntityKind.Player, "power", 7, InsightKit.Today, CancellationToken.None);
        Assert.Equal(6, row!.SampleCount);
        Assert.Equal(6, row.GrowthSampleCount); // usable growth rates, counted apart from the sampled values
        Assert.Equal(100, row.PlayerCount);
        Assert.Equal(101, row.Quantiles!.Length);
        Assert.Equal(10_000_000, row.Quantiles[0]);
        Assert.Equal(60_000_000, row.Quantiles[100]);
        Assert.Equal(3.5, row.MedianGrowthPct!.Value, 1); // growth 1..6 % a week
        Assert.True(row.P10GrowthPct < row.MedianGrowthPct && row.MedianGrowthPct < row.P90GrowthPct);
        // quantiles ride on the 7 day row only
        Assert.Null((await k.Store.BaselineAsync(240, EntityKind.Player, "power", 30, InsightKit.Today, CancellationToken.None))!.Quantiles);

        // the kingdom row carries the median across all kingdoms (1% and 3% a week)
        var kingdom = await k.Store.BaselineAsync(240, EntityKind.Kingdom, "power", 7, InsightKit.Today, CancellationToken.None);
        Assert.Equal(2, kingdom!.SampleCount);
        Assert.Equal(2.0, kingdom.MedianGrowthPct!.Value, 1);
        var alliance = await k.Store.BaselineAsync(240, EntityKind.Alliance, "power", 7, InsightKit.Today, CancellationToken.None);
        Assert.Equal(3.0, alliance!.MedianGrowthPct!.Value, 1);
        Assert.Equal(2, alliance.SampleCount);
    }

    [Fact]
    public async Task An_opted_out_player_is_left_out_of_the_sample()
    {
        var k = new InsightKit(_db);
        await SeedAsync(k);
        k.Hidden.Uids.Add(105);

        await Job(k, InsightKit.FourAm).RunOnceAsync(InsightKit.FourAm, CancellationToken.None);

        var row = await k.Store.BaselineAsync(240, EntityKind.Player, "power", 7, InsightKit.Today, CancellationToken.None);
        Assert.Equal(5, row!.SampleCount);
        Assert.Equal(50_000_000, row.Quantiles![100]);
    }

    [Fact]
    public async Task The_job_runs_once_a_day_from_its_hour_and_only_on_the_leader()
    {
        var k = new InsightKit(_db);
        await SeedAsync(k);
        var early = new DateTimeOffset(2026, 12, 7, 2, 0, 0, TimeSpan.Zero);

        await Job(k, early).RunOnceAsync(early, CancellationToken.None); // before insights.baseline_hour_utc (3)
        await Job(k, InsightKit.FourAm, new NotLeader()).RunOnceAsync(InsightKit.FourAm, CancellationToken.None);
        Assert.Equal(0, await Count("1 = 1"));

        await Job(k, InsightKit.FourAm).RunOnceAsync(InsightKit.FourAm, CancellationToken.None);
        var written = await _db.ExecuteScalarAsync<string>("SELECT MIN(computed_utc) FROM insight_baselines");
        Assert.Equal(new DateOnly(2026, 12, 7), await k.Store.LastJobDayAsync(CancellationToken.None));

        var later = InsightKit.FourAm.AddHours(5);
        await Job(k, later).RunOnceAsync(later, CancellationToken.None); // marked done: nothing recomputed
        Assert.Equal(written, await _db.ExecuteScalarAsync<string>("SELECT MIN(computed_utc) FROM insight_baselines"));

        // a direct second computation upserts instead of duplicating
        var total = await Count("1 = 1");
        await Job(k, later).ComputeAsync(InsightKit.Today, later, InsightOptions.From(k.Settings), CancellationToken.None);
        Assert.Equal(total, await Count("1 = 1"));
    }

    [Fact]
    public async Task Old_baselines_are_pruned_by_the_retention_setting_and_a_disabled_engine_computes_nothing()
    {
        var k = new InsightKit(_db);
        await SeedAsync(k);
        await k.Baseline(240, EntityKind.Player, "power", 7, 6, 100, 1.0, agoDays: 200);
        await Job(k, InsightKit.FourAm).RunOnceAsync(InsightKit.FourAm, CancellationToken.None);
        Assert.Equal(0, await Count("day < '2026-08-01'")); // 120 day default

        k.Settings.Overrides["insights.enabled"] = false;
        await _db.ExecuteAsync("DELETE FROM insight_baselines");
        await _db.ExecuteAsync("DELETE FROM crawl_state WHERE name LIKE 'insight.%'");
        await Job(k, InsightKit.FourAm).RunOnceAsync(InsightKit.FourAm, CancellationToken.None);
        Assert.Equal(0, await Count("1 = 1"));
    }

    [Fact]
    public async Task The_engine_reads_what_the_job_wrote()
    {
        var k = new InsightKit(_db);
        await SeedAsync(k);
        await Job(k, InsightKit.FourAm).RunOnceAsync(InsightKit.FourAm, CancellationToken.None);

        // the top player is above 100% of the sample; a mid player sits in the middle. Coverage is 6/100 so no snapshot percentile is shown.
        var top = await k.Engine.PlayerAsync(new PlayerInsightRequest(105, null), CancellationToken.None);
        Assert.Null(top.Percentile);
        var power = top.Series.Single(s => s.Metric == "power");
        Assert.Equal(RelLabel.Faster, power.Rel7!.Label); // 6% a week against a 3.5% median
        Assert.Equal(power.Rel7.KingdomMedianPctWeek, 3.5, 1);

        // with the kingdom total equal to the sample, coverage is 1 and the percentile appears
        await _db.ExecuteAsync("UPDATE insight_baselines SET player_count = 6 WHERE entity_kind = 'player'");
        var full = await new InsightEngine(k.Loader, k.Settings, new FakeSiteSettings(), new FakeTimeProvider(InsightKit.NoonToday), new Microsoft.Extensions.Caching.Memory.MemoryCache(new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions()))
            .PlayerAsync(new PlayerInsightRequest(105, null), CancellationToken.None);
        Assert.Equal(PercentileBasis.Snapshots, full.Percentile!.Basis);
        Assert.Equal(100, full.Percentile.Pct!.Value, 6);
        Assert.Equal(1, full.Percentile.Top);
    }

    [Fact]
    public async Task The_snapshot_recorder_keeps_the_kingdom_composition_columns_and_the_active_count()
    {
        var k = new InsightKit(_db);
        var store = new StoredResourceStore(_db, snapshots: new SnapshotRecorder(_db));
        await store.SaveAsync(new StoredCopy("kingdom:1241", TestFixtures.Read("kingdom_boards.json"), MightPulseStatus.Ok, new DateTimeOffset(2026, 11, 14, 10, 0, 0, TimeSpan.Zero), 0, null, null));

        var day = (await k.Loader.KingdomAsync(1241, new DateOnly(2026, 11, 1), CancellationToken.None)).Single();
        Assert.Equal(1018, day.ActivePlayers);
        Assert.Equal(789_628_074, day.HeroPower);
        Assert.Equal(26_155_464_543, day.TroopPower);
        Assert.Equal(1_792_938_860, day.MasterPower);
        // the baseline array is plain JSON of 101 numbers
        Assert.Equal(101, JsonSerializer.Deserialize<double[]>(JsonSerializer.Serialize(InsightMath.Quantiles([1, 2, 3])))!.Length);
    }
}

using Kingshot_Utils.Features.GiftCodes.Redeem;
using Kingshot_Utils.Features.History;
using Kingshot_Utils.Features.Quota;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Tests.Quota;

/// <summary>The planner's arithmetic with no database: cost factors, the website discount, scenarios, lanes and verdicts.</summary>
public class QuotaCalculatorTests
{
    private sealed class Fake(
        string key,
        IReadOnlyList<QuotaLine> lines,
        string[]? tags = null,
        string enabledKey = "",
        bool own = false,
        bool info = false,
        Func<QuotaScenario, IReadOnlyList<QuotaLine>>? byScenario = null
    ) : IQuotaConsumer
    {
        public string FeatureKey => key;
        public string LabelKey => "Quota.Consumer.Visitors";
        public string EnabledSettingKey => enabledKey;
        public IReadOnlyList<string> SourceTags { get; } = tags ?? ["test"];
        public bool OwnBudget => own;
        public bool Informational => info;
        public IReadOnlyList<QuotaLine> Estimate(QuotaContext ctx) => byScenario?.Invoke(ctx.Scenario) ?? lines;
    }

    private sealed class Throws : IQuotaConsumer
    {
        public string FeatureKey => "throws";
        public string LabelKey => "Quota.Consumer.Visitors";
        public string EnabledSettingKey => "";
        public IReadOnlyList<string> SourceTags { get; } = ["test"];
        public IReadOnlyList<QuotaLine> Estimate(QuotaContext ctx) => throw new InvalidOperationException("boom");
    }

    private static QuotaLine Line(double perDay, string kind = "player", double units = 1, bool mighty = false, int burst = 1, bool fills = false, CostClass cost = CostClass.Charged) =>
        new("GET /x", "", "Admin.Quota.Freq.OnceADay", perDay, cost, burst, mighty, kind, units, fills);

    private static QuotaFacts Facts(int daily = 10_000, int background = 7_000, int perMinute = 100, int mighty = 0, int mightyBackground = 0) =>
        QuotaFacts.Empty with
        {
            DailyCapacity = daily,
            BackgroundDailyCapacity = background,
            PerMinuteCapacity = perMinute,
            ActiveKeys = daily > 0 ? 1 : 0,
            MightyKeys = mighty,
            MightyBackgroundDailyCapacity = mightyBackground,
        };

    private static SettingsView View(params (string Key, object Value)[] values) => new(values.ToDictionary(v => v.Key, v => v.Value));

    private static QuotaPlan Plan(IQuotaConsumer[] consumers, QuotaFacts? facts = null, SiteSettings? site = null, SettingsView? view = null, Dictionary<string, bool>? whatIf = null) =>
        QuotaCalculator.Build(consumers, site ?? new SiteSettings(), view ?? View(), facts ?? Facts(), whatIf);

    [Theory]
    [InlineData(6_000, QuotaVerdict.Fits)] // 500 visitors + 6000 = 65%
    [InlineData(7_000, QuotaVerdict.Tight)] // 75%
    [InlineData(8_000, QuotaVerdict.Tight)] // 85% is still inside the headroom limit
    [InlineData(8_100, QuotaVerdict.Over)] // 86%
    public void The_verdict_follows_the_warn_and_headroom_percentages(double calls, QuotaVerdict expected)
    {
        var plan = Plan([new Fake("a", [Line(calls)])]);
        Assert.Equal(expected, plan.Normal.Verdict);
        Assert.Equal((500 + calls) / 100.0, plan.Normal.Percent);
    }

    [Fact]
    public void The_thresholds_are_settings_and_a_warn_above_headroom_is_clamped_to_it()
    {
        var plan = Plan([new Fake("a", [Line(5_000)])], view: View(("quota.warn_percent", 40), ("quota.headroom_percent", 50)));
        Assert.Equal(QuotaVerdict.Over, plan.Normal.Verdict); // 55% > 50%
        var odd = Plan([new Fake("a", [Line(5_000)])], view: View(("quota.warn_percent", 90), ("quota.headroom_percent", 60)));
        Assert.Equal(60, odd.HeadroomPercent);
        Assert.Equal(60, odd.WarnPercent);
    }

    [Fact]
    public void Unknown_capacity_is_never_fits()
    {
        var plan = Plan([new Fake("a", [Line(10)])], Facts(daily: 0, background: 0, perMinute: 0));
        Assert.Equal(QuotaVerdict.Unknown, plan.Normal.Verdict);
        Assert.Null(plan.Normal.Percent);
    }

    [Fact]
    public void A_disabled_feature_costs_nothing_until_a_what_if_turns_it_on()
    {
        var off = new SiteSettings { SnapshotJobEnabled = false };
        var consumer = new Fake("snap", [Line(1_000)], enabledKey: "site.SnapshotJobEnabled");
        var plan = Plan([consumer], site: off);
        Assert.False(plan.Consumers[0].Enabled);
        Assert.Equal(500, plan.Normal.Planned); // the visitors' floor only
        Assert.Equal(1_000, plan.Consumers[0].Normal.Charged); // its cost if it were on stays visible

        var asked = Plan([consumer], site: off, whatIf: new() { ["snap"] = true });
        Assert.True(asked.WhatIf);
        Assert.True(asked.Consumers[0].Enabled);
        Assert.False(asked.Consumers[0].EnabledNow);
        Assert.Equal(1_500, asked.Normal.Planned);
    }

    [Fact]
    public void A_catalog_switch_is_read_from_the_settings_view()
    {
        var consumer = new Fake("c", [Line(100)], enabledKey: "quota.use_observed_cost");
        Assert.True(Plan([consumer]).Consumers[0].Enabled);
        Assert.False(Plan([consumer], view: View(("quota.use_observed_cost", false))).Consumers[0].Enabled);
    }

    [Fact]
    public void A_batch_costs_per_id_or_per_call_as_the_setting_says()
    {
        var consumer = new Fake("snap", [Line(2, "players", units: 50)]);
        Assert.Equal(100, Plan([consumer]).Consumers[0].Normal.Charged); // players default to PerId
        Assert.Equal(2, Plan([consumer], view: View(("quota.cost.players", "PerCall"))).Consumers[0].Normal.Charged);
        var line = Plan([new Fake("m", [Line(5, "alliancefull", units: 40)])], view: View(("quota.cost.alliancefull", "PerMember"))).Consumers[0].Normal.Lines[0];
        Assert.Equal(200, line.Charged);
        Assert.Equal("assumed", line.FactorSource);
    }

    [Fact]
    public void The_observed_cost_replaces_the_assumed_one_only_with_enough_calls()
    {
        var consumer = new Fake("snap", [Line(2, "players", units: 50)]);
        QuotaFacts With(long calls, double factor) => Facts() with { Observed = new Dictionary<string, ObservedCost> { ["players"] = new(calls, factor, null, 0, 10, 20) } };

        Assert.Equal(100, Plan([consumer], With(19, 3)).Consumers[0].Normal.Charged); // 19 < 20 calls: the assumption stays
        var observed = Plan([consumer], With(20, 3)).Consumers[0].Normal.Lines[0];
        Assert.Equal(6, observed.Charged);
        Assert.Equal("observed", observed.FactorSource);
        Assert.Equal(100, Plan([consumer], With(500, 3), view: View(("quota.use_observed_cost", false))).Consumers[0].Normal.Charged);
        Assert.Equal(100, Plan([consumer], With(500, 3), view: View(("quota.observed_min_calls", 600))).Consumers[0].Normal.Charged); // 500 < 600 calls: the assumption stays
    }

    [Fact]
    public void The_free_website_discount_uses_the_measured_ratio_with_a_big_enough_sample_else_the_assumed_one()
    {
        var consumer = new Fake("c", [Line(1_000, "player")]);
        QuotaFacts With(double? hit, long sample) => Facts() with { Observed = new Dictionary<string, ObservedCost> { ["player"] = new(0, 0, hit, sample, 0, 0) } };

        Assert.Equal(500, Plan([consumer], With(0.5, 100)).Consumers[0].Normal.Charged);
        Assert.Equal(1_000, Plan([consumer], With(0.5, 49)).Consumers[0].Normal.Charged); // sample too small, assumed 0%
        Assert.Equal(800, Plan([consumer], With(0.5, 49), view: View(("quota.assume_site_hit_percent", 20))).Consumers[0].Normal.Charged);
        Assert.Equal(1_000, Plan([consumer], With(0.5, 100), new SiteSettings { SiteSourceEnabled = false }).Consumers[0].Normal.Charged);
        Assert.Equal(1_000, Plan([new Fake("e", [Line(1_000, "events")])], With(0.5, 100)).Consumers[0].Normal.Charged); // a kind the website does not serve
    }

    [Fact]
    public void The_website_calls_its_scores_kvk_scores_and_the_planner_maps_the_name()
    {
        var facts = Facts() with { Observed = new Dictionary<string, ObservedCost> { ["kvkscores"] = new(0, 0, 0.75, 200, 0, 0) } };
        var plan = Plan([new Fake("k", [Line(288, "kvkscores")])], facts);
        Assert.Equal(72, plan.Consumers[0].Normal.Charged);
        Assert.Equal(0.75, plan.Consumers[0].Normal.Lines[0].SiteHit);
    }

    [Fact]
    public void Free_lines_show_in_the_table_and_cost_nothing()
    {
        var plan = Plan([new Fake("free", [Line(500, cost: CostClass.Free), Line(500, cost: CostClass.FreeFollowUp)])]);
        Assert.Equal(2, plan.Consumers[0].Normal.Lines.Count);
        Assert.Equal(0, plan.Consumers[0].Normal.Charged);
    }

    [Fact]
    public void The_home_jobs_estimate_the_spec_figures_for_both_scenarios()
    {
        var site = new SiteSettings { HomeKingdomId = 1, HomeAllianceTag = "ABC" };
        var refresh = Plan([new HomeRefreshQuotaConsumer()], site: site).Consumers[0];
        Assert.Equal(96, refresh.Normal.Charged); // 4 x 1440 / 60
        Assert.Equal(72, Plan([new HomeRefreshQuotaConsumer()], site: site with { HomeAllianceTag = null }).Consumers[0].Normal.Charged);
        Assert.Empty(Plan([new HomeRefreshQuotaConsumer()]).Consumers[0].Normal.Lines); // no home kingdom

        var scores = Plan([new HomeKvkScoresQuotaConsumer()], site: site).Consumers[0];
        Assert.Equal(4, scores.Normal.Charged); // 1440 / 360
        Assert.Equal(288, scores.KvkPrep.Charged); // a whole prep day at 5 minutes
        var shortDay = Plan([new HomeKvkScoresQuotaConsumer()], Facts() with { KvkPrepDayMinutes = 600 }, site with { KvkGraceMinutes = 0 }).Consumers[0];
        Assert.Equal(600 / 5.0 + 840 / 360.0, shortDay.KvkPrep.Charged, 6);
    }

    [Fact]
    public void The_snapshot_job_counts_alliances_and_batches_of_players()
    {
        var facts = Facts() with { WatchedAlliances = 3, WatchedPlayers = 100, LinkedPlayers = 20 };
        var plan = Plan([new SnapshotQuotaConsumer()], facts).Consumers[0];
        Assert.Equal(3 + 3 * 40, plan.Normal.Charged); // 3 alliance calls, 120 ids = 3 batches of 40 ids, billed per id by default
        var perCall = Plan([new SnapshotQuotaConsumer()], facts, view: View(("quota.cost.players", "PerCall"))).Consumers[0];
        Assert.Equal(3 + 3, perCall.Normal.Charged);
        var unlinked = Plan([new SnapshotQuotaConsumer()], facts, new SiteSettings { SnapshotLinkedPlayers = false }).Consumers[0];
        Assert.Equal(3 + 100, unlinked.Normal.Charged); // 100 ids = 2 batches of 50
    }

    [Fact]
    public void The_roster_sync_counts_each_chosen_alliance_per_run_and_nothing_while_paused()
    {
        var site = new SiteSettings { GiftRedeemSyncAlliances = ["1:AAA", "1:BBB"], GiftRedeemSyncHours = 12 };
        Assert.Equal(4, Plan([new RosterSyncQuotaConsumer()], site: site).Consumers[0].Normal.Charged);
        Assert.Equal(0, Plan([new RosterSyncQuotaConsumer()], site: site with { RosterSyncPaused = true }).Consumers[0].Normal.Charged);
    }

    [Fact]
    public void Refresh_on_view_follows_what_it_did_and_never_more_than_the_background_cap()
    {
        var facts = Facts() with { BySourceKind = [new(ApiCallSource.AutoRefresh, "player", 3_000, 21_000), new(ApiCallSource.AutoRefresh, "alliance", 1_000, 7_000)] };
        var plan = Plan([new RefreshOnViewQuotaConsumer()], facts, new SiteSettings { BackgroundMaxCallsPerDay = 2_000 }).Consumers[0];
        Assert.Equal(2_000, plan.Normal.Charged, 6);
        Assert.Equal(4_000, plan.ObservedPerDay);
    }

    [Fact]
    public void The_background_lane_is_cut_by_its_cap_and_says_so()
    {
        var a = new Fake("a", [Line(1_500)], tags: [ApiCallSource.HomeJob]);
        var b = new Fake("b", [Line(1_500)], tags: [ApiCallSource.SnapshotJob]);
        var plan = Plan([a, b], site: new SiteSettings { BackgroundMaxCallsPerDay = 2_000 });
        Assert.Equal(3_000, plan.Normal.BackgroundPlanned);
        Assert.Equal(2_000, plan.Normal.Background);
        Assert.True(plan.Normal.BackgroundCapped);
        Assert.Equal(2_500, plan.Normal.Planned);
        Assert.Contains(plan.Normal.Findings, f => f.Key == "Admin.Quota.Finding.BackgroundCap");
    }

    [Fact]
    public void A_feature_outside_the_background_tags_is_counted_on_top_of_the_cap()
    {
        var bg = new Fake("a", [Line(3_000)], tags: [ApiCallSource.HomeJob]);
        var visitorFeature = new Fake("v", [Line(1_000)], tags: [ApiCallSource.Visitor]);
        var plan = Plan([bg, visitorFeature], site: new SiteSettings { BackgroundMaxCallsPerDay = 2_000 });
        Assert.Equal(500 + 2_000 + 1_000, plan.Normal.Planned);
        Assert.Equal(QuotaCalculator.LaneOther, plan.Consumers.Single(c => c.Consumer.FeatureKey == "v").Lane);
    }

    [Fact]
    public void A_crawler_that_takes_what_is_left_is_clipped_to_the_room_the_other_lines_leave()
    {
        var bg = new Fake("home", [Line(1_000)], tags: [ApiCallSource.HomeJob]);
        var crawler = new Fake("crawler", [Line(7_000, fills: true)], tags: [ApiCallSource.Crawler], own: true);
        var plan = Plan([bg, crawler], Facts(background: 7_000));
        var line = plan.Consumers.Single(c => c.Consumer.FeatureKey == "crawler").Normal.Lines[0];
        Assert.True(line.Clipped);
        Assert.Equal(6_000, line.Charged, 6);
        Assert.Equal(500 + 1_000 + 6_000, plan.Normal.Planned, 6);
        Assert.Equal(QuotaVerdict.Over, plan.Normal.Verdict); // 7500 of 10000 is Tight; the lane check says the background room is used up
    }

    [Fact]
    public void A_crawler_with_a_cap_of_its_own_is_counted_as_it_is()
    {
        var crawler = new Fake("crawler", [Line(2_000)], tags: [ApiCallSource.Crawler], own: true);
        var plan = Plan([crawler]);
        Assert.Equal(2_000, plan.Normal.OwnBudget);
        Assert.Equal(QuotaVerdict.Fits, plan.Normal.Verdict);
        Assert.False(plan.Consumers[0].Normal.Lines[0].Clipped);
    }

    [Fact]
    public void A_mighty_only_line_with_no_mighty_key_is_over_and_names_the_feature()
    {
        var plan = Plan([new Fake("ranks", [Line(10, mighty: true)])], Facts(mighty: 0));
        Assert.Equal(QuotaVerdict.Over, plan.Normal.Verdict);
        var finding = Assert.Single(plan.Normal.Findings, f => f.Key == "Admin.Quota.Finding.NeedsMighty");
        Assert.Equal("ranks", finding.FeatureKey);

        var ok = Plan([new Fake("ranks", [Line(10, mighty: true)])], Facts(mighty: 1, mightyBackground: 5_000));
        Assert.Equal(QuotaVerdict.Fits, ok.Normal.Verdict);
        var tight = Plan([new Fake("ranks", [Line(4_000, mighty: true)])], Facts(mighty: 1, mightyBackground: 5_000));
        Assert.Contains(tight.Normal.Findings, f => f.Key == "Admin.Quota.Finding.MightyCapacity");
    }

    [Fact]
    public void A_burst_over_the_per_minute_share_makes_the_plan_tight_even_when_the_day_fits()
    {
        var plan = Plan([new Fake("b", [Line(10, burst: 60)])], Facts(perMinute: 100));
        Assert.Equal(QuotaVerdict.Tight, plan.Normal.Verdict);
        Assert.Contains(plan.Normal.Findings, f => f.Key == "Admin.Quota.Finding.Burst");
        Assert.Equal(QuotaVerdict.Fits, Plan([new Fake("b", [Line(10, burst: 60)])], Facts(perMinute: 100), view: View(("quota.burst_share_percent", 80))).Normal.Verdict);
        Assert.Equal(QuotaVerdict.Fits, Plan([new Fake("b", [Line(10, burst: 50)])], Facts(perMinute: 100)).Normal.Verdict);
    }

    [Fact]
    public void The_visitors_lane_is_the_larger_of_what_was_observed_and_the_floor_and_informational_lines_are_not_added()
    {
        var visitors = new Fake("visitors", [Line(900)], tags: [ApiCallSource.Visitor], info: true);
        var low = Plan([visitors], Facts() with { VisitorCallsPerDay = 100 });
        Assert.Equal(500, low.Normal.Visitors);
        Assert.Equal(500, low.Normal.Planned);
        var high = Plan([visitors], Facts() with { VisitorCallsPerDay = 2_000 }, view: View(("quota.visitor_floor", 100)));
        Assert.Equal(2_000, high.Normal.Visitors);
        Assert.Equal(2_000, high.Normal.Planned);
    }

    [Fact]
    public void The_peak_day_decides_the_worst_verdict()
    {
        var consumer = new Fake("k", [], byScenario: s => [Line(s == QuotaScenario.NormalDay ? 100 : 9_000)]);
        var plan = Plan([consumer]);
        Assert.Equal(QuotaVerdict.Fits, plan.Normal.Verdict);
        Assert.Equal(QuotaVerdict.Over, plan.KvkPrep.Verdict);
        Assert.Same(plan.KvkPrep, plan.Worst);
    }

    [Fact]
    public void An_estimate_that_throws_counts_as_zero_and_is_reported_not_raised()
    {
        var plan = Plan([new Throws(), new Fake("a", [Line(100)])]);
        Assert.Equal(600, plan.Normal.Planned);
        Assert.Contains(plan.Normal.Findings, f => f.Key == "Admin.Quota.Finding.EstimateFailed" && f.FeatureKey == "throws");
        Assert.Equal(QuotaVerdict.Tight, plan.Normal.Verdict);
    }

    [Fact]
    public void Lanes_are_told_apart_by_tag_and_flag()
    {
        Assert.Equal(QuotaCalculator.LaneBackground, QuotaCalculator.LaneOf(new HomeRefreshQuotaConsumer()));
        Assert.Equal(QuotaCalculator.LaneBackground, QuotaCalculator.LaneOf(new RosterSyncQuotaConsumer()));
        Assert.Equal(QuotaCalculator.LaneOwn, QuotaCalculator.LaneOf(new Kingshot_Utils.Crawler.CrawlerQuotaConsumer()));
        Assert.Equal(QuotaCalculator.LaneInfo, QuotaCalculator.LaneOf(new VisitorsQuotaConsumer()));
    }

    [Fact]
    public void The_crawler_consumer_scales_with_the_keys_or_uses_its_own_daily_cap()
    {
        var site = new SiteSettings { CrawlerEnabled = true, CrawlerAutoScale = true, CrawlerMaxCallsPerDay = 1_234, CrawlerPlayerDetails = true };
        var crawler = new Kingshot_Utils.Crawler.CrawlerQuotaConsumer();
        var auto = Plan([crawler], Facts(background: 8_000), site).Consumers[0];
        Assert.Equal(8_000, auto.Normal.Charged, 6); // the budget is in billed requests: a list of players takes 50 of them
        Assert.True(auto.Normal.Lines.Sum(l => l.Line.CallsPerDay) < 8_000);
        Assert.All(auto.Normal.Lines, l => Assert.True(l.Line.FillsRemaining));
        var capped = Plan([crawler], Facts(background: 8_000), site with { CrawlerAutoScale = false }).Consumers[0];
        Assert.Equal(1_234, capped.Normal.Charged, 6);
        Assert.All(capped.Normal.Lines, l => Assert.False(l.Line.FillsRemaining));
    }

    [Fact]
    public void Without_history_the_crawler_plans_player_lists_only_when_it_fetches_players()
    {
        var crawler = new Kingshot_Utils.Crawler.CrawlerQuotaConsumer();
        string?[] Kinds(SiteSettings site) => [.. Plan([crawler], Facts(background: 8_000), site).Consumers[0].Normal.Lines.Select(l => l.Line.CostKind)];

        Assert.DoesNotContain("players", Kinds(new SiteSettings { CrawlerEnabled = true })); // the shipped settings: player boards, no details
        var withDetails = Kinds(new SiteSettings { CrawlerEnabled = true, CrawlerPlayerDetails = true, CrawlerTopPlayers = false });
        Assert.Contains("players", withDetails);
        Assert.DoesNotContain("player", withDetails); // never one at a time
    }

    [Fact]
    public void The_background_cap_counts_requests_before_they_are_turned_into_quota_units()
    {
        // 2 requests of 50 units each against a cap of 50 requests: the cap does not bite, all 100 units count.
        var batch = new Fake("snap", [Line(2, "players", units: 50)], tags: [ApiCallSource.SnapshotJob]);
        var plan = Plan([batch], site: new SiteSettings { BackgroundMaxCallsPerDay = 50 });
        Assert.Equal(100, plan.Normal.Background, 6);
        Assert.False(plan.Normal.BackgroundCapped);
        // 200 requests against the same cap: a quarter of them run, so a quarter of the units.
        var many = Plan([new Fake("snap", [Line(200, "players", units: 50)], tags: [ApiCallSource.SnapshotJob])], site: new SiteSettings { BackgroundMaxCallsPerDay = 50 });
        Assert.Equal(2_500, many.Normal.Background, 6);
        Assert.True(many.Normal.BackgroundCapped);
    }

    [Fact]
    public void An_estimate_from_observed_api_only_calls_gets_no_second_website_discount()
    {
        var facts = Facts() with { Observed = new Dictionary<string, ObservedCost> { ["player"] = new(0, 0, 0.5, 200, 0, 0) } };
        var api = new QuotaLine("GET /x", "", "Admin.Quota.Freq.OnceADay", 100, CostClass.Charged, 1, false, "player", ApiOnly: true);
        Assert.Equal(100, Plan([new Fake("a", [api])], facts).Consumers[0].Normal.Charged);
        Assert.Equal(50, Plan([new Fake("a", [api with { ApiOnly = false }])], facts).Consumers[0].Normal.Charged);
    }

    [Fact]
    public void The_data_source_cost_is_spread_over_the_days_and_the_daily_capacity()
    {
        var view = View(("quota.data_source_cost_amount", 30m), ("quota.data_source_cost_currency", "usd"), ("quota.cost_days_per_month", 30));
        var plan = Plan([new Fake("a", [Line(1)])], Facts(daily: 10_000), view: view);
        Assert.NotNull(plan.DataSource);
        Assert.Equal(30m, plan.DataSource!.Monthly);
        Assert.Equal("USD", plan.DataSource.Currency);
        Assert.Equal(1m, plan.DataSource.PerDay);
        Assert.Equal(0.0001m, plan.DataSource.PerCall);
    }

    [Fact]
    public void A_call_of_quota_costs_a_fraction_of_a_cent_at_realistic_scale_and_is_not_rounded_to_zero()
    {
        var view = View(("quota.data_source_cost_amount", 30m), ("quota.cost_days_per_month", 30));
        var cost = Plan([new Fake("a", [Line(1)])], Facts(daily: 50_000), view: view).DataSource;
        Assert.NotNull(cost);
        Assert.Equal(0.00002m, cost!.PerCall);
        Assert.True(cost.PerCall > 0);
    }

    [Fact]
    public void The_data_source_cost_is_not_set_by_default_and_has_no_per_call_figure_without_capacity()
    {
        var unset = Plan([new Fake("a", [Line(1)])], Facts(daily: 10_000)).DataSource;
        Assert.NotNull(unset);
        Assert.Equal(0m, unset!.Monthly);
        Assert.Equal("USD", unset.Currency);
        Assert.Equal(0m, unset.PerDay);

        var noCapacity = Plan([new Fake("a", [Line(1)])], Facts(daily: 0), view: View(("quota.data_source_cost_amount", 30m))).DataSource;
        Assert.NotNull(noCapacity);
        Assert.Null(noCapacity!.PerCall);
        Assert.Equal(1m, noCapacity.PerDay);
    }
}

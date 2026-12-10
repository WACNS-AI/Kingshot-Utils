using System.Globalization;
using System.Text.RegularExpressions;
using Kingshot_Utils.Features.Home;
using Kingshot_Utils.Features.Insights;
using Kingshot_Utils.Features.Me;
using Kingshot_Utils.Features.Quota;
using Kingshot_Utils.Localization;
using Kingshot_Utils.Localization.Audit;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Features.History;
using Microsoft.Extensions.Localization;
using Kingshot_Utils.Tests.Infrastructure;

namespace Kingshot_Utils.Tests.Home;

/// <summary>Home's new frame (S9-a), the parts that need no database: the mode choice, My player, the ring, the verdict text, the settings and the quota lines.</summary>
public class MyCommandUnitTests
{
    // ---------------------------------------------------------------- the mode matrix --

    private static HomeModeInputs Inputs(
        bool signedIn = false,
        bool owner = false,
        bool open = false,
        bool governor = false,
        bool kingdom = false,
        bool signedOutOn = true
    ) => new(signedIn, owner, open, governor, kingdom, signedOutOn);

    [Theory]
    [InlineData(true, false, true, true, true, HomeMode.Command)]
    [InlineData(true, false, true, true, false, HomeMode.Command)]
    [InlineData(true, false, true, false, true, HomeMode.FirstRun)]
    [InlineData(true, false, true, false, false, HomeMode.FirstRun)]
    [InlineData(true, true, true, false, false, HomeMode.NotConfigured)]
    [InlineData(true, true, true, false, true, HomeMode.FirstRun)]
    [InlineData(true, true, true, true, false, HomeMode.Command)]
    // Signed in but gated out of the personal page (hidden, needs verification, role or plan): the kingdom briefing, or Welcome with no kingdom.
    [InlineData(true, false, false, true, true, HomeMode.KingdomBriefing)]
    [InlineData(true, false, false, false, false, HomeMode.Welcome)]
    public void A_signed_in_visitor_gets_the_mode_the_gate_and_the_link_allow(bool signedIn, bool owner, bool open, bool governor, bool kingdom, HomeMode expected) =>
        Assert.Equal(expected, HomeModePicker.Pick(Inputs(signedIn, owner, open, governor, kingdom)));

    [Theory]
    [InlineData(true, true, HomeMode.KingdomBriefing)] // the site's or a remembered kingdom, the switch on
    [InlineData(true, false, HomeMode.Welcome)] // the switch off: Welcome
    [InlineData(false, true, HomeMode.Welcome)] // no kingdom known at all
    [InlineData(false, false, HomeMode.Welcome)]
    public void A_signed_out_visitor_gets_the_kingdom_briefing_only_when_a_kingdom_is_known_and_the_switch_is_on(bool kingdom, bool switchOn, HomeMode expected) =>
        Assert.Equal(expected, HomeModePicker.Pick(Inputs(kingdom: kingdom, signedOutOn: switchOn)));

    // ---------------------------------------------------------------- My player --

    private static MeContext Me(MeGovernor? governor, AllianceRole role = AllianceRole.R4, string? tag = "NVA", bool stale = false) =>
        MeContext.Anonymous with
        {
            Visitor = MeVisitor.User,
            UserId = 7,
            DisplayName = "Sable Rook",
            Governor = governor,
            Alliance = tag is null ? null : new MeAlliance(5, 241, tag, "Nova"),
            Role = role,
            DataStale = stale,
        };

    private static readonly MyPlayerOptions Options = new(2, true, 10);

    private static SeriesInsight Power(long latest, long? d7, long? d30, RelLabel? rel = null) =>
        new(
            InsightEngine.Power,
            latest,
            d7,
            d30,
            null,
            TrendLabel.Growing,
            Enumerable.Range(0, 7).Select(i => new Point(new DateOnly(2026, 12, 1 + i), latest - (6 - i) * 1000L)).ToList(),
            null,
            rel is null ? null : new KingdomRelative(30, 1, 1, 0, rel.Value)
        );

    private static PlayerInsight Insight(PercentileInsight? pct, AllianceRankInsight? rank = null, InsightStatus status = InsightStatus.Ok, params Verdict[] verdicts) =>
        PlayerInsight.Empty(status) with
        {
            Series = [Power(100_000, 3_400, 10_000, RelLabel.Faster)],
            Percentile = pct,
            AllianceRank = rank,
            Verdicts = verdicts,
            Coverage = new DataCoverage(null, null, 9, 0),
        };

    private static readonly MeGovernor Stored = new("183828662", 11, "Sable Rook", "https://img/x.png", 241, 100_000, 25, false, new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero));

    [Theory]
    [InlineData(3400L, 100_000L, 3.5196)] // delta over the value it grew from: 3400 / 96600
    [InlineData(-5000L, 95_000L, -5.0)]
    public void The_percent_is_the_delta_over_what_it_grew_from(long delta, long latest, double expected) =>
        Assert.Equal(expected, MyPlayerBuilder.Pct(delta, latest)!.Value, 3);

    [Theory]
    [InlineData(null, 100L)]
    [InlineData(5L, null)]
    [InlineData(100L, 100L)] // the base would be zero
    public void An_unknown_number_is_never_invented(long? delta, long? latest) => Assert.Null(MyPlayerBuilder.Pct(delta, latest));

    [Fact]
    public void A_top_player_fills_the_ring_by_their_percentile_and_reads_top()
    {
        var ring = MyPlayerBuilder.RingOf(new PercentileInsight(PercentileBasis.Snapshots, "power", 241, 92.0, 8, true, 180, 200, false), topCutoff: 10)!;
        Assert.Equal(92.0, ring.Value);
        Assert.Equal("8%", ring.Big);
        Assert.Equal("top", ring.Small);
        Assert.True(ring.Top);
        Assert.Equal((8, 241), (ring.Number, ring.Kid));
    }

    [Fact]
    public void Past_the_cutoff_the_ring_reads_above_with_the_percentile_itself()
    {
        var ring = MyPlayerBuilder.RingOf(new PercentileInsight(PercentileBasis.Snapshots, "power", 241, 61.4, 39, false, 180, 200, false), topCutoff: 10)!;
        Assert.False(ring.Top);
        Assert.Equal("61%", ring.Big);
        Assert.Equal("above", ring.Small);
    }

    [Fact]
    public void No_percentile_means_no_ring() => Assert.Null(MyPlayerBuilder.RingOf(new PercentileInsight(PercentileBasis.Board, "power", 241, null, null, false, 100, 200, true), 10));

    [Fact]
    public void My_player_shows_power_trend_alliance_rank_thirty_days_ring_and_at_most_the_verdict_limit()
    {
        var verdicts = Enumerable
            .Range(1, 3)
            .Select(i => VerdictFactory.Create("v" + i, VerdictSeverity.Neutral, "Insight.Rank.Alliance", null, 90 - i))
            .ToArray();
        var vm = MyPlayerBuilder.Build(
            Me(Stored),
            Insight(new PercentileInsight(PercentileBasis.Snapshots, "power", 241, 92.0, 8, true, 180, 200, false), new AllianceRankInsight(7, 98, "NVA"), InsightStatus.Ok, verdicts),
            Options,
            new AdvisorStepVm("Upgrade the Barracks", null)
        );

        Assert.Equal(100_000, vm.Power);
        Assert.Equal(3.5196, vm.Power7dPct!.Value, 3);
        Assert.Equal(11.1111, vm.Pct30!.Value, 3);
        Assert.Equal(RelLabel.Faster, vm.Rel30);
        Assert.Equal((7, 98), (vm.AllianceRank, vm.AllianceCount));
        Assert.NotNull(vm.Ring);
        Assert.Equal(2, vm.Verdicts.Count);
        Assert.Equal(4, vm.RoleRank);
        Assert.Equal("NVA", vm.AllianceTag);
        Assert.Equal("Upgrade the Barracks", vm.Advisor!.NextAction);
        Assert.Equal(7, vm.Spark.Count);
        Assert.False(vm.Stale);
    }

    [Fact]
    public void The_verdict_ring_and_advisor_switches_each_take_their_part_away()
    {
        var pct = new PercentileInsight(PercentileBasis.Snapshots, "power", 241, 92.0, 8, true, 180, 200, false);
        var vm = MyPlayerBuilder.Build(Me(Stored), Insight(pct, null, InsightStatus.Ok, VerdictFactory.Create("a", VerdictSeverity.Good, "Insight.Rank.Alliance")), new MyPlayerOptions(0, false, 10), null);
        Assert.Empty(vm.Verdicts);
        Assert.Null(vm.Ring);
        Assert.Null(vm.Advisor);
    }

    [Fact]
    public void A_player_who_opted_out_shows_nothing_about_them()
    {
        var vm = MyPlayerBuilder.Build(Me(Stored with { OptedOut = true }), Insight(null), Options, new AdvisorStepVm("x", null));
        Assert.True(vm.OptedOut);
        Assert.Null(vm.Name);
        Assert.Null(vm.AvatarUrl);
        Assert.Null(vm.Power);
        Assert.Null(vm.Ring);
        Assert.Empty(vm.Verdicts);
    }

    [Fact]
    public void A_player_we_have_not_read_yet_says_so_and_has_no_tiles()
    {
        var vm = MyPlayerBuilder.Build(Me(new MeGovernor("183828662", null, null, null, null, null, null, false, null), tag: null), null, Options, null);
        Assert.True(vm.NotRead);
        Assert.Null(vm.Power);
        Assert.Null(vm.Ring);
    }

    [Fact]
    public void Thin_history_keeps_the_tiles_and_flags_the_short_history()
    {
        var vm = MyPlayerBuilder.Build(Me(Stored), Insight(null, null, InsightStatus.Thin), Options, null);
        Assert.True(vm.Thin);
        Assert.Equal(9, vm.StoredDays);
        Assert.Equal(100_000, vm.Power);
        Assert.Empty(vm.Verdicts);
    }

    [Fact]
    public void An_unknown_alliance_role_shows_no_rank_letter() =>
        Assert.Equal(0, MyPlayerBuilder.Build(Me(Stored, AllianceRole.Unknown), null, Options, null).RoleRank);

    [Fact]
    public void Old_data_is_marked_stale() => Assert.True(MyPlayerBuilder.Build(Me(Stored, stale: true), null, Options, null).Stale);

    // ---------------------------------------------------------------- verdict text --

    private sealed class TemplateLocalizer(string template) : IStringLocalizer
    {
        public LocalizedString this[string name] => new(name, template);

        public LocalizedString this[string name, params object[] arguments] => new(name, template);

        public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) => [];
    }

    [Fact]
    public void A_verdict_fills_its_named_holes_in_the_visitors_culture()
    {
        var verdict = VerdictFactory.Create(
            "x",
            VerdictSeverity.Good,
            "k",
            new Dictionary<string, object?> { ["pct"] = 1234.56, ["kid"] = 241, ["date"] = new DateOnly(2026, 12, 3), ["tag"] = "NVA" }
        );
        var text = HomeVerdictText.Render(new TemplateLocalizer("{pct}% in K{kid} on {date} for {tag}; {missing}."), verdict, CultureInfo.GetCultureInfo("en"));
        Assert.Equal("1234.6% in K241 on 3 Dec for NVA; .", text);
    }

    private sealed class MapLocalizer(Dictionary<string, string> texts) : IStringLocalizer
    {
        public LocalizedString this[string name] =>
            texts.TryGetValue(name, out var v) ? new(name, v) : new(name, name, resourceNotFound: true);

        public LocalizedString this[string name, params object[] arguments] =>
            new(name, string.Format(CultureInfo.InvariantCulture, this[name].Value, arguments));

        public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) => [];
    }

    [Fact]
    public void A_text_with_named_holes_is_filled_without_the_localizers_own_formatting()
    {
        // The localizer's own formatting would throw on "{days}"; the thin-history line on My player goes through RenderKey for that reason.
        var l = new MapLocalizer(new() { ["Insight.Trend.Unknown"] = "Not enough history yet ({days} days stored)" });
        Assert.Throws<FormatException>(() => l["Insight.Trend.Unknown", "3"]);
        var text = HomeVerdictText.RenderKey(l, "Insight.Trend.Unknown", new Dictionary<string, object?> { ["days"] = 3 }, CultureInfo.GetCultureInfo("en"));
        Assert.Equal("Not enough history yet (3 days stored)", text);
    }

    [Fact]
    public void The_metric_hole_is_written_in_the_visitors_language()
    {
        var l = new MapLocalizer(new() { ["Insight.Pct.Top"] = "Top {top}% of K{kid} by {metric}", ["Insight.Metric.power"] = "القوة" });
        var args = new Dictionary<string, object?> { ["top"] = 8, ["kid"] = 241, ["metric"] = "power" };
        Assert.Equal("Top 8% of K241 by القوة", HomeVerdictText.RenderKey(l, "Insight.Pct.Top", args, CultureInfo.GetCultureInfo("en")));
        args["metric"] = "unknown_metric";
        Assert.Equal("Top 8% of K241 by unknown_metric", HomeVerdictText.RenderKey(l, "Insight.Pct.Top", args, CultureInfo.GetCultureInfo("en")));
    }

    [Theory]
    [InlineData(false, true, true, "percentile")]
    [InlineData(true, false, true, "projection")]
    [InlineData(true, true, false, "anomaly")]
    public void A_verdict_whose_own_insight_gate_is_closed_is_dropped_before_the_count_limit(bool pct, bool proj, bool anom, string dropped)
    {
        Verdict V(string id) => VerdictFactory.Create(id, VerdictSeverity.Neutral, "k", new Dictionary<string, object?>());
        var all = new[] { V("percentile"), V("projection"), V("anomaly"), V("trend") };
        var kept = MyPlayerBuilder.Gated(all, pct, proj, anom).Select(v => v.Id).ToList();
        Assert.DoesNotContain(dropped, kept);
        Assert.Equal(3, kept.Count);
        Assert.Contains("trend", kept);
    }

    [Theory]
    [InlineData(VerdictSeverity.Good, "Home.Sev.Good")]
    [InlineData(VerdictSeverity.Neutral, "Home.Sev.Neutral")]
    [InlineData(VerdictSeverity.Warn, "Home.Sev.Warn")]
    [InlineData(VerdictSeverity.Bad, "Home.Sev.Bad")]
    public void Every_severity_has_words_for_a_screen_reader(VerdictSeverity severity, string key) => Assert.Equal(key, HomeVerdictText.SeverityKey(severity));

    // ---------------------------------------------------------------- settings --

    [Fact]
    public void The_new_home_settings_have_sane_defaults_inside_their_range_and_text_in_both_languages()
    {
        var keys = new[]
        {
            HomeSettings.MeMaxVerdicts.Key,
            HomeSettings.MeShowRing.Key,
            HomeSettings.MeShowAdvisor.Key,
            HomeSettings.FirstRunEnabled.Key,
            HomeSettings.FirstRunNameMatches.Key,
            HomeSettings.FirstRunExpectedLinksPerDay.Key,
            HomeSettings.SignedOutEnabled.Key,
            HomeSettings.SignedOutMaxVerdicts.Key,
            HomeSettings.SignedOutComingUpDays.Key,
        };
        var english = ResxAuditor.ReadCulture(CultureInfo.GetCultureInfo("en"))!;
        var arabic = ResxAuditor.ReadCulture(CultureInfo.GetCultureInfo("ar"))!;
        foreach (var key in keys)
        {
            var def = SettingsCatalog.Find(key);
            Assert.NotNull(def);
            Assert.Equal(HomeSettings.Group, def!.Group);
            foreach (var table in new[] { english, arabic })
            {
                Assert.True(table.ContainsKey(def.LabelKey), key + " label");
                Assert.True(table.ContainsKey(def.HelpKey), key + " help");
            }
        }

        Assert.Equal(2, HomeSettings.MeMaxVerdicts.DefaultOf());
        Assert.Equal(5, HomeSettings.FirstRunNameMatches.DefaultOf());
        Assert.True(HomeSettings.FirstRunEnabled.DefaultOf());
        Assert.True(HomeSettings.SignedOutEnabled.DefaultOf());
    }

    // ---------------------------------------------------------------- quota --

    private static QuotaContext QuotaContextOf() =>
        new(new SiteSettings(), new SettingsView(new Dictionary<string, object>()), QuotaFacts.Empty, QuotaScenario.NormalDay);

    [Fact]
    public void The_home_page_costs_no_game_call_and_says_so()
    {
        var line = Assert.Single(new HomePageQuotaConsumer().Estimate(QuotaContextOf()));
        Assert.Equal(0, line.CallsPerDay);
        Assert.Equal(CostClass.Free, line.Cost);
        Assert.Equal("home.page", new HomePageQuotaConsumer().FeatureKey);
    }

    [Fact]
    public void The_first_run_link_is_one_player_read_per_new_link_and_follows_its_switch_and_estimate()
    {
        var consumer = new HomeFirstRunLinkQuotaConsumer();
        var line = Assert.Single(consumer.Estimate(QuotaContextOf()));
        Assert.Equal("home.first-run-link", consumer.FeatureKey);
        Assert.Equal(HomeSettings.FirstRunEnabled.Key, consumer.EnabledSettingKey);
        Assert.Equal(HomeSettings.FirstRunExpectedLinksPerDay.DefaultOf(), line.CallsPerDay);
        Assert.Equal("player", line.CostKind);
        Assert.Equal(CostClass.Charged, line.Cost);
    }

    [Fact]
    public void The_quota_labels_exist_in_both_languages()
    {
        var english = ResxAuditor.ReadCulture(CultureInfo.GetCultureInfo("en"))!;
        var arabic = ResxAuditor.ReadCulture(CultureInfo.GetCultureInfo("ar"))!;
        foreach (var consumer in new IQuotaConsumer[] { new HomePageQuotaConsumer(), new HomeFirstRunLinkQuotaConsumer() })
        {
            Assert.True(english.ContainsKey(consumer.LabelKey));
            Assert.True(arabic.ContainsKey(consumer.LabelKey));
            foreach (var line in consumer.Estimate(QuotaContextOf()))
            {
                Assert.True(english.ContainsKey(line.Frequency));
                Assert.True(arabic.ContainsKey(line.Frequency));
            }
        }
    }

    [Fact]
    public void The_dashboard_feature_is_listed_for_signed_in_visitors_with_its_names()
    {
        var def = Kingshot_Utils.Features.Access.FeatureCatalog.Find(MeFeatures.Dashboard);
        Assert.NotNull(def);
        Assert.Equal("signed-in", def!.Audience);
        var english = ResxAuditor.ReadCulture(CultureInfo.GetCultureInfo("en"))!;
        Assert.True(english.ContainsKey("Feature.me.dashboard.Name"));
        Assert.True(english.ContainsKey("Feature.me.dashboard.Description"));
    }
}

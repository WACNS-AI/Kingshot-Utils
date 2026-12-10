using System.Globalization;
using Kingshot_Utils.Components;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Features.Home;
using Kingshot_Utils.Features.Insights;
using Kingshot_Utils.Features.Kvk;
using Kingshot_Utils.Features.Me;
using Kingshot_Utils.Features.Schedule;
using Kingshot_Utils.Localization.Audit;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Insights;
using Microsoft.Extensions.Localization;

namespace Kingshot_Utils.Tests.Home;

/// <summary>Home's briefing (S9-b), the parts that need no database: the ranking, the sources, the hero wording and the settings.</summary>
public class BriefingTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 6, 19, 47, 0, TimeSpan.Zero);
    private static readonly BriefingRules Rules = BriefingRules.Default;

    private static KBriefCardVm Card(string title = "t") => new("/x", null, "top", title, null, "go");

    private static BriefCandidate Cand(string key, BriefKind kind, DateTimeOffset? deadline, bool live = false, bool personal = false, string? schedule = null) =>
        new(key, kind, deadline, live, personal, schedule, Card(key));

    // ---------------------------------------------------------------- the worked example (spec 6.3) --

    private static IReadOnlyList<BriefCandidate> MockupCandidates() =>
    [
        Cand("kvk:241:7:3", BriefKind.Kvk, Now.AddHours(4.2), live: true, schedule: "kvk:241:7:3"),
        Cand("lineup:evt:812", BriefKind.Lineup, Now.AddMinutes(13), personal: true, schedule: "evt:812"),
        Cand("codes", BriefKind.Codes, Now.AddHours(2).AddMinutes(40), personal: true),
        Cand("signup:evt:815", BriefKind.Signup, Now.AddHours(5), schedule: "evt:815"),
        // The same items again as plain events: removed by de-duplication.
        Cand("event:evt:815", BriefKind.Event, Now.AddHours(1.7), schedule: "evt:815"),
        Cand("event:evt:812", BriefKind.Event, Now.AddMinutes(13), schedule: "evt:812"),
    ];

    [Fact]
    public void The_mockup_ranks_kvk_lineup_codes_signup_with_the_scores_of_the_spec()
    {
        var ranked = BriefingRanker.Rank(MockupCandidates(), Rules, Now);
        Assert.Equal(["kvk:241:7:3", "lineup:evt:812", "codes", "signup:evt:815"], ranked.Select(c => c.Key));
        Assert.Equal(225.0, BriefingRanker.Score(ranked[0], Rules, Now)!.Value, 1);
        Assert.Equal(199.1, BriefingRanker.Score(ranked[1], Rules, Now)!.Value, 1);
        Assert.Equal(171.8, BriefingRanker.Score(ranked[2], Rules, Now)!.Value, 1);
        Assert.Equal(113.75, BriefingRanker.Score(ranked[3], Rules, Now)!.Value, 0.06);
    }

    [Fact]
    public void A_schedule_item_with_my_lineup_gives_no_signup_or_event_card_and_one_with_a_signup_gives_no_event_card()
    {
        var all = new[]
        {
            Cand("lineup:evt:1", BriefKind.Lineup, Now.AddHours(1), personal: true, schedule: "evt:1"),
            Cand("signup:evt:1", BriefKind.Signup, Now.AddHours(1), schedule: "evt:1"),
            Cand("event:evt:1", BriefKind.Event, Now.AddHours(1), schedule: "evt:1"),
            Cand("signup:evt:2", BriefKind.Signup, Now.AddHours(1), schedule: "evt:2"),
            Cand("event:evt:2", BriefKind.Event, Now.AddHours(1), schedule: "evt:2"),
            Cand("event:evt:3", BriefKind.Event, Now.AddHours(1), schedule: "evt:3"),
        };
        var rows = BriefingRanker.Explain(all, Rules with { MaxCards = 8, MaxPerKind = 4 }, Now);
        Assert.Equal(["event:evt:3", "lineup:evt:1", "signup:evt:2"], rows.Where(r => r.Kept).Select(r => r.Candidate.Key).OrderBy(k => k, StringComparer.Ordinal));
        Assert.Equal(BriefingRanker.OutcomeDuplicate, rows.Single(r => r.Candidate.Key == "signup:evt:1").Outcome);
        Assert.Equal(BriefingRanker.OutcomeDuplicate, rows.Single(r => r.Candidate.Key == "event:evt:2").Outcome);
    }

    // ---------------------------------------------------------------- each rule of the score --

    [Fact]
    public void A_live_item_takes_the_live_urgency_whatever_its_deadline()
    {
        var c = Cand("e", BriefKind.Event, Now.AddHours(100), live: true);
        Assert.Equal(50 * 2.5, BriefingRanker.Score(c, Rules, Now)!.Value, 6);
    }

    [Fact]
    public void An_item_with_no_deadline_has_urgency_one()
    {
        var c = Cand("c", BriefKind.Codes, null, personal: true);
        Assert.Equal(70 * 1.25, BriefingRanker.Score(c, Rules, Now)!.Value, 6);
    }

    [Fact]
    public void A_deadline_that_has_passed_or_lies_beyond_the_horizon_drops_the_card()
    {
        Assert.Null(BriefingRanker.Score(Cand("a", BriefKind.Signup, Now.AddMinutes(-1)), Rules, Now));
        Assert.Null(BriefingRanker.Score(Cand("b", BriefKind.Signup, Now.AddHours(48.1)), Rules, Now));
        Assert.NotNull(BriefingRanker.Score(Cand("c", BriefKind.Signup, Now.AddHours(47.9)), Rules, Now));
    }

    [Fact]
    public void A_deadline_right_now_has_the_full_boost_and_one_at_the_horizon_has_none()
    {
        Assert.Equal(60 * 2.0, BriefingRanker.Score(Cand("n", BriefKind.Signup, Now), Rules, Now)!.Value, 6);
        Assert.Equal(60 * 1.0, BriefingRanker.Score(Cand("h", BriefKind.Signup, Now.AddHours(48)), Rules, Now)!.Value, 6);
    }

    [Fact]
    public void A_weight_of_zero_turns_the_kind_off()
    {
        var weights = Rules.Weight.ToDictionary(p => p.Key, p => p.Value);
        weights[BriefKind.Codes] = 0;
        var rules = Rules with { Weight = weights };
        Assert.Null(BriefingRanker.Score(Cand("codes", BriefKind.Codes, null, personal: true), rules, Now));
        Assert.Equal(BriefingRanker.OutcomeOff, BriefingRanker.Explain([Cand("codes", BriefKind.Codes, null)], rules, Now).Single().Outcome);
    }

    [Fact]
    public void A_score_under_the_minimum_is_dropped()
    {
        // Verify is 25 x 1.25 = 31.25: shown at the default floor of 20, dropped at 40.
        var verify = Cand("verify", BriefKind.Verify, null, personal: true);
        Assert.Equal(31.25, BriefingRanker.Score(verify, Rules, Now)!.Value, 6);
        Assert.Null(BriefingRanker.Score(verify, Rules with { MinScore = 40 }, Now));
    }

    [Fact]
    public void Only_max_cards_are_kept_and_no_more_than_max_per_kind_of_one_kind()
    {
        var all = Enumerable
            .Range(1, 5)
            .Select(i => Cand("event:" + i, BriefKind.Event, Now.AddHours(i)))
            .Append(Cand("codes", BriefKind.Codes, null, personal: true))
            .ToList();
        var rows = BriefingRanker.Explain(all, Rules with { MaxCards = 4, MaxPerKind = 2 }, Now);
        Assert.Equal(["event:1", "codes", "event:2"], rows.Where(r => r.Kept).Select(r => r.Candidate.Key));
        Assert.Equal(BriefingRanker.OutcomeKindCap, rows.Single(r => r.Candidate.Key == "event:3").Outcome);
        Assert.All(rows.Where(r => !r.Kept), r => Assert.False(r.Kept));
        Assert.Equal(2, BriefingRanker.Rank(all, Rules with { MaxCards = 2 }, Now).Count);
    }

    [Fact]
    public void Equal_scores_break_on_the_sooner_deadline_then_the_kind_order_then_the_key()
    {
        // Same kind and the same score (no deadline): the key decides.
        var tie = BriefingRanker.Rank([Cand("b", BriefKind.Event, null), Cand("a", BriefKind.Event, null)], Rules, Now);
        Assert.Equal(["a", "b"], tie.Select(c => c.Key));

        // Two kinds at the same score: the kind order decides, and the owner can swap it.
        var weights = Rules.Weight.ToDictionary(p => p.Key, p => p.Value);
        weights[BriefKind.Signup] = 50;
        var even = Rules with { Weight = weights };
        var pair = new[] { Cand("e", BriefKind.Event, null), Cand("s", BriefKind.Signup, null) };
        Assert.Equal(["s", "e"], BriefingRanker.Rank(pair, even, Now).Select(c => c.Key));
        var swapped = even with { KindOrder = [BriefKind.Event, BriefKind.Signup] };
        Assert.Equal(["e", "s"], BriefingRanker.Rank(pair, swapped, Now).Select(c => c.Key));

        // A deadline-less card sorts after one with a deadline when the scores are equal.
        var flat = Rules with { UrgencyBoost = 0 };
        var withDeadline = Cand("w", BriefKind.Event, Now.AddHours(3));
        var without = Cand("n", BriefKind.Event, null);
        Assert.Equal(["w", "n"], BriefingRanker.Rank([without, withDeadline], flat, Now).Select(c => c.Key));
    }

    [Fact]
    public void A_personal_card_gets_the_personal_lift()
    {
        var plain = BriefingRanker.Score(Cand("a", BriefKind.Codes, null), Rules, Now)!.Value;
        var mine = BriefingRanker.Score(Cand("b", BriefKind.Codes, null, personal: true), Rules, Now)!.Value;
        Assert.Equal(1.25, mine / plain, 6);
    }

    // ---------------------------------------------------------------- rules from the settings --

    [Fact]
    public async Task The_catalog_defaults_load_as_the_default_rules_and_every_number_follows_its_setting()
    {
        var settings = new TestSettings();
        var loaded = await BriefingService.LoadRulesAsync(settings, CancellationToken.None);
        Assert.Equal(BriefingRules.Default.Weight, loaded.Weight);
        Assert.Equal(BriefingRules.Default.HorizonHours.Where(p => p.Key != BriefKind.Verify), loaded.HorizonHours.Where(p => p.Key != BriefKind.Verify));
        Assert.Equal(20, loaded.MinScore);
        Assert.Equal(4, loaded.MaxCards);
        Assert.Equal(2, loaded.MaxPerKind);
        Assert.Equal(2.5, loaded.LiveUrgency);
        Assert.Equal(1.0, loaded.UrgencyBoost);
        Assert.Equal(1.25, loaded.PersonalMultiplier);
        Assert.Equal(Enum.GetValues<BriefKind>(), loaded.KindOrder);

        settings.Overrides[HomeSettings.BriefWeight[BriefKind.Codes].Key] = 0m;
        settings.Overrides[HomeSettings.BriefMaxCards.Key] = 2;
        var changed = await BriefingService.LoadRulesAsync(settings, CancellationToken.None);
        Assert.Equal(0, changed.Weight[BriefKind.Codes]);
        Assert.Equal(2, changed.MaxCards);
    }

    [Fact]
    public void The_kind_order_skips_unknown_names_and_appends_the_kinds_left_out()
    {
        var order = BriefingService.ParseKindOrder(["event", "nonsense", "kvk", "event"]);
        Assert.Equal([BriefKind.Event, BriefKind.Kvk, BriefKind.Lineup, BriefKind.Codes, BriefKind.Signup, BriefKind.Target, BriefKind.Verify], order);
    }

    [Fact]
    public void Every_brief_and_greeting_setting_is_in_range_by_default_and_has_text_in_both_languages()
    {
        var keys = HomeSettings
            .Definitions.Where(d => d.Key.StartsWith("home.brief.", StringComparison.Ordinal) || d.Key.StartsWith("home.greeting.", StringComparison.Ordinal))
            .ToList();
        // enabled, max cards, per kind, min score, live urgency, boost, personal, kind order, pill hours, 7 weights, 6 horizons, greeting (4)
        Assert.Equal(9 + 7 + 6 + 4, keys.Count);
        var english = ResxAuditor.ReadCulture(CultureInfo.GetCultureInfo("en"))!;
        var arabic = ResxAuditor.ReadCulture(CultureInfo.GetCultureInfo("ar"))!;
        foreach (var def in keys)
        {
            Assert.Equal(HomeSettings.Group, def.Group);
            Assert.Equal(def, SettingsCatalog.Find(def.Key));
            Assert.True(english.ContainsKey(def.LabelKey) && english.ContainsKey(def.HelpKey), def.Key);
            Assert.True(arabic.ContainsKey(def.LabelKey) && arabic.ContainsKey(def.HelpKey), def.Key);
            if (def.Default is int i && def.Min is { } min && def.Max is { } max)
                Assert.InRange(i, (int)min, (int)max);
            if (def.Default is decimal d && def.Min is { } dmin && def.Max is { } dmax)
                Assert.InRange((double)d, dmin, dmax);
        }
    }

    // ---------------------------------------------------------------- greeting hours --

    [Theory]
    [InlineData(4, "Evening")]
    [InlineData(5, "Morning")]
    [InlineData(11, "Morning")]
    [InlineData(12, "Afternoon")]
    [InlineData(17, "Afternoon")]
    [InlineData(18, "Evening")]
    [InlineData(23, "Evening")]
    public void The_greeting_follows_the_local_hour(int hour, string expected) => Assert.Equal(expected, GreetingHours.Default.PartOf(hour));

    [Fact]
    public void Hours_that_do_not_rise_fall_back_to_the_defaults()
    {
        Assert.Equal(new GreetingHours(6, 13, 20), GreetingHours.Of(6, 13, 20));
        Assert.Equal(GreetingHours.Default, GreetingHours.Of(12, 12, 18));
        Assert.Equal(GreetingHours.Default, GreetingHours.Of(5, 18, 12));
    }

    [Fact]
    public void The_local_hour_follows_the_visitors_zone_and_an_unknown_zone_means_utc()
    {
        var me = MeContext.Anonymous with { TimeZoneId = "Asia/Riyadh" };
        Assert.Equal(22, BriefingText.LocalHour(Now, me));
        Assert.Equal(19, BriefingText.LocalHour(Now, me with { TimeZoneId = "No/Such_Zone" }));
        Assert.Equal("22:47", BriefingText.Local(Now, me));
        Assert.Equal("19:47", BriefingText.Utc(Now));
    }

    // ---------------------------------------------------------------- wording --

    /// <summary>The real English text of the resource file, so a source's sentence is tested as the visitor reads it.</summary>
    private sealed class EnglishLocalizer : IStringLocalizer<SharedResource>
    {
        private static readonly IReadOnlyDictionary<string, string> Table = ResxAuditor.ReadCulture(CultureInfo.GetCultureInfo("en"))!;

        public LocalizedString this[string name] => Get(name, []);

        public LocalizedString this[string name, params object[] arguments] => Get(name, arguments);

        private static LocalizedString Get(string name, object[] args) =>
            Table.TryGetValue(name, out var text)
                ? new LocalizedString(name, string.Format(CultureInfo.InvariantCulture, text, args), false)
                : new LocalizedString(name, name, true);

        public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) => [];
    }

    private static readonly IStringLocalizer<SharedResource> L = new EnglishLocalizer();

    [Theory]
    [InlineData(0, "now")]
    [InlineData(13, "13 min")]
    [InlineData(300, "5 h")]
    [InlineData(160, "2 h 40 min")]
    [InlineData(252, "4 h 12 min")]
    [InlineData(3 * 24 * 60, "3 d")]
    public void A_span_reads_as_minutes_hours_or_days(int minutes, string expected) => Assert.Equal(expected, BriefingText.Relative(L, TimeSpan.FromMinutes(minutes)));

    [Fact]
    public void Seconds_round_up_to_the_next_minute()
    {
        Assert.Equal("1 min", BriefingText.Relative(L, TimeSpan.FromSeconds(1)));
        Assert.Equal("now", BriefingText.Relative(L, TimeSpan.FromSeconds(-30)));
    }

    // ---------------------------------------------------------------- sources --

    private sealed class FakeAccess(params string[] hidden) : IAccessService
    {
        public Task<FeatureGate> GateAsync(string featureKey, CancellationToken ct = default) =>
            Task.FromResult<FeatureGate>(hidden.Contains(featureKey) ? new FeatureGate.Hidden() : new FeatureGate.Allowed());

        public async Task<bool> CanAsync(string featureKey, CancellationToken ct = default) => await GateAsync(featureKey, ct) is FeatureGate.Allowed;
    }

    private static BriefingContext Context(KvkVm? kvk = null, Kingshot_Utils.Features.GiftCodes.GiftCardVm? gift = null, IReadOnlyList<BriefAlert>? alerts = null, MeContext? me = null) =>
        new(
            me ?? MeContext.Anonymous with { Visitor = MeVisitor.User, UserId = 7, Level = VerificationLevel.Verified },
            Now,
            new ScheduleResult([], false, new Dictionary<ScheduleKind, DateTimeOffset?>()),
            kvk,
            [],
            gift,
            alerts ?? [],
            Rules
        );

    private static KvkDayVm Day(int day, KvkDayStatus status, long? home = null, long? opp = null, string? begin = null, string? end = null, string? theme = null, KvkDayOutcome outcome = KvkDayOutcome.None) =>
        new(day, day == 1 ? "I" : day == 2 ? "II" : "III", status, home, opp, null, outcome, begin, end, theme);

    private static KvkVm Kvk(IReadOnlyList<KvkDayVm> days, KvkVerdictVm? verdict = null) =>
        new()
        {
            Kid = 241,
            Season = 7,
            Days = days,
            ScoresAvailable = true,
            Verdict = verdict ?? KvkVerdictVm.Empty,
        };

    [Fact]
    public async Task A_live_kvk_day_with_a_need_says_the_theme_and_the_points_and_is_live_until_its_end()
    {
        var need = VerdictFactory.Create(KvkVerdictBuilder.NeedId, VerdictSeverity.Warn, "Kvk.Verdict.Need", new Dictionary<string, object?> { ["points"] = 2_100_000L }, 70);
        var kvk = Kvk(
            [
                Day(1, KvkDayStatus.Ended, outcome: KvkDayOutcome.Win),
                Day(2, KvkDayStatus.Ended, outcome: KvkDayOutcome.Win),
                Day(3, KvkDayStatus.InProgress, 10, 20, end: Now.AddHours(4).AddMinutes(12).ToString("o", CultureInfo.InvariantCulture), theme: "Kvk.Theme.Research"),
            ],
            new KvkVerdictVm([need], false, null)
        );
        var c = Assert.Single(await new KvkBriefingSource(L).GetAsync(Context(kvk), default));
        Assert.True(c.Live);
        Assert.Equal(BriefKind.Kvk, c.Kind);
        Assert.Equal("kvk:241:7:3", c.Key);
        Assert.Equal("kvk:241:7:3", c.ScheduleKey);
        Assert.Equal(Now.AddHours(4).AddMinutes(12), c.DeadlineUtc);
        Assert.Equal("Research day: we need +2.1M to win today", c.Card.Title);
        Assert.Equal("We lead 2–0 · ends in 4 h 12 min", c.Card.Meta);
        Assert.Equal("/kvk/241", c.Card.Href);
        Assert.Equal("battle", c.Card.Tone);
    }

    [Fact]
    public async Task A_live_day_without_scores_says_it_is_live_and_a_day_soon_says_when_it_starts()
    {
        var live = Kvk([Day(1, KvkDayStatus.InProgress, end: Now.AddHours(3).ToString("o", CultureInfo.InvariantCulture))]);
        var c = Assert.Single(await new KvkBriefingSource(L).GetAsync(Context(live), default));
        Assert.Equal("KvK prep day I is live", c.Card.Title);
        Assert.Equal("Ends in 3 h", c.Card.Meta);

        var soon = Kvk([Day(1, KvkDayStatus.Soon, begin: Now.AddHours(2).ToString("o", CultureInfo.InvariantCulture))]);
        var n = Assert.Single(await new KvkBriefingSource(L).GetAsync(Context(soon), default));
        Assert.False(n.Live);
        Assert.Equal("Prep day I starts in 2 h", n.Card.Title);
        Assert.Equal("First prep day", n.Card.Meta);
        Assert.Equal(Now.AddHours(2), n.DeadlineUtc);
    }

    [Fact]
    public async Task No_stored_matchup_a_bye_or_no_days_gives_no_kvk_card()
    {
        var source = new KvkBriefingSource(L);
        Assert.Empty(await source.GetAsync(Context(null), default));
        Assert.Empty(await source.GetAsync(Context(Kvk([])), default));
        Assert.Empty(await source.GetAsync(Context(Kvk([Day(1, KvkDayStatus.InProgress)]) with { Bye = true }), default));
        Assert.Empty(await source.GetAsync(Context(Kvk([Day(1, KvkDayStatus.Ended)])), default));
    }

    private static Kingshot_Utils.Features.GiftCodes.GiftCardVm Gift(
        Kingshot_Utils.Features.GiftCodes.GiftPanelState state = Kingshot_Utils.Features.GiftCodes.GiftPanelState.Registered,
        int toClaim = 2,
        DateTimeOffset? expiry = null,
        bool allowed = true,
        bool runActive = false
    ) =>
        new(
            state,
            "123",
            "Sable",
            toClaim,
            0,
            new Kingshot_Utils.Features.GiftCodes.GiftCodeHead("KS2026", null, null),
            expiry,
            new ActionVm("Claim all", "/home/claim", allowed, [], Kingshot_Utils.Features.Eligibility.EligibilityStep.None),
            runActive ? new Kingshot_Utils.Features.GiftCodes.ClaimRunVm(1, "running", true, 0, 2, null) : null
        )
        {
            ToClaim = toClaim,
        };

    [Fact]
    public async Task Unclaimed_codes_make_one_personal_card_that_expires_with_the_soonest_code()
    {
        var gift = Gift(expiry: Now.AddHours(2).AddMinutes(40));
        var c = Assert.Single(await new CodesBriefingSource(new FakeAccess(), L).GetAsync(Context(gift: gift), default));
        Assert.True(c.Personal);
        Assert.Equal("codes", c.Key);
        Assert.Equal("2 new codes to claim", c.Card.Title);
        Assert.Equal("One expires in 2 h 40 min", c.Card.Meta);
        Assert.Equal("Claim all (2)", c.Card.ActionLabel);
        Assert.Equal("/#gift-card", c.Card.Href);
        Assert.Equal(Now.AddHours(2).AddMinutes(40), c.DeadlineUtc);
    }

    [Fact]
    public void A_name_or_code_is_isolated_so_it_keeps_its_order_in_an_Arabic_sentence() =>
        Assert.Equal("\u2068Sable Rook 7\u2069", BriefingText.Isolate("Sable Rook 7"));

    [Fact]
    public async Task One_code_reads_in_the_singular_with_no_expiry_it_names_the_newest_and_a_refused_claim_opens_the_codes_page()
    {
        var c = Assert.Single(await new CodesBriefingSource(new FakeAccess(), L).GetAsync(Context(gift: Gift(toClaim: 1, allowed: false)), default));
        Assert.Equal("1 new code to claim", c.Card.Title);
        Assert.Equal("Newest: \u2068KS2026\u2069", c.Card.Meta);
        Assert.Equal("Open gift codes", c.Card.ActionLabel);
        Assert.Null(c.DeadlineUtc);
    }

    [Fact]
    public async Task Codes_give_no_card_with_nothing_to_claim_no_registered_player_a_running_claim_or_the_list_hidden()
    {
        var source = new CodesBriefingSource(new FakeAccess(), L);
        Assert.Empty(await source.GetAsync(Context(gift: Gift(toClaim: 0)), default));
        Assert.Empty(await source.GetAsync(Context(gift: Gift(Kingshot_Utils.Features.GiftCodes.GiftPanelState.NotRegistered)), default));
        Assert.Empty(await source.GetAsync(Context(gift: Gift(runActive: true)), default));
        Assert.Empty(await source.GetAsync(Context(gift: null), default));
        Assert.Empty(await new CodesBriefingSource(new FakeAccess("giftcodes.list"), L).GetAsync(Context(gift: Gift()), default));
    }

    [Fact]
    public async Task The_verify_card_shows_only_for_a_linked_unverified_player_who_has_codes_waiting()
    {
        var source = new VerifyBriefingSource(L);
        var linked = MeContext.Anonymous with { Visitor = MeVisitor.User, UserId = 7, Level = VerificationLevel.Linked };
        var c = Assert.Single(await source.GetAsync(Context(gift: Gift(), me: linked), default));
        Assert.Equal("Verify your player to claim all codes at once", c.Card.Title);
        Assert.Equal("/account/verify", c.Card.Href);
        Assert.Equal(BriefKind.Verify, c.Kind);
        Assert.Empty(await source.GetAsync(Context(gift: Gift(toClaim: 0), me: linked), default));
        Assert.Empty(await source.GetAsync(Context(gift: Gift()), default)); // verified
    }

    [Fact]
    public async Task Only_anomaly_alerts_become_target_cards_and_each_leaves_after_the_horizon()
    {
        var alerts = new[]
        {
            new BriefAlert("a1", Now.AddHours(-2), "Thane Corvo: power fell 12%", "/players/9", true),
            new BriefAlert("a2", Now.AddHours(-1), "Someone renamed", "/players/10", false),
        };
        var source = new TargetBriefingSource(new FakeAccess(), L);
        var c = Assert.Single(await source.GetAsync(Context(alerts: alerts), default));
        Assert.Equal("target:a1", c.Key);
        Assert.Equal("Thane Corvo: power fell 12%", c.Card.Title);
        Assert.Equal("2 h ago", c.Card.Meta);
        Assert.Equal(Now.AddHours(-2).AddHours(24), c.DeadlineUtc);
        Assert.Empty(await source.GetAsync(Context(alerts: []), default));
        Assert.Empty(await new TargetBriefingSource(new FakeAccess("insights.anomalies"), L).GetAsync(Context(alerts: alerts), default));
    }

    private static ScheduleItem Item(string key, ScheduleKind kind, ScheduleState state, DateTime start, DateTime? end = null) =>
        new(key, kind, [], "Swordland", null, null, start, end, state, ScheduleConfidence.Confirmed, 241, null, null, null, false, null, null);

    [Fact]
    public async Task Game_owner_and_bear_hunt_items_become_event_cards_and_kvk_days_and_the_reset_do_not()
    {
        var start = Now.UtcDateTime.AddHours(1);
        var ctx = Context() with
        {
            Schedule = new ScheduleResult(
                [
                    Item("api:241:swordland:1", ScheduleKind.ApiEvent, ScheduleState.Upcoming, start),
                    Item("hunt:5", ScheduleKind.BearHunt, ScheduleState.Live, Now.UtcDateTime.AddMinutes(-5), Now.UtcDateTime.AddMinutes(25)),
                    Item("kvk:241:7:3", ScheduleKind.KvkDay, ScheduleState.Live, Now.UtcDateTime.AddHours(-1)),
                    Item("reset:20261207", ScheduleKind.DailyReset, ScheduleState.Upcoming, Now.UtcDateTime.AddHours(4)),
                ],
                false,
                new Dictionary<ScheduleKind, DateTimeOffset?>()
            ),
        };
        var cards = await new EventBriefingSource(new FakeAccess(), L).GetAsync(ctx, default);
        Assert.Equal(2, cards.Count);
        var upcoming = cards.Single(c => !c.Live);
        Assert.Equal("Swordland starts in 1 h", upcoming.Card.Title);
        Assert.Equal("Swordland · 20:47 UTC", upcoming.Card.TopLine);
        Assert.Equal("api:241:swordland:1", upcoming.ScheduleKey);
        var live = cards.Single(c => c.Live);
        Assert.Equal("Swordland is live", live.Card.Title);
        Assert.Equal(new DateTimeOffset(Now.UtcDateTime.AddMinutes(25), TimeSpan.Zero), live.DeadlineUtc);
        Assert.Empty(await new EventBriefingSource(new FakeAccess("events.calendar"), L).GetAsync(ctx, default));
    }

    // ---------------------------------------------------------------- the resource text --

    [Fact]
    public void Every_briefing_text_exists_in_both_languages_with_the_same_holes_and_all_plural_forms()
    {
        var english = ResxAuditor.ReadCulture(CultureInfo.GetCultureInfo("en"))!;
        var arabic = ResxAuditor.ReadCulture(CultureInfo.GetCultureInfo("ar"))!;
        var keys = english.Keys.Where(k => k.StartsWith("Home.Brief.", StringComparison.Ordinal) || k.StartsWith("Admin.Brief.", StringComparison.Ordinal)).ToList();
        Assert.True(keys.Count > 90);
        foreach (var key in keys)
        {
            Assert.True(arabic.ContainsKey(key), key);
            Assert.NotEqual(english[key], "");
        }

        foreach (var family in new[] { "Home.Brief.Lead.Count", "Home.Brief.Codes.Title" })
            foreach (var suffix in new[] { "One", "Two", "Few", "Many", "Other" })
                Assert.True(english.ContainsKey(family + "." + suffix) && arabic.ContainsKey(family + "." + suffix), family + suffix);

        // The outcome of every explanation has a name in the admin panel.
        foreach (var outcome in new[] { BriefingRanker.OutcomeKept, BriefingRanker.OutcomeOff, BriefingRanker.OutcomePast, BriefingRanker.OutcomeFar, BriefingRanker.OutcomeLow, BriefingRanker.OutcomeDuplicate, BriefingRanker.OutcomeCut, BriefingRanker.OutcomeKindCap })
            Assert.True(english.ContainsKey("Admin.Brief.Outcome." + outcome), outcome);
        foreach (var kind in Enum.GetValues<BriefKind>())
            Assert.True(english.ContainsKey("Admin.Brief.Kind." + HomeSettings.Name(kind)), kind.ToString());
    }

    [Theory]
    [InlineData(true, 3, 10, false, true)]
    [InlineData(true, 10, 10, false, false)]
    [InlineData(true, 10, 10, true, true)]
    [InlineData(true, 50, null, false, true)]
    [InlineData(false, 0, 10, true, false)]
    public void A_join_card_needs_open_signups_and_a_place_or_a_waitlist(bool open, int inCount, int? cap, bool waitlist, bool expected) =>
        Assert.Equal(expected, SignupBriefingSource.CanJoin(new SignupSummary(1, inCount, 0, cap, open, waitlist, null, null)));

    [Fact]
    public void No_summary_means_no_join_card() => Assert.False(SignupBriefingSource.CanJoin(null));
}

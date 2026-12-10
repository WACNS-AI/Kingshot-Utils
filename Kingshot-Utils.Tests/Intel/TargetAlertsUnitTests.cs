using System.Globalization;
using Kingshot_Utils.Features.Intel.Changes;
using Kingshot_Utils.Features.Intel.Targets;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Kingshot_Utils.Tests.Intel;

/// <summary>Target alerts (S4-k): the rules, the roster cap, the words and the settings, all without a database. The matcher's SQL and the page are covered by the database tests in CI.</summary>
public class TargetAlertRulesTests
{
    private const decimal DefaultPct = 5m;
    private const long MinPower = 500_000;

    private static AlertTarget Player(long uid = 7, decimal? pct = null, int mask = 0) =>
        new(1, 10, TargetKind.Player, "183828662", uid, null, null, pct, mask);

    private static AlertTarget Alliance(long aid = 9, decimal? pct = null, int mask = 0) =>
        new(2, 10, TargetKind.Alliance, "1241/NAM", null, aid, 1241, pct, mask);

    private static AlertTarget Kingdom(int kid = 1241, decimal? pct = null, int mask = 0) =>
        new(3, 10, TargetKind.Kingdom, "1241", null, null, kid, pct, mask);

    private static ChangeEventRow PlayerEvent(
        string kind,
        long uid = 7,
        decimal? pct = null,
        long? delta = null,
        string? from = null,
        string? to = null
    ) =>
        new()
        {
            Id = 1,
            EntityKind = ChangeKinds.Player,
            EntityId = uid,
            Kind = kind,
            Pct = pct,
            Delta = delta,
            ValueFrom = from,
            ValueTo = to,
        };

    private static ChangeEventRow AllianceEvent(string kind, long aid = 9, decimal? pct = null, long? delta = null) =>
        new()
        {
            Id = 2,
            EntityKind = ChangeKinds.Alliance,
            EntityId = aid,
            Kind = kind,
            Pct = pct,
            Delta = delta,
            SubjectUid = 55,
        };

    private static int Eval(AlertTarget t, ChangeEventRow e) => TargetAlertRules.Evaluate(t, e, DefaultPct, MinPower);

    [Fact]
    public void A_power_move_needs_both_the_percent_and_the_amount()
    {
        Assert.Equal(TargetAlertKinds.PowerMove, Eval(Player(), PlayerEvent(ChangeKinds.PowerUp, pct: 5.0m, delta: 600_000)));
        Assert.Equal(TargetAlertKinds.PowerMove, Eval(Player(), PlayerEvent(ChangeKinds.PowerDown, pct: -9m, delta: -2_000_000)));
        Assert.Equal(0, Eval(Player(), PlayerEvent(ChangeKinds.PowerUp, pct: 4.99m, delta: 600_000)));
        Assert.Equal(0, Eval(Player(), PlayerEvent(ChangeKinds.PowerUp, pct: 8m, delta: 499_999)));
    }

    [Fact]
    public void A_members_own_percent_replaces_the_default()
    {
        var change = PlayerEvent(ChangeKinds.PowerUp, pct: 3m, delta: 900_000);
        Assert.Equal(0, Eval(Player(), change));
        Assert.Equal(TargetAlertKinds.PowerMove, Eval(Player(pct: 2m), change));
        Assert.Equal(0, Eval(Player(pct: 20m), PlayerEvent(ChangeKinds.PowerUp, pct: 12m, delta: 9_000_000)));
    }

    [Fact]
    public void A_change_of_another_player_is_not_an_alert()
    {
        Assert.Equal(0, Eval(Player(uid: 7), PlayerEvent(ChangeKinds.Rename, uid: 8, from: "a", to: "b")));
        Assert.Equal(0, Eval(new AlertTarget(1, 10, TargetKind.Player, "1", null, null, null, null, 0), PlayerEvent(ChangeKinds.Rename)));
    }

    [Theory]
    [InlineData(ChangeKinds.AllianceJoin, TargetAlertKinds.AllianceMove)]
    [InlineData(ChangeKinds.AllianceLeave, TargetAlertKinds.AllianceMove)]
    [InlineData(ChangeKinds.AllianceMove, TargetAlertKinds.AllianceMove)]
    [InlineData(ChangeKinds.Transfer, TargetAlertKinds.Transfer)]
    [InlineData(ChangeKinds.Rename, TargetAlertKinds.Rename)]
    [InlineData(ChangeKinds.TcUp, TargetAlertKinds.TownCenter)]
    [InlineData(ChangeKinds.KillsJump, 0)]
    [InlineData(ChangeKinds.MovedCity, 0)]
    public void Each_player_change_maps_to_its_alert_kind(string eventKind, int expected) =>
        Assert.Equal(expected, Eval(Player(), PlayerEvent(eventKind, from: "1", to: "2")));

    [Fact]
    public void The_mask_limits_the_kinds_and_zero_means_all()
    {
        var rename = PlayerEvent(ChangeKinds.Rename, from: "a", to: "b");
        Assert.Equal(TargetAlertKinds.Rename, Eval(Player(mask: 0), rename));
        Assert.Equal(TargetAlertKinds.Rename, Eval(Player(mask: TargetAlertKinds.Rename | TargetAlertKinds.Transfer), rename));
        Assert.Equal(0, Eval(Player(mask: TargetAlertKinds.PowerMove), rename));
    }

    [Fact]
    public void A_transfer_reaches_kingdom_targets_of_either_side_and_nobody_elses()
    {
        var transfer = PlayerEvent(ChangeKinds.Transfer, uid: 99, from: "1241", to: "1300");
        Assert.Equal(TargetAlertKinds.Transfer, Eval(Kingdom(1241), transfer));
        Assert.Equal(TargetAlertKinds.Transfer, Eval(Kingdom(1300), transfer));
        Assert.Equal(0, Eval(Kingdom(1500), transfer));
        Assert.Equal(0, Eval(Kingdom(1241), PlayerEvent(ChangeKinds.Rename, uid: 99, from: "1241", to: "1300")));
        Assert.Equal(0, Eval(Alliance(), transfer));
    }

    [Fact]
    public void Alliance_changes_reach_alliance_targets_by_aid()
    {
        Assert.Equal(TargetAlertKinds.Roster, Eval(Alliance(), AllianceEvent(ChangeKinds.MemberJoined)));
        Assert.Equal(TargetAlertKinds.Roster, Eval(Alliance(), AllianceEvent(ChangeKinds.MemberLeft)));
        Assert.Equal(TargetAlertKinds.Rename, Eval(Alliance(), AllianceEvent(ChangeKinds.AllianceRenamed)));
        Assert.Equal(0, Eval(Alliance(aid: 4), AllianceEvent(ChangeKinds.MemberJoined)));
        Assert.Equal(0, Eval(Alliance(), AllianceEvent(ChangeKinds.MemberPromoted)));
        Assert.Equal(0, Eval(Player(uid: 9), AllianceEvent(ChangeKinds.MemberJoined)));
    }

    [Fact]
    public void An_alliance_swing_uses_the_members_percent_only_when_they_set_one()
    {
        var swing = AllianceEvent(ChangeKinds.PowerSwing, pct: 3.5m, delta: 9_000_000);
        Assert.Equal(TargetAlertKinds.PowerSwing, Eval(Alliance(), swing)); // the site default (5) does not hide what the detector found
        Assert.Equal(TargetAlertKinds.PowerSwing, Eval(Alliance(pct: 3m), swing));
        Assert.Equal(0, Eval(Alliance(pct: 4m), swing));
    }

    [Fact]
    public void A_kingdom_power_move_follows_the_percent_and_the_mask()
    {
        Assert.Equal(TargetAlertKinds.PowerSwing, TargetAlertRules.EvaluateKingdomMove(Kingdom(), -5.0m, DefaultPct));
        Assert.Equal(0, TargetAlertRules.EvaluateKingdomMove(Kingdom(), 4.9m, DefaultPct));
        Assert.Equal(TargetAlertKinds.PowerSwing, TargetAlertRules.EvaluateKingdomMove(Kingdom(pct: 1m), 1.2m, DefaultPct));
        Assert.Equal(0, TargetAlertRules.EvaluateKingdomMove(Kingdom(mask: TargetAlertKinds.Transfer), 40m, DefaultPct));
        Assert.Equal(0, TargetAlertRules.EvaluateKingdomMove(Player(), 40m, DefaultPct));
    }

    [Fact]
    public void Percent_is_the_change_over_the_previous_to_two_decimals()
    {
        Assert.Equal(10m, TargetAlertRules.Pct(1_000, 1_100));
        Assert.Equal(-33.33m, TargetAlertRules.Pct(300, 200));
        Assert.Null(TargetAlertRules.Pct(0, 5));
    }

    [Theory]
    [InlineData("", true, null)]
    [InlineData("  ", true, null)]
    [InlineData("7.5", true, 7.5)]
    [InlineData("7,5%", true, 7.5)]
    [InlineData("1", true, 1.0)]
    [InlineData("100", true, 100.0)]
    [InlineData("0.5", false, null)]
    [InlineData("101", false, null)]
    [InlineData("abc", false, null)]
    [InlineData("-5", false, null)]
    [InlineData("\u0667\u066B\u0665\u066A", true, 7.5)]
    [InlineData("\u06F1\u06F2", true, 12.0)]
    public void A_typed_percent_is_blank_or_inside_the_site_range(string typed, bool ok, double? value)
    {
        var (gotOk, got) = TargetAlertRules.ParsePct(typed, 1m, 100m);
        Assert.Equal(ok, gotOk);
        Assert.Equal(value is null ? null : (decimal)value, got);
    }
}

public class TargetAlertKindMaskTests
{
    [Fact]
    public void Ticking_every_kind_or_none_stores_all_kinds()
    {
        Assert.Equal(0, TargetAlertKinds.MaskOf(TargetKind.Player, TargetAlertKinds.For(TargetKind.Player)));
        Assert.Equal(0, TargetAlertKinds.MaskOf(TargetKind.Player, []));
    }

    [Fact]
    public void Some_kinds_are_stored_as_their_bits_and_foreign_bits_are_ignored()
    {
        Assert.Equal(
            TargetAlertKinds.PowerMove | TargetAlertKinds.Rename,
            TargetAlertKinds.MaskOf(TargetKind.Player, [TargetAlertKinds.PowerMove, TargetAlertKinds.Rename, TargetAlertKinds.Roster, 999])
        );
        Assert.Equal(TargetAlertKinds.Roster, TargetAlertKinds.MaskOf(TargetKind.Alliance, [TargetAlertKinds.Roster]));
    }

    [Fact]
    public void Every_kind_has_a_name_resource_in_both_languages()
    {
        Assert.All(TargetAlertKinds.All, bit => Assert.False(L.Value[TargetAlertKinds.NameKey(bit)].ResourceNotFound));
    }

    private static readonly Lazy<IStringLocalizer> L = new(() => TargetAlertTextTests.Localizer);
}

public class TargetAlertDigestTests
{
    private static ChangeEventVm Roster(long id, DateOnly day) =>
        new(id, ChangeKinds.Alliance, 9, 55, ChangeKinds.MemberJoined, day, null, null, null, null, 1, null);

    private static TargetAlert Alert(long id, long target, ChangeEventVm? change, int kind = TargetAlertKinds.Roster) =>
        new(
            id,
            target,
            DateTimeOffset.UnixEpoch.AddMinutes(id),
            null,
            TargetKind.Alliance,
            "1241/NAM",
            "NAM",
            kind,
            change,
            null,
            null,
            null,
            1
        );

    [Fact]
    public void Roster_alerts_past_the_daily_cap_become_one_summary_line()
    {
        var day = new DateOnly(2026, 12, 9);
        var alerts = Enumerable.Range(1, 5).Reverse().Select(i => Alert(i, 2, Roster(i, day))).ToList(); // newest first
        var lines = TargetAlertDigest.Build(alerts, 2);
        Assert.Equal(3, lines.Count);
        Assert.Equal([5L, 4L], lines.Take(2).Select(l => l.Alert.Id));
        Assert.True(lines[2].IsSummary);
        Assert.Equal(3, lines[2].More);
    }

    [Fact]
    public void The_cap_is_per_alliance_and_per_day_and_leaves_other_alerts_alone()
    {
        var d1 = new DateOnly(2026, 12, 9);
        var d2 = new DateOnly(2026, 12, 8);
        var power = Alert(
            20,
            2,
            new ChangeEventVm(20, ChangeKinds.Alliance, 9, 0, ChangeKinds.PowerSwing, d1, null, null, 5, 4m, 1, null),
            TargetAlertKinds.PowerSwing
        );
        var alerts = new List<TargetAlert>
        {
            Alert(9, 2, Roster(9, d1)),
            power,
            Alert(8, 2, Roster(8, d1)),
            Alert(7, 3, Roster(7, d1)),
            Alert(6, 2, Roster(6, d2)),
            Alert(5, 2, Roster(5, d1)),
        };
        var lines = TargetAlertDigest.Build(alerts, 2);
        Assert.Equal(6, lines.Count); // only alliance 2 on d1 is cut: one row over, replaced by one summary
        Assert.Single(lines, l => l.IsSummary);
        Assert.Contains(lines, l => l.Alert.Id == 20 && !l.IsSummary);
        Assert.DoesNotContain(lines, l => l.Alert.Id == 5 && !l.IsSummary);
    }

    [Fact]
    public void Under_the_cap_nothing_changes()
    {
        var day = new DateOnly(2026, 12, 9);
        var alerts = Enumerable.Range(1, 3).Select(i => Alert(i, 2, Roster(i, day))).ToList();
        Assert.Equal(3, TargetAlertDigest.Build(alerts, 10).Count);
    }

    [Fact]
    public void The_panel_limit_applies_after_the_roster_alerts_are_summed_up()
    {
        var day = new DateOnly(2026, 12, 9);
        var alerts = Enumerable.Range(1, 100).Reverse().Select(i => Alert(i, 2, Roster(i, day))).ToList();
        var lines = TargetAlertDigest.Limit(TargetAlertDigest.Build(alerts, 10), 10);
        Assert.Equal(11, lines.Count); // ten rows and the summary that follows them
        Assert.True(lines[10].IsSummary);
        Assert.Equal(90, lines[10].More);
    }

    [Fact]
    public void The_limit_keeps_other_targets_alerts_after_the_summed_up_roster_alerts()
    {
        var day = new DateOnly(2026, 12, 9);
        var alerts = Enumerable.Range(10, 30).Reverse().Select(i => Alert(i, 2, Roster(i, day))).ToList();
        alerts.Add(Alert(1, 3, null, TargetAlertKinds.PowerSwing));
        var lines = TargetAlertDigest.Limit(TargetAlertDigest.Build(alerts, 5), 7);
        Assert.Equal(7, lines.Count);
        Assert.Contains(lines, l => l.Alert.Id == 1);
    }

    [Fact]
    public void A_kingdom_move_with_no_change_row_is_never_cut()
    {
        var alerts = Enumerable.Range(1, 4).Select(i => Alert(i, 2, null, TargetAlertKinds.PowerSwing)).ToList();
        Assert.Equal(4, TargetAlertDigest.Build(alerts, 1).Count);
    }
}

public class TargetAlertTextTests
{
    public static readonly IStringLocalizer Localizer = new ResourceManagerStringLocalizerFactory(
        Options.Create(new LocalizationOptions { ResourcesPath = "Resources" }),
        NullLoggerFactory.Instance
    ).Create(typeof(SharedResource));

    private sealed class Culture : IDisposable
    {
        private readonly CultureInfo _old = CultureInfo.CurrentCulture;
        private readonly CultureInfo _oldUi = CultureInfo.CurrentUICulture;

        public Culture(string name) => CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo(name);

        public void Dispose()
        {
            CultureInfo.CurrentCulture = _old;
            CultureInfo.CurrentUICulture = _oldUi;
        }
    }

    private static string Plain(string s) => s.Replace("\u2066", "").Replace("\u2068", "").Replace("\u2069", "");

    private static TargetAlert Alert(
        string kind,
        string title = "Rustam",
        TargetKind target = TargetKind.Player,
        decimal? pct = null,
        long? delta = null,
        string? from = null,
        string? to = null,
        int severity = 1
    ) =>
        new(
            1,
            2,
            DateTimeOffset.Parse("2026-12-09T10:00:00Z", CultureInfo.InvariantCulture),
            null,
            target,
            "k",
            title,
            TargetAlertKinds.OfEvent(kind),
            new ChangeEventVm(
                5,
                kind.StartsWith("member", StringComparison.Ordinal) || kind is ChangeKinds.PowerSwing or ChangeKinds.AllianceRenamed
                    ? ChangeKinds.Alliance
                    : ChangeKinds.Player,
                7,
                0,
                kind,
                new DateOnly(2026, 12, 9),
                from,
                to,
                delta,
                pct,
                severity,
                null
            ),
            null,
            null,
            null,
            severity
        );

    [Fact]
    public void English_sentences_name_the_target_and_the_numbers()
    {
        using var _ = new Culture("en");
        Assert.Equal(
            "Rustam's power rose by 6.2% (+12M)",
            Plain(TargetAlertText.Sentence(Localizer, Alert(ChangeKinds.PowerUp, pct: 6.2m, delta: 12_000_000)))
        );
        Assert.Equal(
            "Rustam's power fell by 7% (-3M)",
            Plain(TargetAlertText.Sentence(Localizer, Alert(ChangeKinds.PowerDown, pct: -7m, delta: -3_000_000)))
        );
        Assert.Equal("Rustam joined NAM", Plain(TargetAlertText.Sentence(Localizer, Alert(ChangeKinds.AllianceJoin, to: "NAM"))));
        Assert.Equal("Rustam reached Town Center level 31", Plain(TargetAlertText.Sentence(Localizer, Alert(ChangeKinds.TcUp, to: "31"))));
        Assert.Equal(
            "A player moved from kingdom 1241 to kingdom 1300",
            Plain(TargetAlertText.Sentence(Localizer, Alert(ChangeKinds.Transfer, "1241", TargetKind.Kingdom, from: "1241", to: "1300")))
        );
        Assert.Equal(
            "A member joined Wolves",
            Plain(TargetAlertText.Sentence(Localizer, Alert(ChangeKinds.MemberJoined, "Wolves", TargetKind.Alliance)))
        );
    }

    [Fact]
    public void A_kingdom_power_move_with_no_change_row_reads_from_its_own_numbers()
    {
        using var _ = new Culture("en");
        var move = new TargetAlert(
            1,
            2,
            DateTimeOffset.UnixEpoch,
            null,
            TargetKind.Kingdom,
            "1241",
            "Kingdom 1241",
            TargetAlertKinds.PowerSwing,
            null,
            -6.5m,
            -90_000_000,
            1241,
            1
        );
        Assert.Equal("Kingdom 1241's power fell by 6.5% (-90M)", Plain(TargetAlertText.Sentence(Localizer, move)));
        Assert.Equal("down", TargetAlertText.Icon(move));
        Assert.Equal("warn", TargetAlertText.Tone(move));
    }

    [Fact]
    public void Arabic_sentences_exist_for_every_kind_and_keep_their_names_isolated()
    {
        using var _ = new Culture("ar");
        foreach (
            var kind in new[]
            {
                ChangeKinds.PowerUp,
                ChangeKinds.PowerDown,
                ChangeKinds.Rename,
                ChangeKinds.AllianceJoin,
                ChangeKinds.AllianceLeave,
                ChangeKinds.AllianceMove,
                ChangeKinds.Transfer,
                ChangeKinds.TcUp,
                ChangeKinds.MemberJoined,
                ChangeKinds.MemberLeft,
            }
        )
        {
            var text = TargetAlertText.Sentence(Localizer, Alert(kind, pct: 6m, delta: 1_000_000, from: "A", to: "B"));
            Assert.False(string.IsNullOrWhiteSpace(text));
            Assert.DoesNotContain("Targets.Alert", text);
            if (kind is not ChangeKinds.Rename)
                Assert.Contains("\u2068Rustam\u2069", text);
        }
    }

    [Fact]
    public void The_summary_line_counts_the_cut_roster_rows()
    {
        using var _ = new Culture("en");
        var alert = Alert(ChangeKinds.MemberJoined, "Wolves", TargetKind.Alliance);
        Assert.Equal("and 7 more roster changes in Wolves", Plain(TargetAlertText.MoreSentence(Localizer, alert, 7)));
        var row = TargetAlertText.Row(Localizer, new AlertLine(alert, 7));
        Assert.StartsWith("alert-more-", row.Anchor, StringComparison.Ordinal);
    }

    [Fact]
    public void A_rise_is_good_a_fall_or_an_anomaly_asks_for_a_look_and_the_rest_is_neutral()
    {
        Assert.Equal("good", TargetAlertText.Tone(Alert(ChangeKinds.PowerUp, delta: 5)));
        Assert.Equal("warn", TargetAlertText.Tone(Alert(ChangeKinds.PowerDown, delta: -5)));
        Assert.Equal("warn", TargetAlertText.Tone(Alert(ChangeKinds.PowerUp, delta: 5, severity: 2)));
        Assert.Equal("neutral", TargetAlertText.Tone(Alert(ChangeKinds.Rename, from: "a", to: "b")));
        Assert.Equal("name", TargetAlertText.Icon(Alert(ChangeKinds.Rename)));
    }

    [Fact]
    public void Every_alert_setting_has_a_label_and_help_in_both_languages()
    {
        var keys = TargetSettings
            .Definitions.Where(d => d.Key.StartsWith("targets.alert", StringComparison.Ordinal) || d.Key == "targets.tracked_cache_seconds")
            .ToList();
        Assert.True(keys.Count >= 9);
        foreach (var culture in new[] { "en", "ar" })
        {
            using var _ = new Culture(culture);
            Assert.All(
                keys,
                d =>
                {
                    Assert.False(Localizer[d.LabelKey].ResourceNotFound, d.LabelKey);
                    Assert.False(Localizer[d.HelpKey].ResourceNotFound, d.HelpKey);
                }
            );
        }
    }

    [Fact]
    public void The_alert_defaults_are_the_spec_values()
    {
        var byKey = TargetSettings.Definitions.ToDictionary(d => d.Key);
        Assert.Equal(5.0m, byKey["targets.alert_pct_default"].Default);
        Assert.Equal(500_000, byKey["targets.alert_min_power"].Default);
        Assert.Equal(10, byKey["targets.alert_roster_max_per_day"].Default);
        Assert.Equal(30, byKey["targets.alerts_per_user_per_day"].Default);
        Assert.Equal(60, byKey["targets.tracked_cache_seconds"].Default);
    }

    [Fact]
    public void One_setting_sizes_the_alerts_panel_and_the_largest_percent_fits_the_column()
    {
        var byKey = TargetSettings.Definitions.ToDictionary(d => d.Key);
        Assert.True(byKey.ContainsKey("targets.alerts_panel_rows"));
        Assert.False(byKey.ContainsKey("targets.alerts_panel_size"));
        // user_targets.alert_pct is DECIMAL(5,2): 999.99 at most.
        Assert.True((decimal)byKey["targets.alert_pct_max"].Max!.Value <= 999.99m);
        Assert.True((decimal)byKey["targets.alert_pct_min"].Max!.Value <= 999.99m);
        Assert.True((decimal)byKey["targets.alert_pct_default"].Max!.Value <= 999.99m);
    }
}

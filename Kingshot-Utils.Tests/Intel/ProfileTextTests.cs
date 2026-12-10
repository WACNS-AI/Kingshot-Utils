using System.Globalization;
using Kingshot_Utils.Features.Insights;
using Kingshot_Utils.Features.Intel.Changes;
using Kingshot_Utils.Features.Intel.Profile;
using Kingshot_Utils.Features.Intel.Troops;
using Kingshot_Utils.GameData;
using Kingshot_Utils.Localization;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Kingshot_Utils.Tests.Intel;

/// <summary>The words of the profile, built from the real resource files in English and Arabic: change sentences, verdict lines, troop chips and the grouped feed.</summary>
public class ProfileTextTests
{
    private static readonly IStringLocalizer L = new ResourceManagerStringLocalizerFactory(
        Options.Create(new LocalizationOptions { ResourcesPath = "Resources" }),
        NullLoggerFactory.Instance
    ).Create(typeof(SharedResource));

    private sealed class Culture : IDisposable
    {
        private readonly CultureInfo _old = CultureInfo.CurrentCulture;
        private readonly CultureInfo _oldUi = CultureInfo.CurrentUICulture;

        public Culture(string name)
        {
            CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo(name);
        }

        public void Dispose()
        {
            CultureInfo.CurrentCulture = _old;
            CultureInfo.CurrentUICulture = _oldUi;
        }
    }

    /// <summary>The direction isolates the sentences carry, taken out so a test can read the words.</summary>
    private static string Plain(string s) => s.Replace("\u2066", "").Replace("\u2068", "").Replace("\u2069", "");

    private static ChangeEventVm Event(
        string kind,
        string? from = null,
        string? to = null,
        long? delta = null,
        decimal? pct = null,
        int severity = 0,
        long id = 1,
        DateOnly? day = null
    ) => new(id, ChangeKinds.Player, 7, 7, kind, day ?? new DateOnly(2026, 12, 3), from, to, delta, pct, severity, 240);

    [Fact]
    public void Player_change_sentences_read_as_the_spec_words_in_english()
    {
        using var _ = new Culture("en");

        Assert.Equal(
            "Power rose 6.2% (+84M)",
            Plain(ProfileText.PlayerChange(L, Event(ChangeKinds.PowerUp, delta: 84_000_000, pct: 6.2m)))
        );
        Assert.Equal(
            "Power fell 12% (-190M)",
            Plain(ProfileText.PlayerChange(L, Event(ChangeKinds.PowerDown, delta: -190_000_000, pct: -12m)))
        );
        Assert.Equal(
            "Kills rose 14% (+3.1M)",
            Plain(ProfileText.PlayerChange(L, Event(ChangeKinds.KillsJump, delta: 3_100_000, pct: 14m)))
        );
        Assert.Equal("Town Center reached level 25", Plain(ProfileText.PlayerChange(L, Event(ChangeKinds.TcUp, "24", "25", 1))));
        Assert.Equal("Renamed from Old to New", Plain(ProfileText.PlayerChange(L, Event(ChangeKinds.Rename, "Old", "New"))));
        Assert.Equal("Joined [ABC]", Plain(ProfileText.PlayerChange(L, Event(ChangeKinds.AllianceJoin, null, "ABC"))));
        Assert.Equal("Left [ABC]", Plain(ProfileText.PlayerChange(L, Event(ChangeKinds.AllianceLeave, "ABC", null))));
        Assert.Equal("Moved from [ABC] to [XYZ]", Plain(ProfileText.PlayerChange(L, Event(ChangeKinds.AllianceMove, "ABC", "XYZ"))));
        Assert.Equal("Moved to Kingdom 241", Plain(ProfileText.PlayerChange(L, Event(ChangeKinds.Transfer, "240", "241"))));
        Assert.Equal("Moved city", Plain(ProfileText.PlayerChange(L, Event(ChangeKinds.MovedCity))));
    }

    [Fact]
    public void An_anomaly_power_move_adds_the_neutral_cause_hint_and_an_ordinary_one_does_not()
    {
        using var _ = new Culture("en");

        var plain = ProfileText.PlayerChange(L, Event(ChangeKinds.PowerDown, delta: -5, pct: -50m, severity: ChangeKinds.Notable));
        var anomaly = ProfileText.PlayerChange(L, Event(ChangeKinds.PowerDown, delta: -5, pct: -50m, severity: ChangeKinds.Anomaly));

        Assert.StartsWith(plain, anomaly, StringComparison.Ordinal);
        Assert.True(anomaly.Length > plain.Length);
        Assert.Equal("", ProfileText.PlayerChange(L, Event("not_a_kind")));
    }

    [Fact]
    public void Names_and_numbers_are_wrapped_in_direction_isolates_so_an_english_tag_cannot_scramble_an_arabic_line()
    {
        using var _ = new Culture("ar");

        var text = ProfileText.PlayerChange(L, Event(ChangeKinds.AllianceMove, "ABC", "XYZ"));

        Assert.Contains("\u2068ABC\u2069", text, StringComparison.Ordinal);
        Assert.Contains("\u2068XYZ\u2069", text, StringComparison.Ordinal);
        Assert.Contains("[", text, StringComparison.Ordinal);
        Assert.DoesNotContain("{", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_change_kind_the_player_feed_can_hold_has_a_sentence_in_both_languages()
    {
        string[] kinds =
        [
            ChangeKinds.PowerUp,
            ChangeKinds.PowerDown,
            ChangeKinds.KillsJump,
            ChangeKinds.TcUp,
            ChangeKinds.Rename,
            ChangeKinds.AllianceJoin,
            ChangeKinds.AllianceLeave,
            ChangeKinds.AllianceMove,
            ChangeKinds.Transfer,
            ChangeKinds.MovedCity,
        ];
        foreach (var lang in new[] { "en", "ar" })
        {
            using var _ = new Culture(lang);
            foreach (var kind in kinds)
            {
                var text = ProfileText.PlayerChange(L, Event(kind, "A", "B", 5, 1m));
                Assert.False(string.IsNullOrWhiteSpace(text), lang + " " + kind);
                Assert.DoesNotContain("Change.Player", text, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public void The_feed_is_grouped_by_day_newest_first_with_today_and_yesterday_named()
    {
        using var _ = new Culture("en");
        var today = new DateOnly(2026, 12, 10);
        var events = new[]
        {
            Event(ChangeKinds.Rename, "A", "B", id: 3, day: today),
            Event(ChangeKinds.TcUp, "24", "25", id: 2, day: today.AddDays(-1)),
            Event(ChangeKinds.MovedCity, id: 1, day: today.AddDays(-6)),
            Event(ChangeKinds.PowerUp, delta: 1, pct: 1m, id: 4, day: today),
            Event("unknown_kind", id: 5, day: today),
        };

        var groups = ProfileText.FeedGroups(L, events, today);

        Assert.Equal(["Today", "Yesterday", "4 December 2026"], groups.Select(g => g.Heading));
        Assert.Equal(["change-3", "change-4"], groups[0].Rows.Select(r => r.Anchor));
        Assert.Equal("name", groups[0].Rows[0].Icon);
        Assert.Equal("good", groups[0].Rows[1].Tone);
        Assert.Equal("neutral", groups[2].Rows[0].Tone);
    }

    [Fact]
    public void A_verdict_line_fills_its_named_holes_from_the_typed_arguments_and_never_leaves_a_brace()
    {
        using var _ = new Culture("en");
        var verdict = new Verdict(
            "percentile",
            VerdictSeverity.Good,
            "Insight.Pct.Top",
            new Dictionary<string, object?>
            {
                ["top"] = 8,
                ["kid"] = 240,
                ["metric"] = "power",
            },
            1,
            "power"
        );

        Assert.Equal("Top 8% of Kingdom 240 by power", ProfileText.Verdict(L, verdict));

        var missing = verdict with { Args = new Dictionary<string, object?> { ["top"] = 8 } };
        Assert.DoesNotContain("{", ProfileText.Verdict(L, missing), StringComparison.Ordinal);
        Assert.Equal("", ProfileText.Verdict(L, verdict with { TextKey = "No.Such.Key" }));
    }

    [Fact]
    public void A_verdict_line_keeps_a_kingdom_id_without_separators_names_the_metric_in_the_visitors_language_and_drops_a_line_with_a_hole()
    {
        var verdict = new Verdict(
            "percentile",
            VerdictSeverity.Good,
            "Insight.Pct.Top",
            new Dictionary<string, object?>
            {
                ["top"] = 8,
                ["kid"] = 1001,
                ["metric"] = "tc_level",
            },
            1,
            "tc_level"
        );

        using (new Culture("en"))
        {
            Assert.Equal("Top 8% of Kingdom 1001 by town center level", ProfileText.Verdict(L, verdict));
            Assert.Equal(
                "",
                ProfileText.Verdict(
                    L,
                    verdict with
                    {
                        Args = new Dictionary<string, object?> { ["top"] = 8, ["metric"] = "power" },
                    }
                )
            );
        }

        using (new Culture("ar"))
        {
            var text = ProfileText.Verdict(L, verdict);
            Assert.DoesNotContain("tc_level", text, StringComparison.Ordinal);
            Assert.Contains("1001", text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void The_verdict_block_carries_a_trend_chip_and_the_thin_history_note_only_when_they_apply()
    {
        using var _ = new Culture("en");
        var growing = new ProfileExtrasVm { InsightStatus = InsightStatus.Ok, Trend = TrendLabel.Growing };
        var thin = new ProfileExtrasVm { InsightStatus = InsightStatus.Thin, Trend = TrendLabel.Unknown };

        var a = ProfileText.VerdictLines(L, growing);
        var b = ProfileText.VerdictLines(L, thin);

        Assert.Equal(("Growing", "good"), (a.TrendText, a.TrendTone));
        Assert.Null(a.Note);
        Assert.Null(b.TrendText);
        Assert.NotNull(b.Note);
        Assert.Equal("bad", ProfileText.VerdictLines(L, growing with { Trend = TrendLabel.Dropping }).TrendTone);
        Assert.Equal("warn", ProfileText.VerdictLines(L, growing with { Trend = TrendLabel.Stalling }).TrendTone);
    }

    [Fact]
    public void A_troop_chip_names_the_type_tier_and_truegold_level()
    {
        using var _ = new Culture("en");

        Assert.Equal("Infantry T11 · TG3", ProfileText.TroopChip(L, new TroopBadgeVm("infantry", 11, 3)));
        Assert.Equal("Cavalry T9", ProfileText.TroopChip(L, new TroopBadgeVm("cavalry", 9, null)));
        Assert.Equal("Archers TG2", ProfileText.TroopChip(L, new TroopBadgeVm("archer", null, 2)));
    }

    [Fact]
    public void The_office_table_is_seeded_empty_with_an_id_and_a_name_per_language_and_is_the_table_the_setting_names()
    {
        var table = new OfficeGameTableSeeds().Seeds().Single().ToTable();

        Assert.Equal(GameTables.KingdomOffices, table.Slug);
        Assert.Equal("kingdom-offices", table.Slug);
        Assert.Empty(table.Rows);
        Assert.Equal(["id", "name_en", "name_ar"], table.Columns.Select(c => c.Key));
        Assert.True(table.Columns[0].Required);
        Assert.Equal("kingdom-offices", ProfileOptions.From(new Insights.TestSettings()).OfficeTable);
    }
}

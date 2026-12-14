using System.Globalization;
using System.Text.Json;
using Kingshot_Utils.Features.Intel.Changes;
using Kingshot_Utils.Features.Intel.Targets;
using Kingshot_Utils.Features.Quota;
using Kingshot_Utils.Settings;
using Microsoft.Extensions.Time.Testing;

namespace Kingshot_Utils.Tests.Intel;

/// <summary>My targets (S4-h): the rules that need no database and no site. The store, the page and the job are covered by the database tests in CI.</summary>
public class TargetKeysTests
{
    [Theory]
    [InlineData(TargetKind.Player, " 183 828 662 ", "183828662")]
    [InlineData(TargetKind.Player, "١٨٣٨٢٨٦٦٢", "183828662")]
    [InlineData(TargetKind.Kingdom, "1241", "1241")]
    [InlineData(TargetKind.Alliance, "1241/NAM", "1241/NAM")]
    public void A_valid_key_is_stored_in_its_plain_form(TargetKind kind, string typed, string stored) => Assert.Equal(stored, TargetKeys.Normalise(kind, typed)!.Key);

    [Theory]
    [InlineData(TargetKind.Player, "12")]
    [InlineData(TargetKind.Player, "abc")]
    [InlineData(TargetKind.Player, "")]
    [InlineData(TargetKind.Kingdom, "0")]
    [InlineData(TargetKind.Kingdom, "9999999")]
    [InlineData(TargetKind.Alliance, "1241")]
    [InlineData(TargetKind.Alliance, "1241/")]
    [InlineData(TargetKind.Alliance, "x/NAM")]
    public void An_invalid_key_is_refused(TargetKind kind, string typed) => Assert.Null(TargetKeys.Normalise(kind, typed));

    [Fact]
    public void An_alliance_key_keeps_the_tag_exactly_because_tags_are_case_sensitive()
    {
        var t = TargetKeys.Normalise(TargetKind.Alliance, "1241/XyZ")!;
        Assert.Equal(("XyZ", 1241), (t.Tag, t.Kid));
    }

    [Theory]
    [InlineData("player", TargetKind.Player)]
    [InlineData("Alliances", TargetKind.Alliance)]
    [InlineData(" KINGDOM ", TargetKind.Kingdom)]
    public void Kinds_parse_by_name(string text, TargetKind kind) => Assert.Equal(kind, TargetKeys.ParseKind(text));

    [Fact]
    public void An_unknown_kind_does_not_parse() => Assert.Null(TargetKeys.ParseKind("clan"));

    [Fact]
    public void A_note_loses_control_characters_and_folds_spaces()
    {
        Assert.Equal("a b c", TargetKeys.CleanNote("  a\r\nb \t c\u0007 ", 300));
        Assert.Null(TargetKeys.CleanNote("   \n ", 300));
    }

    [Fact]
    public void A_note_is_cut_to_the_limit_and_zero_turns_notes_off()
    {
        Assert.Equal("abcde", TargetKeys.CleanNote("abcdefgh", 5));
        Assert.Null(TargetKeys.CleanNote("abc", 0));
    }

    [Fact]
    public void A_cut_never_splits_a_surrogate_pair()
    {
        var text = "ab" + char.ConvertFromUtf32(0x1F600) + "cd"; // a, b, then a two-char emoji
        Assert.Equal("ab", TargetKeys.CleanNote(text, 3));
        Assert.Equal(("ab", true), TargetKeys.Preview(text, 3));
    }

    [Fact]
    public void A_group_name_is_cut_to_forty() => Assert.Equal(40, TargetKeys.CleanGroupName(new string('g', 100))!.Length);

    [Fact]
    public void A_short_note_has_no_cut() => Assert.Equal(("short", false), TargetKeys.Preview("short", 60));
}

public class TargetSettingsTests
{
    [Fact]
    public void Every_key_is_lower_case_dotted_with_underscores_and_in_the_targets_group()
    {
        Assert.All(
            TargetSettings.Definitions,
            d =>
            {
                Assert.Matches("^targets\\.[a-z0-9_]+$", d.Key);
                Assert.Equal("targets", d.Group);
                Assert.StartsWith("Targets.Setting.", d.LabelKey);
                Assert.StartsWith("Targets.Setting.", d.HelpKey);
            }
        );
    }

    [Fact]
    public void The_defaults_are_the_spec_values()
    {
        var byKey = TargetSettings.Definitions.ToDictionary(d => d.Key);
        Assert.Equal(50, byKey["targets.max_per_user"].Default);
        Assert.Equal(300, byKey["targets.note_max_chars"].Default);
        Assert.Equal(300, byKey["targets.tracked_players_cap"].Default);
        Assert.Equal(40, byKey["targets.tracked_alliances_cap"].Default);
        Assert.Equal(20, byKey["targets.tracked_kingdoms_cap"].Default);
        Assert.Equal(50, byKey["targets.add_many_max"].Default);
        Assert.Equal(30, byKey["targets.dead_after_days"].Default);
        Assert.Equal(30, byKey["targets.alerts_keep_days"].Default);
    }

    [Fact]
    public void The_alerts_panel_size_is_a_setting_that_can_hide_the_panel()
    {
        var def = TargetSettings.Definitions.Single(d => d.Key == "targets.alerts_panel_rows");
        Assert.Equal(10, def.Default);
        Assert.Equal(0, (int)def.Min!.Value);
    }

    [Fact]
    public void The_note_limit_cannot_go_past_the_column()
    {
        var def = TargetSettings.Definitions.Single(d => d.Key == "targets.note_max_chars");
        Assert.Equal(TargetSettings.NoteColumnChars, (int)def.Max!.Value);
    }

    private static JsonElement Plans(string json) => JsonDocument.Parse(json).RootElement.Clone();

    [Fact]
    public void A_plan_can_only_raise_the_cap()
    {
        var map = Plans("{\"supporter\":200,\"small\":10}");
        Assert.Equal(200, TargetSettings.CapFor(50, map, "supporter"));
        Assert.Equal(50, TargetSettings.CapFor(50, map, "small"));
        Assert.Equal(50, TargetSettings.CapFor(50, map, "unknown"));
        Assert.Equal(50, TargetSettings.CapFor(50, map, null));
        Assert.Equal(200, TargetSettings.CapFor(50, map, "SUPPORTER"));
    }

    [Fact]
    public void A_bad_plan_map_gives_the_site_cap() => Assert.Equal(50, TargetSettings.CapFor(50, Plans("[1,2]"), "supporter"));

    [Fact]
    public void The_plan_map_is_validated()
    {
        var def = TargetSettings.Definitions.Single(d => d.Key == "targets.max_per_user_by_plan");
        Assert.Null(def.Validate!(Plans("{\"supporter\":200}")));
        Assert.NotNull(def.Validate(Plans("{\"supporter\":0}")));
        Assert.NotNull(def.Validate(Plans("{\"supporter\":\"x\"}")));
        Assert.NotNull(def.Validate(Plans("[]")));
    }

    [Fact]
    public void Suggested_group_names_show_in_the_readers_language_from_resource_keys_and_as_written_otherwise()
    {
        var names = TargetSettings.SuggestedNames(["res:Targets.Group.Rival", "Friends", "friends", "res:Missing"], key => key == "Targets.Group.Rival" ? "Rival" : null);
        Assert.Equal(["Rival", "Friends", "Missing"], names);
    }
}

public class TargetSelectionAndSortTests
{
    private static TrackedEntity Player(string id, int watchers, DateOnly? last) => new(TargetKind.Player, id, null, null, id, null, null, watchers, last);

    [Fact]
    public void The_most_tracked_come_first_then_the_oldest_stored_with_never_stored_first()
    {
        var picked = TargetSelection.Pick(
            [
                Player("c", 1, new DateOnly(2026, 12, 8)),
                Player("a", 2, new DateOnly(2026, 12, 9)),
                Player("b", 1, null),
                Player("d", 1, new DateOnly(2026, 12, 1)),
            ],
            10
        );
        Assert.Equal(["a", "b", "d", "c"], picked.Select(p => p.Key));
    }

    [Fact]
    public void An_id_never_stored_after_the_grace_days_goes_last_so_made_up_ids_cannot_crowd_out_real_targets()
    {
        var now = new DateTime(2026, 12, 14, 0, 0, 0, DateTimeKind.Utc);
        TrackedEntity Tracked(string id, int watchers, DateOnly? last, int addedDaysAgo) =>
            Player(id, watchers, last) with { FirstTrackedUtc = now.AddDays(-addedDaysAgo) };
        var all = new[]
        {
            Tracked("junk1", 1, null, 30),
            Tracked("junk2", 1, null, 10),
            Tracked("fresh", 1, null, 1), // added yesterday: still read first
            Tracked("real", 1, new DateOnly(2026, 12, 13), 30),
        };

        Assert.Equal(["fresh", "real"], TargetSelection.Pick(all, 2, now, 7).Select(p => p.Key));
        Assert.Equal(["fresh", "real", "junk1", "junk2"], TargetSelection.Pick(all, 10, now, 7).Select(p => p.Key));
        Assert.Equal(["fresh", "junk1", "junk2", "real"], TargetSelection.Pick(all, 10, now, 0).Select(p => p.Key));

        // The watcher count still comes first: a stale target more members track is not pushed behind one fewer members track.
        var crowded = new[] { Tracked("wanted", 3, null, 30), Tracked("stored", 1, new DateOnly(2026, 12, 13), 30) };
        Assert.Equal(["wanted"], TargetSelection.Pick(crowded, 1, now, 7).Select(p => p.Key));
    }

    [Fact]
    public void The_cap_cuts_the_list_and_zero_selects_none()
    {
        var all = Enumerable.Range(1, 5).Select(i => Player(i.ToString(CultureInfo.InvariantCulture), 1, null)).ToList();
        Assert.Equal(2, TargetSelection.Pick(all, 2).Count);
        Assert.Empty(TargetSelection.Pick(all, 0));
    }

    [Fact]
    public void The_order_is_stable_for_equal_entries() =>
        Assert.Equal(["1", "2", "3"], TargetSelection.Pick([Player("3", 1, null), Player("1", 1, null), Player("2", 1, null)], 5).Select(p => p.Key));

    private static TargetSummary Summary(string title, long? power, long? delta, DateOnly? last) =>
        new(1, TargetKind.Player, title, title, null, null, power, delta, null, null, last, null, null, true, null);

    [Fact]
    public void Sorts_put_a_missing_number_last_and_unknown_sorts_mean_added()
    {
        var items = new[] { Summary("b", null, 5, null), Summary("a", 100, null, new DateOnly(2026, 12, 1)), Summary("c", 300, -4, new DateOnly(2026, 12, 5)) };
        Assert.Equal(["c", "a", "b"], TargetSorts.Order(items, TargetSorts.Power, i => i).Select(i => i.Title));
        Assert.Equal(["b", "c", "a"], TargetSorts.Order(items, TargetSorts.Delta, i => i).Select(i => i.Title));
        Assert.Equal(["a", "b", "c"], TargetSorts.Order(items, TargetSorts.Name, i => i).Select(i => i.Title));
        Assert.Equal(["c", "a", "b"], TargetSorts.Order(items, TargetSorts.LastChange, i => i).Select(i => i.Title));
        Assert.Equal(["b", "a", "c"], TargetSorts.Order(items, "nonsense", i => i).Select(i => i.Title));
        Assert.Equal(TargetSorts.Added, TargetSorts.Normalise("nonsense"));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData(5L, "up")]
    [InlineData(-5L, "down")]
    [InlineData(0L, "flat")]
    public void Trend_is_null_without_a_baseline(long? delta, string? trend) => Assert.Equal(trend, TargetSummaries.TrendOf(delta));
}

public class TargetAlertKindsTests
{
    [Theory]
    [InlineData(ChangeKinds.PowerUp, TargetAlertKinds.PowerMove)]
    [InlineData(ChangeKinds.PowerDown, TargetAlertKinds.PowerMove)]
    [InlineData(ChangeKinds.AllianceJoin, TargetAlertKinds.AllianceMove)]
    [InlineData(ChangeKinds.AllianceLeave, TargetAlertKinds.AllianceMove)]
    [InlineData(ChangeKinds.AllianceMove, TargetAlertKinds.AllianceMove)]
    [InlineData(ChangeKinds.Transfer, TargetAlertKinds.Transfer)]
    [InlineData(ChangeKinds.Rename, TargetAlertKinds.Rename)]
    [InlineData(ChangeKinds.AllianceRenamed, TargetAlertKinds.Rename)]
    [InlineData(ChangeKinds.TcUp, TargetAlertKinds.TownCenter)]
    [InlineData(ChangeKinds.MemberJoined, TargetAlertKinds.Roster)]
    [InlineData(ChangeKinds.MemberLeft, TargetAlertKinds.Roster)]
    [InlineData(ChangeKinds.PowerSwing, TargetAlertKinds.PowerSwing)]
    [InlineData(ChangeKinds.KillsJump, 0)]
    [InlineData(ChangeKinds.MovedCity, 0)]
    [InlineData("anything_else", 0)]
    public void An_event_kind_maps_to_its_alert_bit(string eventKind, int bit) => Assert.Equal(bit, TargetAlertKinds.OfEvent(eventKind));

    [Fact]
    public void The_bits_are_distinct_powers_of_two()
    {
        int[] bits = [TargetAlertKinds.PowerMove, TargetAlertKinds.AllianceMove, TargetAlertKinds.Transfer, TargetAlertKinds.Rename, TargetAlertKinds.TownCenter, TargetAlertKinds.Roster, TargetAlertKinds.PowerSwing];
        Assert.Equal(bits.Length, bits.Distinct().Count());
        Assert.All(bits, b => Assert.Equal(1, int.PopCount(b)));
    }
}

public class TargetRateGateTests
{
    private sealed class Limit(int perHour) : ISettings
    {
        public T Current<T>(SettingKey<T> key) => (T)(object)perHour;

        public Task<T> GetAsync<T>(SettingKey<T> key, CancellationToken ct = default) => Task.FromResult(Current(key));

        public Task<SettingResult> SetAsync(string key, string json, string? by, CancellationToken ct = default) => throw new NotSupportedException();

        public Task ResetAsync(string key, string? by, CancellationToken ct = default) => throw new NotSupportedException();

        public Task<IReadOnlyList<SettingState>> ListAsync(string? group, string? query, CancellationToken ct = default) => throw new NotSupportedException();
    }

    [Fact]
    public void A_user_is_held_to_the_limit_in_any_rolling_hour_and_others_are_not_affected()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero));
        var gate = new TargetRateGate(new Limit(3), time);
        Assert.True(gate.TryTake(1));
        Assert.True(gate.TryTake(1));
        Assert.True(gate.TryTake(1));
        Assert.False(gate.TryTake(1));
        Assert.True(gate.TryTake(2));
        time.Advance(TimeSpan.FromMinutes(59));
        Assert.False(gate.TryTake(1));
        time.Advance(TimeSpan.FromMinutes(2));
        Assert.True(gate.TryTake(1));
    }
}

public class TargetsViewHelpersTests
{
    private static TargetAlert Alert(TargetKind kind, string key) =>
        new(1, 2, DateTimeOffset.UnixEpoch, null, kind, key, "T", TargetAlertKinds.PowerSwing, null, 6.5m, 1000, 12, 1);

    [Theory]
    [InlineData(TargetKind.Player, "183828662", "/players/183828662")]
    [InlineData(TargetKind.Kingdom, "1241", "/kingdoms/1241")]
    [InlineData(TargetKind.Alliance, "1241/NAM", "/alliances/1241/NAM")]
    public void An_alert_links_to_its_targets_page(TargetKind kind, string key, string href) => Assert.Equal(href, TargetsViewHelpers.AlertHref(Alert(kind, key)));

    [Fact]
    public void The_migration_creates_the_three_tables_with_the_spec_keys()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Kingshot-Utils.slnx")))
            dir = dir.Parent;
        var sql = File.ReadAllText(Path.Combine(dir!.FullName, "Kingshot-Utils", "Data", "Migrations", "0089_user_targets.sql"));
        Assert.Contains("CREATE TABLE user_target_groups", sql);
        Assert.Contains("CREATE TABLE user_targets", sql);
        Assert.Contains("CREATE TABLE target_alerts", sql);
        Assert.Contains("UNIQUE KEY ux_user_targets (user_id, kind, target_key)", sql);
        Assert.Contains("ON DELETE CASCADE", sql);
        Assert.DoesNotContain("feature_access", sql); // intel.targets starts at its own default, nothing is copied from history.watchlist
    }

    [Fact]
    public void The_quota_consumer_counts_only_members_targets_up_to_the_caps()
    {
        var facts = QuotaFacts.Empty with { TargetPlayers = 500, TargetAlliances = 3, TargetKingdoms = 2 };
        var lines = new TargetsQuotaConsumer().Estimate(new QuotaContext(new SiteSettings(), new SettingsView(new Dictionary<string, object>()), facts, QuotaScenario.NormalDay));
        Assert.Equal(3, lines.Count);
        Assert.Equal(3, lines.Single(l => l.CostKind == "alliance").CallsPerDay);
        Assert.Equal(2, lines.Single(l => l.CostKind == "kingdom").CallsPerDay);
        // 500 tracked players, cap 300, batches of 50: 6 calls.
        Assert.Equal(6, lines.Single(l => l.CostKind == "players").CallsPerDay);
    }

    [Fact]
    public void With_a_home_kingdom_the_kingdom_line_adds_the_home_kingdom_and_its_opponent()
    {
        var facts = QuotaFacts.Empty with { TargetKingdoms = 2 };
        var lines = new TargetsQuotaConsumer().Estimate(
            new QuotaContext(new SiteSettings { HomeKingdomId = 240 }, new SettingsView(new Dictionary<string, object>()), facts, QuotaScenario.NormalDay)
        );
        Assert.Equal(4, lines.Single(l => l.CostKind == "kingdom").CallsPerDay);
    }

    [Fact]
    public void Without_targets_the_consumer_adds_nothing() =>
        Assert.All(new TargetsQuotaConsumer().Estimate(new QuotaContext(new SiteSettings(), new SettingsView(new Dictionary<string, object>()), QuotaFacts.Empty, QuotaScenario.NormalDay)), l => Assert.Equal(0, l.CallsPerDay));
}

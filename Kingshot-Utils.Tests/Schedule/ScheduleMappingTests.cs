using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Features.Schedule;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Tests.Schedule;

/// <summary>The parts of the API-event mapping that need no database: matching, pairing of moved starts, times, settings.</summary>
public class ScheduleMappingTests
{
    private static ScheduleMapping Map(
        string pattern,
        MappingMatchKind kind = MappingMatchKind.Exact,
        string? category = null,
        bool enabled = true,
        long type = 1,
        int? lead = null
    ) => new(0, kind, pattern, category, type, true, false, lead, enabled, 0);

    private static string Key(string name) => ScheduleKeys.NormalizeName(name);

    [Fact]
    public void Exact_ignores_case_and_extra_spaces_on_both_sides()
    {
        var m = Map("  Bear   Hunt ");
        Assert.True(MappingMatcher.Matches(m, Key("bear hunt"), null));
        Assert.True(MappingMatcher.Matches(m, Key("BEAR  HUNT"), null));
        Assert.False(MappingMatcher.Matches(m, Key("Bear Hunt II"), null));
    }

    [Fact]
    public void Contains_matches_part_of_the_name_and_an_empty_pattern_matches_nothing()
    {
        Assert.True(MappingMatcher.Matches(Map("hunt", MappingMatchKind.Contains), Key("Bear Hunt II"), null));
        Assert.False(MappingMatcher.Matches(Map("viking", MappingMatchKind.Contains), Key("Bear Hunt II"), null));
        Assert.False(MappingMatcher.Matches(Map("  ", MappingMatchKind.Contains), Key("Bear Hunt II"), null));
    }

    [Fact]
    public void Regex_runs_on_the_normalized_name_case_insensitively_and_a_broken_pattern_never_throws()
    {
        var m = Map(@"^bear hunt( \d+)?$", MappingMatchKind.Regex);
        Assert.True(MappingMatcher.Matches(m, Key("Bear Hunt 3"), null));
        Assert.True(MappingMatcher.Matches(m, Key("BEAR HUNT"), null));
        Assert.False(MappingMatcher.Matches(m, Key("Bear Hunt X"), null));
        Assert.False(MappingMatcher.Matches(Map("(unclosed", MappingMatchKind.Regex), Key("anything"), null));
    }

    [Fact]
    public void A_runaway_regex_gives_up_instead_of_hanging()
    {
        var evil = Map("^(a+)+$", MappingMatchKind.Regex);
        var name = new string('a', 40) + "!";
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Assert.False(MappingMatcher.Matches(evil, name, null));
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void A_category_filter_must_match_when_set_and_a_disabled_mapping_never_matches()
    {
        var m = Map("bear hunt", category: "Kingdom");
        Assert.True(MappingMatcher.Matches(m, Key("Bear Hunt"), "kingdom"));
        Assert.False(MappingMatcher.Matches(m, Key("Bear Hunt"), "Alliance"));
        Assert.False(MappingMatcher.Matches(m, Key("Bear Hunt"), null));
        Assert.False(MappingMatcher.Matches(Map("bear hunt", enabled: false), Key("Bear Hunt"), null));
    }

    [Fact]
    public void The_first_matching_mapping_in_order_wins()
    {
        var specific = Map("bear hunt", type: 7);
        var broad = Map("hunt", MappingMatchKind.Contains, type: 9);
        Assert.Equal(7, MappingMatcher.First([specific, broad], Key("Bear Hunt"), null)!.EventTypeId);
        Assert.Equal(9, MappingMatcher.First([broad, specific], Key("Bear Hunt"), null)!.EventTypeId);
        Assert.Null(MappingMatcher.First([specific, broad], Key("Swordland"), null));
    }

    [Theory]
    [InlineData(MappingMatchKind.Exact, "Bear Hunt", null)]
    [InlineData(MappingMatchKind.Regex, "^bear.*$", null)]
    [InlineData(MappingMatchKind.Exact, "", "Pattern")]
    [InlineData(MappingMatchKind.Exact, "   ", "Pattern")]
    [InlineData(MappingMatchKind.Exact, ":::", "Pattern")]
    [InlineData(MappingMatchKind.Regex, "(unclosed", "Regex")]
    public void Patterns_are_checked_before_they_are_saved(MappingMatchKind kind, string pattern, string? error) =>
        Assert.Equal(error, MappingMatcher.ValidatePattern(kind, pattern));

    [Fact]
    public void A_pattern_over_the_column_width_is_refused() =>
        Assert.Equal("Pattern", MappingMatcher.ValidatePattern(MappingMatchKind.Exact, new string('a', MappingMatcher.MaxPattern + 1)));

    // ---------------------------------------------------------------- pairing --

    private static readonly DateTime T = new(2026, 12, 10, 18, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void An_exact_start_is_paired_with_its_event_and_a_new_start_with_none()
    {
        var pairs = OccurrencePairing.Pair([T, T.AddDays(1)], [(10, T)], TimeSpan.FromHours(12));
        Assert.Equal([10L, null], pairs);
    }

    [Fact]
    public void A_start_the_game_moved_two_hours_pairs_with_the_event_that_was_there()
    {
        var pairs = OccurrencePairing.Pair([T.AddHours(2)], [(10, T)], TimeSpan.FromHours(12));
        Assert.Equal([10L], pairs);
    }

    [Fact]
    public void A_move_beyond_the_window_is_a_new_event()
    {
        var pairs = OccurrencePairing.Pair([T.AddHours(13)], [(10, T)], TimeSpan.FromHours(12));
        Assert.Equal([(long?)null], pairs);
    }

    [Fact]
    public void An_event_is_claimed_once_the_exact_start_wins_and_the_nearest_takes_the_rest()
    {
        // Daily event: starts T and T+24h exist; the game now lists T+1h and T+24h. The exact T+24h keeps its event;
        // T+1h takes the event at T, not the one the exact start already holds.
        var events = new[] { (10L, T), (11L, T.AddDays(1)) };
        var pairs = OccurrencePairing.Pair([T.AddHours(1), T.AddDays(1)], events, TimeSpan.FromHours(12));
        Assert.Equal([10L, 11L], pairs);
    }

    [Fact]
    public void Two_starts_never_claim_the_same_event()
    {
        var pairs = OccurrencePairing.Pair([T.AddHours(1), T.AddHours(2)], [(10, T)], TimeSpan.FromHours(12));
        Assert.Equal([10L, null], pairs);
    }

    [Fact]
    public void A_tie_goes_to_the_earlier_event()
    {
        var pairs = OccurrencePairing.Pair([T.AddHours(6)], [(11, T.AddHours(12)), (10, T)], TimeSpan.FromHours(12));
        Assert.Equal([10L], pairs);
    }

    // ------------------------------------------------------------------ times --

    private static EventType Type(int deadline = 60, int duration = 90) =>
        new(1, "bear-hunt", new Dictionary<string, string>(), new Dictionary<string, string>(), true, 0, false, 1, 1, 5, 0, deadline, duration, false, false, false, 10, false, 10, true, null);

    [Fact]
    public void Times_follow_the_type_and_the_game_end_when_it_wins()
    {
        var (deadline, ends) = MappedEventTimes.Of(Type(), T, T.AddMinutes(45), apiTimeWins: false);
        Assert.Equal(T.AddMinutes(-60), deadline);
        Assert.Equal(T.AddMinutes(90), ends);

        Assert.Equal(T.AddMinutes(45), MappedEventTimes.Of(Type(), T, T.AddMinutes(45), apiTimeWins: true).Ends);
        // A game end that is not after the start, or none at all, falls back to the type.
        Assert.Equal(T.AddMinutes(90), MappedEventTimes.Of(Type(), T, T, apiTimeWins: true).Ends);
        Assert.Equal(T.AddMinutes(90), MappedEventTimes.Of(Type(), T, null, apiTimeWins: true).Ends);
    }

    // --------------------------------------------------------------- settings --

    [Fact]
    public void The_new_schedule_settings_are_in_the_catalog_with_the_spec_defaults()
    {
        var defs = ScheduleSettings.Definitions.ToDictionary(d => d.Key);
        Assert.Empty((IReadOnlyList<int>)defs["schedule.mapped_kingdoms"].Default);
        Assert.Equal(5, defs["schedule.mapping_tick_minutes"].Default);
        Assert.Equal(14, defs["schedule.mapping_ahead_days"].Default);
        Assert.Equal(30, defs["schedule.reminder_minutes.api"].Default);
        Assert.Equal(60, defs["schedule.reminder_minutes.kvk_day"].Default);
        Assert.Equal(90, defs["schedule.unmapped_keep_days"].Default);
        Assert.Equal(12, defs["schedule.reschedule_match_hours"].Default);
        Assert.Equal(1.0, defs["schedule.mapping_tick_minutes"].Min);
        Assert.Equal(72.0, defs["schedule.reschedule_match_hours"].Max);
        Assert.All(defs.Values, d => Assert.Equal(ScheduleSettings.Group, d.Group));
    }

    [Fact]
    public void The_mapping_form_names_round_trip()
    {
        foreach (var kind in Enum.GetValues<MappingMatchKind>())
            Assert.Equal(kind, ScheduleMappingForm.ParseKind(ScheduleMappingForm.KindName(kind)));
        Assert.Null(ScheduleMappingForm.ParseKind("fuzzy"));
    }
}

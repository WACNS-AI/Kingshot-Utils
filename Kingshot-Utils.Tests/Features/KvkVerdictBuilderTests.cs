using Kingshot_Utils.Settings;
using Kingshot_Utils.Features.Insights;
using Kingshot_Utils.Features.Kvk;

namespace Kingshot_Utils.Tests.Features;

/// <summary>The KvK verdict line (S5-b): its parts, their order and the rules that drop them.</summary>
public class KvkVerdictBuilderTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 3, 12, 0, 0, TimeSpan.Zero);
    private static readonly KvkVerdictSettings On = new(true, true, 30, 15);

    private static string Iso(DateTimeOffset t) => t.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'");

    private static KvkDayVm Ended(int day, long home, long opp) =>
        new(day, RomanNumeral.Of(day), KvkDayStatus.Ended, home, opp, null, home > opp ? KvkDayOutcome.Win : home < opp ? KvkDayOutcome.Loss : KvkDayOutcome.Tie, Iso(Now.AddDays(-5 + day)), Iso(Now.AddDays(-4 + day)));

    /// <summary>A day that started <paramref name="hoursIn"/> hours ago and lasts 24 hours.</summary>
    private static KvkDayVm Live(int day, long? home, long? opp, double hoursIn = 12) =>
        new(day, RomanNumeral.Of(day), KvkDayStatus.InProgress, home, opp, null, KvkDayOutcome.None, Iso(Now.AddHours(-hoursIn)), Iso(Now.AddHours(24 - hoursIn)));

    private static KvkDayVm Soon(int day, double startsInHours) =>
        new(day, RomanNumeral.Of(day), KvkDayStatus.Soon, null, null, null, KvkDayOutcome.None, Iso(Now.AddHours(startsInHours)), Iso(Now.AddHours(startsInHours + 24)));

    private static KvkVm Vm(DateTimeOffset? updated, params KvkDayVm[] days) =>
        new()
        {
            Kid = 1,
            OpponentKid = 2,
            ScoresAvailable = true,
            Days = days,
            HomeScore = days.Sum(d => d.HomeScore ?? 0),
            OpponentScore = days.Sum(d => d.OpponentScore ?? 0),
            UpdatedAt = updated,
        };

    private static string? Theme(int day) => day == 3 ? "Kvk.Theme.Research" : day == 4 ? "Kvk.Theme.Hero" : null;

    private static KvkVerdictVm Build(KvkVm vm, KvkVerdictSettings? s = null) => KvkVerdictBuilder.Build(vm, Now, Theme, s ?? On);

    private static long Points(Verdict v) => (long)v.Args["points"]!;

    [Fact]
    public void A_live_day_after_two_won_days_reads_tally_theme_and_points_to_win()
    {
        var vm = Vm(Now.AddMinutes(-2), Ended(1, 10, 5), Ended(2, 9, 4), Live(3, 100, 2_000_000, hoursIn: 1), Soon(4, 24), Soon(5, 48));
        var v = Build(vm);

        Assert.Equal(["kvk.tally", "kvk.theme", "kvk.need"], v.Parts.Select(p => p.Id));
        Assert.Equal("Kvk.Verdict.Lead", v.Parts[0].TextKey);
        Assert.Equal(VerdictSeverity.Good, v.Parts[0].Severity);
        Assert.Equal(2, v.Parts[0].Args["w"]);
        Assert.Equal(0, v.Parts[0].Args["l"]);
        Assert.Equal("Kvk.Theme.Research", v.Parts[1].Args["theme"]);
        Assert.Equal("Kvk.Verdict.Need", v.Parts[2].TextKey);
        Assert.Equal(InsightMath.PointsToWin(100, 2_000_000), Points(v.Parts[2]));
        Assert.False(v.HasEstimate);
    }

    [Fact]
    public void Leading_today_is_a_good_part_with_the_margin()
    {
        var v = Build(Vm(Now.AddMinutes(-2), Ended(1, 10, 5), Live(3, 1_500_000, 300_000, hoursIn: 1)));

        var part = v.Parts.Single(p => p.Id == "kvk.need");
        Assert.Equal("Kvk.Verdict.LeadingToday", part.TextKey);
        Assert.Equal(VerdictSeverity.Good, part.Severity);
        Assert.Equal(1_200_000, Points(part));
    }

    [Fact]
    public void Trailing_is_a_warning_and_a_bad_sign_when_the_days_left_cannot_cover_it()
    {
        var warn = Build(Vm(Now, Ended(1, 1, 5), Soon(2, 1), Soon(3, 25), Soon(4, 49), Soon(5, 73)));
        Assert.Equal("Kvk.Verdict.Trail", warn.Parts[0].TextKey);
        Assert.Equal(VerdictSeverity.Warn, warn.Parts[0].Severity);

        var bad = Build(Vm(Now, Ended(1, 1, 5), Ended(2, 1, 5), Ended(3, 1, 5), Ended(4, 1, 5), Live(5, 1, 5)));
        Assert.Equal("Kvk.Verdict.Trail", bad.Parts[0].TextKey);
        Assert.Equal(VerdictSeverity.Bad, bad.Parts[0].Severity);
    }

    [Fact]
    public void A_tied_day_counts_for_neither_side_and_equal_wins_read_level()
    {
        var v = Build(Vm(Now, Ended(1, 5, 5), Ended(2, 9, 1), Ended(3, 1, 9), Soon(4, 1), Soon(5, 25)));

        Assert.Equal("Kvk.Verdict.Level", v.Parts[0].TextKey);
        Assert.Equal(1, v.Parts[0].Args["w"]);
        Assert.Equal(1, v.Parts[0].Args["l"]);
    }

    [Fact]
    public void With_no_ended_day_a_live_one_says_prep_has_started_else_it_counts_down_to_the_first()
    {
        var started = Build(Vm(Now, Live(1, 1, 2, hoursIn: 1), Soon(2, 23)));
        Assert.Equal("Kvk.Verdict.Started", started.Parts[0].TextKey);

        var waiting = Build(Vm(Now, Soon(1, 5), Soon(2, 29)));
        Assert.Equal("Kvk.Verdict.NotStarted", waiting.Parts[0].TextKey);
        Assert.Equal(TimeSpan.FromHours(5), waiting.Parts[0].Args["when"]);
    }

    [Fact]
    public void Between_days_the_next_day_is_named_with_its_start()
    {
        var v = Build(Vm(Now, Ended(1, 9, 1), Ended(2, 1, 9), Ended(3, 2, 1), Soon(4, 5), Soon(5, 29)));

        Assert.Equal(["kvk.tally", "kvk.theme"], v.Parts.Select(p => p.Id));
        Assert.Equal("Kvk.Verdict.Next", v.Parts[1].TextKey);
        Assert.Equal("IV", v.Parts[1].Args["numeral"]);
        Assert.Equal("Kvk.Theme.Hero", v.Parts[1].Args["theme"]);
        Assert.Equal(TimeSpan.FromHours(5), v.Parts[1].Args["when"]);
    }

    [Theory]
    [InlineData(10, 5, "Kvk.Verdict.Finished.Won")]
    [InlineData(5, 10, "Kvk.Verdict.Finished.Lost")]
    [InlineData(5, 5, "Kvk.Verdict.Finished.Tied")]
    public void When_every_day_has_ended_the_line_is_the_result_alone(long home, long opp, string key)
    {
        var days = new[] { Ended(1, home, opp), Ended(2, home, opp) };
        var v = Build(Vm(Now, days));

        var only = Assert.Single(v.Parts);
        Assert.Equal(key, only.TextKey);
    }

    private static KvkDayVm EndedNoScore(int day) =>
        new(day, RomanNumeral.Of(day), KvkDayStatus.Ended, null, null, null, KvkDayOutcome.None, Iso(Now.AddDays(-5 + day)), Iso(Now.AddDays(-4 + day)));

    [Fact]
    public void Ended_days_with_unpublished_scores_are_not_a_final_result()
    {
        // Five ended days and no score at all: no "tied 0-0".
        var none = Build(Vm(Now, Enumerable.Range(1, 5).Select(EndedNoScore).ToArray()));
        Assert.DoesNotContain(none.Parts, p => p.TextKey.StartsWith("Kvk.Verdict.Finished", StringComparison.Ordinal));
        Assert.DoesNotContain(none.Parts, p => p.TextKey == "Kvk.Verdict.Level");

        // 2-2 known with one day missing could still go either way: a running tally, not a result.
        var open = Build(Vm(Now, Ended(1, 9, 1), Ended(2, 9, 1), Ended(3, 1, 9), Ended(4, 1, 9), EndedNoScore(5)));
        Assert.Equal("Kvk.Verdict.Level", Assert.Single(open.Parts).TextKey);
    }

    [Fact]
    public void A_clinching_majority_is_final_even_with_a_missing_score_and_all_known_days_are_final()
    {
        var clinched = Build(Vm(Now, Ended(1, 9, 1), Ended(2, 9, 1), Ended(3, 9, 1), Ended(4, 1, 9), EndedNoScore(5)));
        Assert.Equal("Kvk.Verdict.Finished.Won", Assert.Single(clinched.Parts).TextKey);

        var allKnown = Build(Vm(Now, Ended(1, 9, 1), Ended(2, 1, 9), Ended(3, 1, 9), Ended(4, 1, 9), Ended(5, 1, 9)));
        Assert.Equal("Kvk.Verdict.Finished.Lost", Assert.Single(allKnown.Parts).TextKey);
    }

    [Fact]
    public void A_day_without_a_known_name_leaves_the_theme_out_and_the_setting_switches_it_off()
    {
        var unnamed = Build(Vm(Now.AddMinutes(-1), Ended(1, 9, 1), Live(2, 1, 5, hoursIn: 1)));
        Assert.DoesNotContain(unnamed.Parts, p => p.Id == "kvk.theme");

        var off = Build(Vm(Now.AddMinutes(-1), Ended(1, 9, 1), Ended(2, 9, 1), Live(3, 1, 5, hoursIn: 1)), On with { ShowTheme = false });
        Assert.DoesNotContain(off.Parts, p => p.Id == "kvk.theme");
    }

    [Fact]
    public void The_pace_estimate_projects_the_day_finish_and_marks_itself_an_estimate()
    {
        // Half the day gone: 400 to 600 now, so the day ends 800 to 1200 at this pace: 400 short.
        var behind = Build(Vm(Now.AddMinutes(-1), Ended(1, 9, 1), Live(2, 400, 600)));
        var short1 = behind.Parts.Single(p => p.Id == "kvk.pace");
        Assert.Equal("Kvk.Verdict.Pace.Short", short1.TextKey);
        Assert.Equal(400, Points(short1));
        Assert.True(behind.HasEstimate);
        Assert.True(KvkVerdictBuilder.IsEstimate(short1));

        var ahead = Build(Vm(Now.AddMinutes(-1), Ended(1, 9, 1), Live(2, 600, 400)));
        Assert.Equal("Kvk.Verdict.Pace.Ahead", ahead.Parts.Single(p => p.Id == "kvk.pace").TextKey);

        // Tied now means tied at the finish: nothing to say.
        Assert.False(Build(Vm(Now.AddMinutes(-1), Ended(1, 9, 1), Live(2, 500, 500))).HasEstimate);
    }

    [Fact]
    public void Pace_waits_for_enough_of_the_day_and_for_fresh_scores_and_the_setting()
    {
        var tooEarly = Build(Vm(Now.AddMinutes(-1), Ended(1, 9, 1), Live(2, 400, 600, hoursIn: 1)));
        Assert.False(tooEarly.HasEstimate);

        var stale = Build(Vm(Now.AddHours(-2), Ended(1, 9, 1), Live(2, 400, 600)));
        Assert.False(stale.HasEstimate);
        Assert.Equal(Now.AddHours(-2), stale.ScoresAsOf);

        var off = Build(Vm(Now.AddMinutes(-1), Ended(1, 9, 1), Live(2, 400, 600)), On with { ShowPace = false });
        Assert.False(off.HasEstimate);
    }

    [Fact]
    public void Stale_scores_during_a_live_day_carry_their_time_and_fresh_ones_do_not()
    {
        var fresh = Build(Vm(Now.AddMinutes(-10), Ended(1, 9, 1), Live(2, 1, 5)));
        Assert.Null(fresh.ScoresAsOf);

        var stale = Build(Vm(Now.AddMinutes(-45), Ended(1, 9, 1), Live(2, 1, 5)));
        Assert.Equal(Now.AddMinutes(-45), stale.ScoresAsOf);

        // Scores are only "as of" while a day is live.
        var between = Build(Vm(Now.AddHours(-9), Ended(1, 9, 1), Soon(2, 3)));
        Assert.Null(between.ScoresAsOf);
    }

    [Fact]
    public void A_bye_unpublished_scores_or_no_days_give_no_line()
    {
        Assert.True(Build(Vm(Now, Ended(1, 1, 2)) with { Bye = true }).IsEmpty);
        Assert.True(Build(Vm(Now, Ended(1, 1, 2)) with { ScoresAvailable = false }).IsEmpty);
        Assert.True(Build(Vm(Now)).IsEmpty);
    }

    [Fact]
    public void The_same_scores_always_give_the_same_line()
    {
        var vm = Vm(Now.AddMinutes(-3), Ended(1, 9, 1), Live(2, 1, 5, hoursIn: 3));
        Assert.Equal(Build(vm).Parts.Select(p => (p.Id, p.TextKey)), Build(vm).Parts.Select(p => (p.Id, p.TextKey)));
    }

    [Fact]
    public void Day_rows_carry_their_theme_key_and_margin()
    {
        var days = PrepDays.Build(
            [new Kingshot_Utils.MightPulse.Dtos.KvkDayScoreDto { Day = 2, Status = "Ended", KingdomScore = 9, OpponentScore = 4 }],
            d => d == 2 ? "Kvk.Theme.Research" : null
        );

        Assert.Equal("Kvk.Theme.Research", days[0].ThemeKey);
        Assert.Equal(5, days[0].Margin);
    }

    [Fact]
    public void The_settings_default_to_the_spec_values()
    {
        Assert.True(KvkSettings.VerdictShowTheme.DefaultOf());
        Assert.True(KvkSettings.VerdictShowPace.DefaultOf());
        Assert.Equal(30, KvkSettings.VerdictStaleMinutes.DefaultOf());
    }
}

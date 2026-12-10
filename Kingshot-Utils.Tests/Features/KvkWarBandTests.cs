using Kingshot_Utils.Features.Kvk;
using Kingshot_Utils.Features.Mood;
using Microsoft.AspNetCore.Http;

namespace Kingshot_Utils.Tests.Features;

/// <summary>The KvK war room (spec S5-b2): the phase it reads from a page's days, its countdown, and the page mood it asks for.</summary>
public class KvkWarBandTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);
    private static readonly string[] Battle = ["battle"];

    private static string Iso(DateTimeOffset t) =>
        t.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture);

    private static KvkDayVm Ended(int day, long home, long opp) =>
        new(
            day,
            RomanNumeral.Of(day),
            KvkDayStatus.Ended,
            home,
            opp,
            null,
            home > opp ? KvkDayOutcome.Win : KvkDayOutcome.Loss,
            Iso(Now.AddDays(day - 6)),
            Iso(Now.AddDays(day - 5))
        );

    private static KvkDayVm Live(int day) =>
        new(
            day,
            RomanNumeral.Of(day),
            KvkDayStatus.InProgress,
            10,
            8,
            0.55,
            KvkDayOutcome.None,
            Iso(Now.AddHours(-12)),
            Iso(Now.AddHours(12))
        );

    private static KvkDayVm Soon(int day, double startsInHours) =>
        new(
            day,
            RomanNumeral.Of(day),
            KvkDayStatus.Soon,
            null,
            null,
            null,
            KvkDayOutcome.None,
            Iso(Now.AddHours(startsInHours)),
            Iso(Now.AddHours(startsInHours + 24))
        );

    private static KvkVm Vm(params KvkDayVm[] days) =>
        new()
        {
            Kid = 240,
            OpponentKid = 241,
            ScoresAvailable = days.Length > 0,
            Days = days,
        };

    [Fact]
    public void A_bye_or_a_page_without_an_opponent_has_no_war_band()
    {
        Assert.Null(
            KvkWarBand.Build(
                new KvkVm
                {
                    Kid = 240,
                    Bye = true,
                    Days = [Live(1)],
                },
                Battle
            )
        );
        Assert.Null(KvkWarBand.Build(new KvkVm { Kid = 240, Days = [Live(1)] }, Battle));
    }

    [Fact]
    public void A_live_prep_day_is_prep_with_its_end_as_the_countdown_and_the_prep_mood()
    {
        var band = KvkWarBand.Build(Vm(Ended(1, 10, 8), Live(2), Soon(3, 36)), Battle);

        Assert.NotNull(band);
        Assert.Equal(WarBandPhase.Prep, band!.Phase);
        Assert.Equal(2, band.Day);
        Assert.True(band.Live);
        Assert.True(band.CountdownLive);
        Assert.Equal(Iso(Now.AddHours(12)), band.CountdownIso);
        Assert.Equal(Now.AddHours(12).UtcDateTime, band.CountdownUtc);
        Assert.Equal(MoodId.Prep, band.Mood);
        Assert.Equal(2, band.StepIndex);
        Assert.Equal(6, band.StepCount);
    }

    [Fact]
    public void Between_prep_days_counts_to_the_next_start_without_a_live_mood()
    {
        var band = KvkWarBand.Build(Vm(Ended(1, 10, 8), Soon(2, 5)), Battle);

        Assert.NotNull(band);
        Assert.Equal(WarBandPhase.Prep, band!.Phase);
        Assert.False(band.Live);
        Assert.False(band.CountdownLive);
        Assert.Equal(2, band.NextDay);
        Assert.Equal(Iso(Now.AddHours(5)), band.CountdownIso);
        Assert.Equal(1, band.Day);
        Assert.Null(band.Mood);
    }

    [Fact]
    public void The_battle_stage_is_the_battle_whatever_the_days_say_and_the_battle_mood()
    {
        var page = new KvkVm
        {
            Kid = 240,
            OpponentKid = 241,
            Stage = "  Battle ",
            Days = [Ended(1, 10, 8), Ended(2, 3, 9)],
        };

        var band = KvkWarBand.Build(page, ["battle"]);

        Assert.NotNull(band);
        Assert.Equal(WarBandPhase.Battle, band!.Phase);
        Assert.True(band.Live);
        Assert.Null(band.CountdownIso);
        Assert.Equal(MoodId.Battle, band.Mood);
        Assert.Equal(3, band.StepIndex);
    }

    [Fact]
    public void A_stage_that_is_not_a_battle_stage_keeps_the_days_in_charge()
    {
        var page = new KvkVm
        {
            Kid = 240,
            OpponentKid = 241,
            Stage = "Prep",
            Days = [Live(1)],
        };

        var band = KvkWarBand.Build(page, Battle);

        Assert.Equal(WarBandPhase.Prep, band!.Phase);
    }

    [Fact]
    public void Once_every_prep_day_has_ended_the_season_is_at_result_with_the_tally()
    {
        var band = KvkWarBand.Build(Vm(Ended(1, 10, 8), Ended(2, 3, 9), Ended(3, 7, 2)), Battle);

        Assert.NotNull(band);
        Assert.Equal(WarBandPhase.Result, band!.Phase);
        Assert.Equal(2, band.DaysWon);
        Assert.Equal(1, band.DaysLost);
        Assert.Null(band.Mood);
        Assert.Null(band.CountdownIso);
        Assert.Equal(5, band.StepIndex);
    }

    [Fact]
    public void Before_any_day_starts_the_war_band_is_at_draw_counting_to_day_one()
    {
        var band = KvkWarBand.Build(Vm(Soon(1, 48), Soon(2, 72)), Battle);

        Assert.NotNull(band);
        Assert.Equal(WarBandPhase.Draw, band!.Phase);
        Assert.Equal(0, band.StepIndex);
        Assert.Equal(1, band.NextDay);
        Assert.False(band.Live);
        Assert.Null(band.Mood);
    }

    [Fact]
    public void A_pairing_with_no_days_yet_is_at_draw_with_one_prep_step()
    {
        var band = KvkWarBand.Build(Vm(), Battle);

        Assert.NotNull(band);
        Assert.Equal(WarBandPhase.Draw, band!.Phase);
        Assert.Equal(1, band.DayCount);
        Assert.Equal(4, band.StepCount);
        Assert.Null(band.CountdownIso);
    }

    [Fact]
    public void An_empty_battle_stage_list_never_makes_a_battle()
    {
        var page = new KvkVm
        {
            Kid = 240,
            OpponentKid = 241,
            Stage = "battle",
            Days = [Ended(1, 10, 8)],
        };

        var band = KvkWarBand.Build(page, []);

        Assert.Equal(WarBandPhase.Result, band!.Phase);
    }

    [Fact]
    public void The_page_mood_is_set_for_the_response_and_read_back_and_absent_otherwise()
    {
        var ctx = new DefaultHttpContext();
        Assert.Null(PageMood.Get(ctx));

        PageMood.Set(ctx, MoodId.Battle);

        Assert.Equal(MoodId.Battle, PageMood.Get(ctx));
        Assert.Null(PageMood.Get(new DefaultHttpContext()));
    }
}

using Kingshot_Utils.Features;
using Kingshot_Utils.Features.Home;
using Kingshot_Utils.Features.Kvk;
using Kingshot_Utils.MightPulse;
using Xunit;

namespace Kingshot_Utils.Tests.Features;

/// <summary>When Home shows "KvK now" and in which state (S9-c). Pure: the stored copy, the clock and the rule are arguments.</summary>
public sealed class KvkNowTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);

    private static KvkDayVm Day(int n, KvkDayStatus status, KvkDayOutcome outcome = KvkDayOutcome.None, DateTimeOffset? end = null) =>
        new(n, RomanNumeral.Of(n), status, 10, 5, 0.6, outcome, null, end?.ToString("O"));

    private static PageResult<KvkVm> Page(KvkVm? model, MightPulseStatus status = MightPulseStatus.Ok, string? errorCode = null) =>
        new(status, model, false, null, null, null, null, errorCode);

    private static KvkVm Scores(params KvkDayVm[] days) =>
        new()
        {
            Kid = 241,
            OpponentKid = 238,
            ScoresAvailable = true,
            HomeScore = 84,
            OpponentScore = 79,
            Days = days,
        };

    [Fact]
    public void A_live_prep_day_shows_the_scores_and_the_live_flag()
    {
        var vm = KvkNowBuilder.Build(Page(Scores(Day(1, KvkDayStatus.Ended, KvkDayOutcome.Win, Now.AddDays(-1)), Day(2, KvkDayStatus.InProgress))), 241, Now, 2, true);

        Assert.Equal(KvkNowState.Scores, vm.State);
        Assert.True(vm.Live);
    }

    [Fact]
    public void A_coming_day_keeps_the_card_without_the_live_flag()
    {
        var vm = KvkNowBuilder.Build(Page(Scores(Day(1, KvkDayStatus.Soon))), 241, Now, 2, true);

        Assert.Equal(KvkNowState.Scores, vm.State);
        Assert.False(vm.Live);
    }

    [Theory]
    [InlineData(1, KvkNowState.Scores)]
    [InlineData(2, KvkNowState.Hidden)]
    [InlineData(5, KvkNowState.Hidden)]
    public void After_the_last_day_the_card_stays_for_the_configured_days(int daysAgo, KvkNowState expected)
    {
        var vm = KvkNowBuilder.Build(Page(Scores(Day(1, KvkDayStatus.Ended, KvkDayOutcome.Win, Now.AddDays(-daysAgo)))), 241, Now, 2, true);

        Assert.Equal(expected, vm.State);
    }

    [Fact]
    public void Zero_days_after_hides_the_card_as_soon_as_the_last_day_ends()
    {
        var vm = KvkNowBuilder.Build(Page(Scores(Day(1, KvkDayStatus.Ended, KvkDayOutcome.Win, Now.AddMinutes(-1)))), 241, Now, 0, true);

        Assert.Equal(KvkNowState.Hidden, vm.State);
    }

    [Fact]
    public void A_bye_says_so()
    {
        var vm = KvkNowBuilder.Build(Page(new KvkVm { Kid = 241, Bye = true }), 241, Now, 2, true);

        Assert.Equal(KvkNowState.Bye, vm.State);
    }

    [Fact]
    public void Unpublished_scores_say_so()
    {
        var model = new KvkVm { Kid = 241, OpponentKid = 238, ScoresStatus = MightPulseStatus.NotFound };

        Assert.Equal(KvkNowState.ScoresNotPublished, KvkNowBuilder.Build(Page(model), 241, Now, 2, true).State);
    }

    [Fact]
    public void Stored_matchup_without_stored_scores_reads_as_not_published_not_as_broken()
    {
        var model = new KvkVm { Kid = 241, OpponentKid = 238, ScoresStatus = MightPulseStatus.Unavailable };

        Assert.Equal(KvkNowState.ScoresNotPublished, KvkNowBuilder.Build(Page(model), 241, Now, 2, true).State);
    }

    [Fact]
    public void A_stored_only_miss_says_the_kingdom_is_not_collected()
    {
        var vm = KvkNowBuilder.Build(Page(null, MightPulseStatus.Unavailable, StoredOnly.Code), 241, Now, 2, true);

        Assert.Equal(KvkNowState.NoCopy, vm.State);
    }

    [Fact]
    public void No_season_draws_nothing_and_a_broken_read_draws_one_line()
    {
        Assert.Equal(KvkNowState.Hidden, KvkNowBuilder.Build(Page(null, MightPulseStatus.NotFound), 241, Now, 2, true).State);
        Assert.Equal(KvkNowState.Failed, KvkNowBuilder.Build(Page(null, MightPulseStatus.Unavailable, "timeout"), 241, Now, 2, true).State);
        Assert.Equal(KvkNowState.Failed, KvkNowBuilder.Build(null, 241, Now, 2, true).State);
    }

    [Fact]
    public void A_stale_copy_whose_live_day_has_ended_is_not_live()
    {
        var vm = KvkNowBuilder.Build(Page(Scores(Day(1, KvkDayStatus.InProgress, end: Now.AddHours(-3)))), 241, Now, 2, true);

        Assert.Equal(KvkNowState.Scores, vm.State);
        Assert.False(vm.Live);
        Assert.Equal(KvkDayStatus.Ended, vm.Kvk!.Days[0].Status);
    }

    [Fact]
    public void A_stale_copy_from_a_past_season_is_hidden()
    {
        var vm = KvkNowBuilder.Build(
            Page(Scores(Day(1, KvkDayStatus.Ended, KvkDayOutcome.Win, Now.AddDays(-20)), Day(2, KvkDayStatus.InProgress, end: Now.AddDays(-19)), Day(3, KvkDayStatus.Soon, end: Now.AddDays(-18)))),
            241,
            Now,
            2,
            true
        );

        Assert.Equal(KvkNowState.Hidden, vm.State);
    }

    [Fact]
    public void A_live_day_that_has_not_ended_stays_live()
    {
        var vm = KvkNowBuilder.Build(Page(Scores(Day(1, KvkDayStatus.InProgress, end: Now.AddHours(5)))), 241, Now, 2, true);

        Assert.True(vm.Live);
    }

    [Fact]
    public void The_verdict_flag_follows_the_gate()
    {
        Assert.False(KvkNowBuilder.Build(Page(Scores(Day(1, KvkDayStatus.InProgress))), 241, Now, 2, false).ShowVerdict);
    }
}

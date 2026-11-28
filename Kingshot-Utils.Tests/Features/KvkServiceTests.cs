using Kingshot_Utils.Data;
using Kingshot_Utils.Features;
using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Features.Kvk;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.Paging;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Features;

public class KvkServiceTests
{
    private static FakeMightPulseClient Fake(bool scores = true)
    {
        var fake = new FakeMightPulseClient();
        fake.Kvk.Returns(TestFixtures.Load<KvkDto>("kvk.json"));
        if (scores)
            fake.KvkScores.Returns(TestFixtures.Load<KvkScoresDto>("kvk_scores.json"));
        else
            fake.KvkScores.Returns(MightPulseStatus.NotFound);
        fake.Kingdom.Returns(
            new KingdomDetailDto
            {
                Kingdom = new KingdomDto
                {
                    Kid = 1241,
                    GovPower = 100,
                    Kills = 50,
                },
            }
        );
        return fake;
    }

    [Theory]
    [InlineData(1, "I")]
    [InlineData(4, "IV")]
    [InlineData(5, "V")]
    [InlineData(9, "IX")]
    [InlineData(14, "XIV")]
    [InlineData(0, "0")]
    public void Roman_numerals(int n, string expected) => Assert.Equal(expected, RomanNumeral.Of(n));

    [Fact]
    public void Head_to_head_scales_bars_to_the_larger_value_and_hides_rows_with_a_null_side()
    {
        var home = new KingdomDto
        {
            ActivePlayers = 50,
            GovPower = 200,
            Kills = 10,
            TroopPower = null,
            MigrantScore = 0,
            MysticTrial = 5,
        };
        var opp = new KingdomDto
        {
            ActivePlayers = 100,
            GovPower = 100,
            Kills = 0,
            TroopPower = 7,
            MigrantScore = 0,
            MysticTrial = null,
        };

        var rows = HeadToHead.Build(home, opp);

        Assert.Equal(["active_players", "gov_power", "kills", "migrant_score"], rows.Select(r => r.Key));
        Assert.Equal(0.5, rows[0].HomeFill, 6);
        Assert.Equal(1.0, rows[0].OpponentFill, 6);
        Assert.Equal(1.0, rows[1].HomeFill, 6);
        Assert.Equal(0.5, rows[1].OpponentFill, 6);
        Assert.Equal(1.0, rows[2].HomeFill, 6);
        Assert.Equal(0.0, rows[2].OpponentFill, 6);
        Assert.Equal(0.0, rows[3].HomeFill);
        Assert.Equal(0.0, rows[3].OpponentFill);
    }

    [Fact]
    public void Head_to_head_is_empty_without_both_kingdoms()
    {
        Assert.Empty(HeadToHead.Build(null, new KingdomDto()));
        Assert.Empty(HeadToHead.Build(new KingdomDto(), null));
    }

    [Fact]
    public void Head_to_head_orders_the_six_rows_as_specified()
    {
        var k = new KingdomDto
        {
            ActivePlayers = 1,
            GovPower = 1,
            Kills = 1,
            TroopPower = 1,
            MigrantScore = 1,
            MysticTrial = 1,
        };
        Assert.Equal(
            ["active_players", "gov_power", "kills", "troop_power", "migrant_score", "mystic_trial"],
            HeadToHead.Build(k, k).Select(r => r.Key)
        );
    }

    [Fact]
    public void Prep_days_map_status_outcome_numeral_and_utc_times()
    {
        var days = PrepDays.Build([
            new KvkDayScoreDto
            {
                Day = 1,
                Name = "I",
                Status = "Ended",
                KingdomScore = 30,
                OpponentScore = 10,
                BeginTs = 1793577600,
                EndTs = 1793664000,
            },
            new KvkDayScoreDto
            {
                Day = 2,
                Name = "II",
                Status = "Ended",
                KingdomScore = 10,
                OpponentScore = 30,
            },
            new KvkDayScoreDto
            {
                Day = 3,
                Name = "III",
                Status = "In Progress",
                KingdomScore = 5,
                OpponentScore = 5,
            },
            new KvkDayScoreDto
            {
                Day = 4,
                Name = "IV",
                Status = "Upcoming",
            },
            new KvkDayScoreDto
            {
                Day = 5,
                Name = null,
                Status = null,
            },
        ]);

        Assert.Equal(["I", "II", "III", "IV", "V"], days.Select(d => d.Numeral));
        Assert.Equal(
            [KvkDayStatus.Ended, KvkDayStatus.Ended, KvkDayStatus.InProgress, KvkDayStatus.Soon, KvkDayStatus.Soon],
            days.Select(d => d.Status)
        );
        // Only an ended day has a result; the in-progress day keeps its live share but no win/loss/tie.
        Assert.Equal(
            [KvkDayOutcome.Win, KvkDayOutcome.Loss, KvkDayOutcome.None, KvkDayOutcome.None, KvkDayOutcome.None],
            days.Select(d => d.Outcome)
        );
        Assert.Equal(0.5, days[2].HomeShare!.Value, 6);
        Assert.Equal(0.75, days[0].HomeShare!.Value, 6);
        Assert.Null(days[3].HomeShare);
        Assert.Equal("2026-11-02T00:00:00Z", days[0].BeginIso);
        Assert.Equal("2026-11-03T00:00:00Z", days[0].EndIso);
        Assert.Null(days[1].BeginIso);
    }

    [Fact]
    public async Task Service_maps_matchup_scores_and_flags_in_progress_day()
    {
        var fake = Fake();
        fake.KvkScores.Returns(
            TestFixtures.Load<KvkScoresDto>("kvk_scores.json") with
            {
                Days =
                [
                    new KvkDayScoreDto
                    {
                        Day = 1,
                        Name = "I",
                        Status = "In Progress",
                        KingdomScore = 1,
                        OpponentScore = 2,
                    },
                ],
            }
        );
        var svc = new KvkService(fake);

        var page = await svc.GetAsync(1241, default);

        Assert.Equal(MightPulseStatus.Ok, page.Status);
        var vm = page.Model!;
        Assert.Equal(1241, vm.Kid);
        Assert.Equal(1305, vm.OpponentKid);
        Assert.Equal(23, vm.Season);
        Assert.True(vm.ScoresAvailable);
        Assert.True(vm.HasInProgressDay);
        Assert.Equal(4471145843, vm.HomeScore);
        Assert.Equal(6015618795, vm.OpponentScore);
        Assert.NotEmpty(vm.HeadToHead);
    }

    [Fact]
    public async Task Pending_scores_are_flagged_and_carry_their_retry_after()
    {
        var fake = Fake();
        fake.KvkScores.Result = new MightPulseResult<KvkScoresDto>(MightPulseStatus.Pending, RetryAfter: TimeSpan.FromSeconds(7));
        var svc = new KvkService(fake);

        var page = await svc.GetAsync(1241, default);

        Assert.Equal(MightPulseStatus.Ok, page.Status);
        Assert.True(page.Model!.ScoresPending);
        Assert.False(page.Model.ScoresAvailable);
        Assert.Equal(7, page.RetryAfterSeconds);
        Assert.Equal(7, KvkRefresh.Seconds(page));
    }

    [Fact]
    public void Refresh_is_five_minutes_during_a_live_day_and_none_otherwise()
    {
        var live = new KvkVm
        {
            Kid = 1,
            ScoresAvailable = true,
            Days = [new KvkDayVm(1, "I", KvkDayStatus.InProgress, 1, 1, 0.5, KvkDayOutcome.None, null, null)],
        };
        Assert.Equal(300, KvkRefresh.Seconds(new PageResult<KvkVm>(MightPulseStatus.Ok, live, false, null, null)));
        Assert.Null(KvkRefresh.Seconds(new PageResult<KvkVm>(MightPulseStatus.Ok, new KvkVm { Kid = 1 }, false, null, null)));
        Assert.Equal(5, KvkRefresh.Seconds(new PageResult<KvkVm>(MightPulseStatus.Pending, null, false, null, null)));
        Assert.Null(KvkRefresh.Seconds(null));
    }

    [Fact]
    public async Task Service_treats_missing_scores_as_unavailable_not_an_error()
    {
        var svc = new KvkService(Fake(scores: false));

        var page = await svc.GetAsync(1241, default);

        Assert.Equal(MightPulseStatus.Ok, page.Status);
        Assert.False(page.Model!.ScoresAvailable);
        Assert.Equal(MightPulseStatus.NotFound, page.Model.ScoresStatus);
        Assert.Empty(page.Model.Days);
        Assert.False(page.Model.HasInProgressDay);
        Assert.Equal(1305, page.Model.OpponentKid);
    }

    [Fact]
    public async Task Service_propagates_forbidden_from_the_matchup_call()
    {
        var fake = new FakeMightPulseClient();
        fake.Kvk.Result = new MightPulseResult<KvkDto>(MightPulseStatus.Forbidden, ErrorCode: "mighty_required");
        var svc = new KvkService(fake);

        var page = await svc.GetAsync(1241, default);

        Assert.Equal(MightPulseStatus.Forbidden, page.Status);
        Assert.Null(page.Model);
        Assert.Equal(0, fake.KvkScores.Calls);
    }

    [Fact]
    public async Task Service_skips_scores_and_stats_for_a_bye()
    {
        var fake = Fake();
        fake.Kvk.Returns(
            new KvkDto
            {
                Bye = true,
                Season = 23,
                Kingdom = new KvkPairDto { Kid = 1241 },
                Opponent = null,
            }
        );
        var svc = new KvkService(fake);

        var page = await svc.GetAsync(1241, default);

        Assert.True(page.Model!.Bye);
        Assert.Null(page.Model.OpponentKid);
        Assert.Empty(page.Model.HeadToHead);
        Assert.Equal(0, fake.Kingdom.Calls);
    }

    [Fact]
    public async Task Service_hides_head_to_head_when_a_kingdom_call_fails()
    {
        var fake = Fake();
        fake.Kingdom.Returns(MightPulseStatus.Unavailable);
        var svc = new KvkService(fake);

        var page = await svc.GetAsync(1241, default);

        Assert.Equal(MightPulseStatus.Ok, page.Status);
        Assert.Empty(page.Model!.HeadToHead);
    }

    [Fact]
    public void Countdown_points_at_the_live_days_end()
    {
        var days = PrepDays.Build([
            new KvkDayScoreDto { Day = 1, Status = "Ended", KingdomScore = 1, OpponentScore = 2, BeginTs = 1793577600, EndTs = 1793664000 },
            new KvkDayScoreDto { Day = 2, Status = "In Progress", KingdomScore = 1, OpponentScore = 1, BeginTs = 1793664000, EndTs = 1793750400 },
            new KvkDayScoreDto { Day = 3, Status = "Upcoming", BeginTs = 1793836800, EndTs = 1793923200 },
        ]);

        var countdown = new KvkVm { Kid = 1241, Days = days }.Countdown;

        Assert.NotNull(countdown);
        Assert.True(countdown.Live);
        Assert.Equal(2, countdown.Day);
        Assert.Equal(UtcTime.Iso(1793750400), countdown.Iso);
    }

    [Fact]
    public void Countdown_points_at_the_next_days_start_when_none_is_live()
    {
        var days = PrepDays.Build([
            new KvkDayScoreDto { Day = 1, Status = "Ended", KingdomScore = 1, OpponentScore = 2, BeginTs = 1793577600, EndTs = 1793664000 },
            new KvkDayScoreDto { Day = 2, Status = "Upcoming", BeginTs = 1793664000, EndTs = 1793750400 },
            new KvkDayScoreDto { Day = 3, Status = "Upcoming", BeginTs = 1793836800, EndTs = 1793923200 },
        ]);

        var countdown = new KvkVm { Kid = 1241, Days = days }.Countdown;

        Assert.NotNull(countdown);
        Assert.False(countdown.Live);
        Assert.Equal(2, countdown.Day);
        Assert.Equal(UtcTime.Iso(1793664000), countdown.Iso);
    }

    [Fact]
    public void Countdown_is_null_when_every_day_ended()
    {
        var days = PrepDays.Build([
            new KvkDayScoreDto { Day = 1, Status = "Ended", KingdomScore = 1, OpponentScore = 2, BeginTs = 1793577600, EndTs = 1793664000 },
        ]);

        Assert.Null(new KvkVm { Kid = 1241, Days = days }.Countdown);
    }

    [Fact]
    public void Countdown_is_null_when_days_have_no_times()
    {
        var days = PrepDays.Build([
            new KvkDayScoreDto { Day = 1, Status = "In Progress", KingdomScore = 1, OpponentScore = 2 },
            new KvkDayScoreDto { Day = 2, Status = "Upcoming" },
        ]);

        Assert.Null(new KvkVm { Kid = 1241, Days = days }.Countdown);
    }

    [Fact]
    public async Task Matchups_page_is_bounded_and_filtered()
    {
        var fake = new FakeMightPulseClient();
        fake.KvkMatchups.Returns(TestFixtures.Load<KvkMatchupsDto>("kvk_matchups.json"));
        using var f = new SiteFactory();
        var svc = new KvkService(fake, f.Services.GetRequiredService<KvkMatchupIndex>());

        var all = await svc.GetMatchupsPageAsync(PageRequest.From(1, 10), null, default);

        Assert.Equal(10, all.Rows.Items.Count);
        Assert.True(all.Rows.Total > 10);
        Assert.Equal(23, all.Season.Model!.Season);

        var filtered = await svc.GetMatchupsPageAsync(PageRequest.From(1, 10), 118, default);

        Assert.NotEmpty(filtered.Rows.Items);
        Assert.All(filtered.Rows.Items, r => Assert.True(r.Kid == 118 || r.OpponentKid == 118));
    }

    [Fact]
    public async Task Matchups_page_with_a_failing_call_has_no_rows_and_keeps_the_status()
    {
        var fake = new FakeMightPulseClient();
        fake.KvkMatchups.Returns(MightPulseStatus.Unavailable);
        using var f = new SiteFactory();
        var svc = new KvkService(fake, f.Services.GetRequiredService<KvkMatchupIndex>());

        var page = await svc.GetMatchupsPageAsync(PageRequest.From(1, 10), null, default);

        Assert.Equal(MightPulseStatus.Unavailable, page.Season.Status);
        Assert.Null(page.Season.Model);
        Assert.Empty(page.Rows.Items);
        Assert.Equal(0, page.Rows.Total);
    }

    [Fact]
    public async Task Empty_facts_know_whether_the_kingdom_is_in_the_draw()
    {
        var fake = new FakeMightPulseClient();
        fake.KvkMatchups.Returns(TestFixtures.Load<KvkMatchupsDto>("kvk_matchups.json"));
        using var f = new SiteFactory();
        await f.Services.GetRequiredService<IMySqlDb>().ExecuteAsync("DELETE FROM kvk_matchups");
        var svc = new KvkService(fake, f.Services.GetRequiredService<KvkMatchupIndex>());

        Assert.Null(await svc.EmptyFactsAsync(1, default));

        await svc.GetMatchupsPageAsync(PageRequest.From(1, 10), null, default);

        var inDraw = await svc.EmptyFactsAsync(1, default);
        Assert.NotNull(inDraw);
        Assert.True(inDraw.KingdomInDraw);
        Assert.Equal(23, inDraw.Season);

        var absent = await svc.EmptyFactsAsync(99999, default);
        Assert.NotNull(absent);
        Assert.False(absent.KingdomInDraw);
    }

    [Fact]
    public async Task Events_service_maps_categories_and_iso_times()
    {
        var fake = new FakeMightPulseClient();
        fake.Events.Returns(
            new KingdomEventsDto
            {
                Kid = 1241,
                Date = "2026-11-12",
                Count = 2,
                Categories =
                [
                    new EventCategoryDto
                    {
                        Name = "Deals",
                        Events =
                        [
                            new KingdomEventDto
                            {
                                Name = "A",
                                When = "w",
                                BeginTs = 1793000000,
                                EndTs = 1793003600,
                            },
                            new KingdomEventDto
                            {
                                Name = "B",
                                When = "13 Nov",
                                BeginTs = null,
                                EndTs = null,
                            },
                        ],
                    },
                    new EventCategoryDto { Name = "Empty", Events = [] },
                ],
            }
        );
        var svc = new EventsService(fake);

        var page = await svc.GetAsync(1241, default);

        var vm = page.Model!;
        var cat = Assert.Single(vm.Categories);
        Assert.Equal("Deals", cat.Name);
        Assert.Equal("2026-10-26T07:33:20Z", cat.Events[0].BeginIso);
        Assert.Equal("2026-10-26T08:33:20Z", cat.Events[0].EndIso);
        Assert.Null(cat.Events[1].BeginIso);
        Assert.Equal("13 Nov", cat.Events[1].When);
    }

    [Fact]
    public async Task Events_service_passes_through_non_ok_status()
    {
        var fake = new FakeMightPulseClient();
        fake.Events.Result = new MightPulseResult<KingdomEventsDto>(MightPulseStatus.Forbidden);
        var page = await new EventsService(fake).GetAsync(1241, default);
        Assert.Equal(MightPulseStatus.Forbidden, page.Status);
        Assert.Null(page.Model);
    }
}

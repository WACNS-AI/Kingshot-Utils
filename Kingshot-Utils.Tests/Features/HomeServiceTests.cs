using Kingshot_Utils.Features;
using Kingshot_Utils.Features.Alliances;
using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Features.Home;
using Kingshot_Utils.Features.Kingdoms;
using Kingshot_Utils.Features.Kvk;
using Kingshot_Utils.Localization;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.Models;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Kingshot_Utils.Tests.Features;

public class HomeServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 12, 12, 0, 0, TimeSpan.Zero);

    private sealed class MemorySettings(SiteSettings s) : ISiteSettingsService
    {
        public Task<SiteSettings> GetAsync(CancellationToken ct = default) => Task.FromResult(s);

        public Task SaveAsync(SiteSettings settings, CancellationToken ct = default) => Task.CompletedTask;
    }

    /// <summary>Returns "key|arg0|arg1" so tests can see which resource and arguments were used.</summary>
    private sealed class KeyLocalizer : IStringLocalizer
    {
        public LocalizedString this[string name] => new(name, name);
        public LocalizedString this[string name, params object[] arguments] =>
            new(name, string.Join("|", new[] { name }.Concat(arguments.Select(a => a.ToString() ?? ""))));

        public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) => [];
    }

    private static HomeService Service(FakeMightPulseClient fake, SiteSettings settings)
    {
        var options = Options.Create(new MightPulseOptions());
        return new HomeService(
            new Kingshot_Utils.Accounts.HomeKingdomResolver(
                new SafeSiteSettings(new MemorySettings(settings), NullLogger<SafeSiteSettings>.Instance),
                new Kingshot_Utils.Accounts.CurrentVisitor(null),
                new Kingshot_Utils.Accounts.UserHomeStore(null!)
            ),
            new AllianceService(fake, options),
            new KingdomService(fake, options),
            new KvkService(fake),
            new EventsService(fake),
            new FakeTimeProvider(Now),
            NullLogger<HomeService>.Instance
        );
    }

    private static long Unix(DateTimeOffset t) => t.ToUnixTimeSeconds();

    private static KingdomEventsDto EventsAround(DateTimeOffset now) =>
        new()
        {
            Kid = 1241,
            Categories =
            [
                new EventCategoryDto
                {
                    Name = "Battle",
                    Events =
                    [
                        new KingdomEventDto
                        {
                            Name = "Started earlier",
                            BeginTs = Unix(now.AddHours(-2)),
                            EndTs = Unix(now.AddHours(5)),
                        },
                        new KingdomEventDto
                        {
                            Name = "Bear Hunt",
                            BeginTs = Unix(now.AddHours(6)),
                            EndTs = Unix(now.AddHours(7)),
                        },
                        new KingdomEventDto { Name = "Swordland", BeginTs = Unix(now.AddDays(3)) },
                    ],
                },
                new EventCategoryDto
                {
                    Name = "Deals",
                    Events =
                    [
                        new KingdomEventDto { Name = "Arena reset", BeginTs = Unix(now.AddHours(1)) },
                        new KingdomEventDto { Name = "No time", When = "soon" },
                        new KingdomEventDto { Name = "Divination", BeginTs = Unix(now.AddDays(2)) },
                        new KingdomEventDto { Name = "Fishing", BeginTs = Unix(now.AddDays(4)) },
                        new KingdomEventDto { Name = "Far away", BeginTs = Unix(now.AddDays(9)) },
                    ],
                },
            ],
        };

    private static FakeMightPulseClient ConfiguredFake()
    {
        var fake = new FakeMightPulseClient();
        fake.Alliance.Returns(TestFixtures.Load<AllianceDto>("alliance_full.json"));
        fake.Kingdom.Returns(TestFixtures.Load<KingdomDetailDto>("kingdom_boards.json"));
        fake.Kvk.Returns(TestFixtures.Load<KvkDto>("kvk.json"));
        fake.KvkScores.Returns(TestFixtures.Load<KvkScoresDto>("kvk_scores.json"));
        fake.Events.Returns(EventsAround(Now));
        return fake;
    }

    private static readonly SiteSettings Home = new() { HomeKingdomId = 1241, HomeAllianceTag = "NAM" };

    [Fact]
    public void Upcoming_events_are_the_next_five_by_start_time_from_now()
    {
        var vm = new EventsVm(
            1241,
            null,
            0,
            EventsAround(Now)
                .Categories!.Select(c => new EventCategoryVm(
                    c.Name!,
                    c.Events!.Select(e => new EventVm(e.Name!, e.When, UtcTime.Iso(e.BeginTs), UtcTime.Iso(e.EndTs))).ToList()
                ))
                .ToList()
        );

        var next = UpcomingEvents.Select(vm, Now);

        Assert.Equal(["Arena reset", "Bear Hunt", "Divination", "Swordland", "Fishing"], next.Select(e => e.Name));
        Assert.Equal("Deals", next[0].Category);
        Assert.Equal("2026-11-12T18:00:00Z", next[1].BeginIso);
        Assert.Equal("2026-11-12T19:00:00Z", next[1].EndIso);
    }

    [Fact]
    public void Upcoming_events_include_one_starting_exactly_now()
    {
        var vm = new EventsVm(1241, null, 1, [new EventCategoryVm("X", [new EventVm("Now", null, UtcTime.Iso(Unix(Now)), null)])]);

        Assert.Single(UpcomingEvents.Select(vm, Now));
    }

    [Fact]
    public async Task Unconfigured_home_makes_no_calls()
    {
        var fake = new FakeMightPulseClient();

        var vm = await Service(fake, new SiteSettings()).GetAsync(default);

        Assert.False(vm.Configured);
        Assert.Null(vm.Kvk);
        Assert.Null(vm.Alliance);
        Assert.Empty(vm.UpcomingEvents);
        Assert.Equal(0, fake.TotalCalls);
    }

    [Fact]
    public async Task Configured_home_maps_all_four_sections()
    {
        var fake = ConfiguredFake();

        var vm = await Service(fake, Home).GetAsync(default);

        Assert.True(vm.Configured);
        Assert.Equal(1241, vm.Kid);
        var a = vm.Alliance!.Model!;
        Assert.Equal("NAM", a.Tag);
        Assert.Equal(31722326581, a.Power);
        Assert.Equal(1, a.PowerRank);
        Assert.Equal(97, a.MemberCount);
        Assert.True(a.Kills > 110591010); // the roster's kills summed
        Assert.Equal(1241, vm.Kingdom!.Model!.Kid);
        Assert.Equal(1305, vm.Kvk!.Model!.OpponentKid);
        Assert.Equal(5, vm.UpcomingEvents.Count);
        Assert.Equal([(1241, "NAM", AllianceIncludes.Info | AllianceIncludes.Roster)], fake.AllianceRequests);
    }

    [Fact]
    public async Task Without_an_alliance_tag_the_alliance_section_is_skipped()
    {
        var fake = ConfiguredFake();

        var vm = await Service(fake, new SiteSettings { HomeKingdomId = 1241 }).GetAsync(default);

        Assert.True(vm.Configured);
        Assert.Null(vm.Alliance);
        Assert.Equal(0, fake.Alliance.Calls);
        Assert.NotNull(vm.Kvk);
    }

    [Fact]
    public async Task A_failing_or_throwing_section_does_not_break_the_others()
    {
        var fake = ConfiguredFake();
        fake.Events.Returns(MightPulseStatus.Unavailable);
        fake.Alliance.Throws = new HttpRequestException("boom");

        var vm = await Service(fake, Home).GetAsync(default);

        Assert.Equal(MightPulseStatus.Unavailable, vm.Events!.Status);
        Assert.Empty(vm.UpcomingEvents);
        Assert.Equal(MightPulseStatus.Unavailable, vm.Alliance!.Status);
        Assert.Null(vm.Alliance.Model);
        Assert.Equal(MightPulseStatus.Ok, vm.Kvk!.Status);
        Assert.Equal(MightPulseStatus.Ok, vm.Kingdom!.Status);
    }

    [Fact]
    public async Task Pending_kvk_scores_ask_the_page_to_reload()
    {
        var fake = ConfiguredFake();
        fake.KvkScores.Result = new MightPulseResult<KvkScoresDto>(MightPulseStatus.Pending, RetryAfter: TimeSpan.FromSeconds(12));

        var vm = await Service(fake, Home).GetAsync(default);

        Assert.True(vm.Kvk!.Model!.ScoresPending);
        Assert.Equal(12, vm.RetryAfterSeconds);
    }

    [Fact]
    public async Task Settled_home_does_not_reload()
    {
        var vm = await Service(ConfiguredFake(), Home).GetAsync(default);

        Assert.Null(vm.RetryAfterSeconds);
    }

    private static KvkVm Kvk(params KvkDayVm[] days) =>
        new()
        {
            Kid = 1241,
            OpponentKid = 1305,
            ScoresAvailable = true,
            Days = days,
        };

    private static KvkDayVm Day(int n, KvkDayStatus status, KvkDayOutcome outcome, string? end = null) =>
        new(n, RomanNumeral.Of(n), status, 1, 2, 0.5, outcome, null, end);

    [Fact]
    public void Chronicle_lists_latest_ended_results_then_matchup_and_nothing_upcoming()
    {
        var kvk = Kvk(
            Day(1, KvkDayStatus.Ended, KvkDayOutcome.Win, "2026-11-03T00:00:00Z"),
            Day(2, KvkDayStatus.Ended, KvkDayOutcome.Loss, "2026-11-04T00:00:00Z"),
            Day(3, KvkDayStatus.Ended, KvkDayOutcome.Win, "2026-11-05T00:00:00Z"),
            Day(4, KvkDayStatus.InProgress, KvkDayOutcome.None),
            Day(5, KvkDayStatus.Soon, KvkDayOutcome.None)
        );

        var items = HomeChronicle.Build(1241, kvk, new KeyLocalizer());

        Assert.Equal(["Home.Chronicle.DayWon|III", "Home.Chronicle.DayLost|II", "Home.Chronicle.Matchup|1305"], items.Select(i => i.Text));
        Assert.Equal([ChronicleKind.Win, ChronicleKind.Loss, ChronicleKind.Info], items.Select(i => i.Kind));
        Assert.Equal(["/kvk/1241", "/kvk/1241", "/kvk/1241"], items.Select(i => i.Href));
        Assert.Equal(new DateTime(2026, 11, 5, 0, 0, 0, DateTimeKind.Utc), items[0].WhenUtc);
        Assert.Null(items[2].WhenUtc);
        // Every dated item is in the past or present: nothing scheduled ahead.
        Assert.DoesNotContain(items, i => i.Href is { } h && h.StartsWith("/events/", StringComparison.Ordinal));
    }

    [Fact]
    public void Chronicle_never_reports_an_in_progress_day_and_marks_ties_as_info()
    {
        var kvk = Kvk(Day(1, KvkDayStatus.Ended, KvkDayOutcome.Tie), Day(2, KvkDayStatus.InProgress, KvkDayOutcome.Win));

        var items = HomeChronicle.Build(1241, kvk, new KeyLocalizer());

        Assert.Equal(["Home.Chronicle.DayTied|I", "Home.Chronicle.Matchup|1305"], items.Select(i => i.Text));
        Assert.Equal(ChronicleKind.Info, items[0].Kind);
    }

    [Fact]
    public void Chronicle_skips_matchup_on_a_bye_and_is_empty_without_data()
    {
        Assert.Empty(HomeChronicle.Build(1241, null, new KeyLocalizer()));
        Assert.Empty(HomeChronicle.Build(1241, new KvkVm { Kid = 1241, Bye = true }, new KeyLocalizer()));
    }
}

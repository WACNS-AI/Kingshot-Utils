using System.Globalization;
using System.Security.Claims;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Features;
using Kingshot_Utils.Features.Alliances;
using Kingshot_Utils.Features.Home;
using Kingshot_Utils.Features.Kingdoms;
using Kingshot_Utils.Features.Kvk;
using Kingshot_Utils.Features.Players;
using Kingshot_Utils.Features.GiftCodes;
using Kingshot_Utils.Features.GiftCodes.Redeem;
using Kingshot_Utils.Features.GiftCodes.Runs;
using Kingshot_Utils.Features.History;
using Kingshot_Utils.Localization;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.Models;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Accounts;
using Kingshot_Utils.Tests.GiftCodes;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Kingshot_Utils.Features.Schedule;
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
            new Kingshot_Utils.Features.Accounts.HomeKingdomResolver(
                new MemorySettings(settings),
                new Kingshot_Utils.Features.Accounts.CurrentVisitor(null),
                new Kingshot_Utils.Features.Accounts.UserHomeStore(null!)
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

    private static FakeMightPulseClient ConfiguredFake() => Populate(new FakeMightPulseClient());

    /// <summary>The kingdom 1241 / NAM fixtures, as MightPulse answers them at <see cref="Now"/>.</summary>
    private static FakeMightPulseClient Populate(FakeMightPulseClient fake)
    {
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

    private const string Gid = "123456789";
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, .. new byte[64]];

    /// <summary>Allows every feature except the listed keys.</summary>
    private sealed class Access(params string[] hidden) : IAccessService
    {
        public Task<FeatureGate> GateAsync(string featureKey, CancellationToken ct = default) =>
            Task.FromResult<FeatureGate>(hidden.Contains(featureKey) ? new FeatureGate.Hidden() : new FeatureGate.Allowed());

        public Task<bool> CanAsync(string featureKey, CancellationToken ct = default) => Task.FromResult(!hidden.Contains(featureKey));
    }

    /// <summary>Every read fails, as a broken settings store would.</summary>
    private sealed class BrokenSettings : ISiteSettingsService
    {
        public Task<SiteSettings> GetAsync(CancellationToken ct = default) => throw new InvalidOperationException("settings store is down");

        public Task SaveAsync(SiteSettings settings, CancellationToken ct = default) =>
            throw new InvalidOperationException("settings store is down");
    }

    /// <summary>A full site (real stores and services, fake MightPulse) with home 1241 / NAM on the site clock.</summary>
    private static async Task<RedeemEnv> FullSiteAsync()
    {
        var env = new RedeemEnv();
        Populate(env.MightPulse);
        await env.Configure(s => s with { HomeKingdomId = 1241, HomeAllianceTag = "NAM" });
        return env;
    }

    /// <summary>
    /// The home service as the page gets it, built from the site's own stores. <paramref name="userId"/> is the signed-in
    /// visitor; <paramref name="breakFeedAndCalendar"/> gives the feed and the calendar a settings store that throws.
    /// </summary>
    private static HomeService FullService(
        RedeemEnv env,
        IAccessService? access = null,
        long? userId = null,
        bool breakFeedAndCalendar = false
    )
    {
        var sp = env.Site.Services.CreateScope().ServiceProvider;
        var acc = access ?? new Access();
        var settings = sp.GetRequiredService<ISiteSettingsService>();
        var sideSettings = breakFeedAndCalendar ? new BrokenSettings() : settings;
        var links = sp.GetRequiredService<GovernorLinkStore>();
        var codes = sp.GetRequiredService<GiftCodeStore>();
        var redeem = sp.GetRequiredService<GiftRedeemService>();
        var visitor = new CurrentVisitor(
            userId is { } uid
                ? new ClaimsPrincipal(
                    new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, uid.ToString(CultureInfo.InvariantCulture))], "test")
                )
                : null
        );

        return new HomeService(
            new HomeKingdomResolver(
                sp.GetRequiredService<ISiteSettingsService>(),
                new CurrentVisitor(null),
                sp.GetRequiredService<UserHomeStore>()
            ),
            sp.GetRequiredService<AllianceService>(),
            sp.GetRequiredService<KingdomService>(),
            sp.GetRequiredService<KvkService>(),
            sp.GetRequiredService<EventsService>(),
            env.Clock,
            NullLogger<HomeService>.Instance,
            sp.GetRequiredService<HistoryService>(),
            visitor,
            links,
            sp.GetRequiredService<PlayerService>(),
            codes,
            redeem,
            new GameCalendarService(sp.GetRequiredService<IScheduleService>(), sp.GetRequiredService<EventTypeStore>(), sideSettings, env.Clock),
            new HomeFeedService(
                codes,
                sp.GetRequiredService<WatchlistStore>(),
                sp.GetRequiredService<HistoryService>(),
                acc,
                sideSettings,
                sp.GetRequiredService<IMemoryCache>(),
                env.Clock,
                NullLogger<HomeFeedService>.Instance
            ),
            new HomeClaimService(
                links,
                sp.GetRequiredService<Kingshot_Utils.Features.Me.IMeAccessor>(),
                sp.GetRequiredService<Kingshot_Utils.Features.Eligibility.IEligibility>(),
                sp.GetRequiredService<GiftCodePlayers>(),
                codes,
                settings,
                acc,
                sp.GetRequiredService<ClaimRunStore>(),
                sp.GetRequiredService<ClaimRunWorker>()
            ),
            settings,
            acc,
            schedule: sp.GetRequiredService<IScheduleService>()
        );
    }

    /// <summary>A signed-in claimant whose claim on <see cref="Gid"/> is approved, so the claimant's account is linked to it.</summary>
    private static async Task<UserSession> ApprovedClaimantAsync(RedeemEnv env, UserSession holder)
    {
        var claimant = await UserSession.SignedInAsync(env.Site, SignInFlowTests.Id("Google", "claimant", name: "Claimant"));
        var claims = env.Get<GovernorClaimStore>();
        var claim = await claims.CreateAsync(Gid, claimant.UserId!.Value, holder.UserId!.Value, null, Png, "image/png");
        Assert.Equal(ClaimDecisionResult.Done, await claims.ApproveAsync(claim.Id, null));
        return claimant;
    }

    [Fact]
    public async Task Configured_home_includes_war_room_feed_and_gift_card()
    {
        using var env = await FullSiteAsync();
        await env.Get<GiftCodeStore>().AddByOwnerAsync("GIFT01", null);
        var type = await env.Get<EventTypeStore>().FindBySlugAsync("swordland-showdown");
        await env.Get<EventStore>().CreateAsync(type!, env.Clock.GetUtcNow().AddHours(48).UtcDateTime, null, false);

        var vm = await FullService(env).GetAsync(default);

        Assert.Equal(3, vm.WarRoom!.Tiles.Count);
        Assert.Contains(vm.Feed, f => f.Kind == FeedKind.GiftCode && f.TitleArgs[0] == "GIFT01");
        Assert.Equal(1, vm.Gift!.ActiveCount);
        Assert.Equal("GIFT01", vm.Gift.NewestCode);
        Assert.True(vm.CalendarVisible);
    }

    [Fact]
    public async Task Calendar_hidden_still_gives_the_daily_reset_tile()
    {
        using var env = await FullSiteAsync();

        var vm = await FullService(env, new Access(EventFeatures.Calendar)).GetAsync(default);

        Assert.False(vm.CalendarVisible);
        Assert.Equal(3, vm.WarRoom!.Tiles.Count);
        // Next reset after 10:00 UTC on the 15th at the default 00:00.
        Assert.Equal(new DateTime(2026, 11, 16, 0, 0, 0, DateTimeKind.Utc), vm.WarRoom.Tiles.Single(t => t.IsDailyReset).UntilUtc);
    }

    [Fact]
    public async Task Gift_card_is_null_when_gift_codes_list_is_hidden()
    {
        using var env = await FullSiteAsync();
        await env.Get<GiftCodeStore>().AddByOwnerAsync("GIFT01", null);

        var vm = await FullService(env, new Access(GiftCodeFeatures.List)).GetAsync(default);

        Assert.Null(vm.Gift);
        Assert.DoesNotContain(vm.Feed, f => f.Kind == FeedKind.GiftCode);
    }

    [Fact]
    public async Task A_throwing_feed_or_calendar_does_not_break_the_other_sections()
    {
        using var env = await FullSiteAsync();
        await env.Get<GiftCodeStore>().AddByOwnerAsync("GIFT01", null);

        var vm = await FullService(env, breakFeedAndCalendar: true).GetAsync(default);

        Assert.Empty(vm.Feed);
        Assert.Equal(3, vm.WarRoom!.Tiles.Count);
        Assert.Equal(MightPulseStatus.Ok, vm.Kvk!.Status);
        Assert.Equal(MightPulseStatus.Ok, vm.Alliance!.Status);
        Assert.Equal(MightPulseStatus.Ok, vm.Kingdom!.Status);
        Assert.Equal(1, vm.Gift!.ActiveCount);
    }

    [Fact]
    public async Task Gift_card_case_follows_claim_eligibility_and_names_the_governor()
    {
        using var env = await FullSiteAsync();
        env.KnowPlayer(Gid, name: "Hero");
        var holder = await env.PlayerAsync(Gid, "holder");
        var claimant = await ApprovedClaimantAsync(env, holder);
        Assert.Equal(RegisterResult.Registered, (await env.Get<GiftCodePlayers>().RegisterSelfAsync(Gid)).Result);
        await env.PublishAsync("GIFT01");

        var vm = await FullService(env, userId: claimant.UserId).GetAsync(default);

        Assert.Equal(ClaimCase.Ready, vm.Gift!.Case);
        Assert.Equal("Hero", vm.Gift.GovernorName);
        Assert.Equal(1, vm.Gift.ToRedeem);
        Assert.Equal(10, vm.Gift.ClaimCap);
    }
}

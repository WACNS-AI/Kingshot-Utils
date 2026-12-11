using System.Globalization;
using Kingshot_Utils.Features.BearHunt;
using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Features.Schedule;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Events;

namespace Kingshot_Utils.Tests.Schedule;

public class ScheduleServiceTests
{
    private const int Kid = 1241;

    private static long Unix(DateTime utc) => new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)).ToUnixTimeSeconds();

    private static KingdomEventDto Api(string name, DateTime start, DateTime? end = null) =>
        new()
        {
            Name = name,
            BeginTs = Unix(start),
            EndTs = end is { } e ? Unix(e) : null,
        };

    private static void ApiEvents(EventsEnv env, params KingdomEventDto[] events) =>
        env.MightPulse.Events.Returns(new KingdomEventsDto { Ok = true, Kid = Kid, Categories = [new EventCategoryDto { Name = "Kingdom", Events = events }] });

    private static ScheduleQuery Window(EventsEnv env, double days = 7, Action<ScheduleQuery>? _ = null) => new(env.Now, env.Now.AddDays(days));

    /// <summary>Owner and API kinds only: the merge tests do not want the daily resets in the list.</summary>
    private static ScheduleQuery OwnerApi(EventsEnv env, double days = 7) =>
        new(env.Now, env.Now.AddDays(days), new HashSet<ScheduleKind> { ScheduleKind.OwnerEvent, ScheduleKind.ApiEvent });

    private static async Task<EventsEnv> NewEnvAsync()
    {
        var env = new EventsEnv();
        await env.Home();
        return env;
    }

    private static Task Sql(EventsEnv env, string sql, object? args = null) => env.Db.ExecuteAsync(sql, args);

    [Fact]
    public async Task Owner_and_api_events_of_the_same_type_within_the_tolerance_are_one_item_and_the_game_sets_the_time()
    {
        using var env = await NewEnvAsync();
        var owner = await env.EventAsync("bear-hunt", inHours: 48);
        await Sql(env, "UPDATE events SET api_name_key = 'bear hunt', api_kid = @kid WHERE id = @id", new { kid = Kid, id = owner.Id });
        var apiStart = owner.StartsUtc.AddMinutes(4);
        ApiEvents(env, Api("Bear  Hunt", apiStart, apiStart.AddMinutes(90)));

        var result = await env.Get<IScheduleService>().GetAsync(OwnerApi(env), default);

        var item = Assert.Single(result.Items, i => i.Kind == ScheduleKind.OwnerEvent);
        Assert.Equal([ScheduleKind.ApiEvent], item.AlsoFrom);
        Assert.Equal(owner.Id, item.EventId);
        Assert.Equal(owner.Code, item.SignupCode);
        Assert.Equal(apiStart, item.StartsUtc);
        Assert.Equal(apiStart.AddMinutes(90), item.EndsUtc);
        Assert.DoesNotContain(result.Items, i => i.Kind == ScheduleKind.ApiEvent);
        Assert.Equal(Kid, item.Kid);
    }

    [Fact]
    public async Task Owner_times_are_kept_when_the_setting_says_so_and_far_apart_items_stay_two()
    {
        using var env = await NewEnvAsync();
        var owner = await env.EventAsync("bear-hunt", inHours: 48);
        await Sql(env, "UPDATE events SET api_name_key = 'bear hunt', api_kid = @kid WHERE id = @id", new { kid = Kid, id = owner.Id });
        ApiEvents(env, Api("Bear Hunt", owner.StartsUtc.AddMinutes(3)));
        await env.Get<ISettings>().SetAsync("schedule.api_time_wins", "false", null);

        var kept = Assert.Single((await env.Get<IScheduleService>().GetAsync(OwnerApi(env), default)).Items);
        Assert.Equal(owner.StartsUtc, kept.StartsUtc);
        Assert.Equal([ScheduleKind.ApiEvent], kept.AlsoFrom);

        ApiEvents(env, Api("Bear Hunt", owner.StartsUtc.AddMinutes(30)));
        var two = (await env.Get<IScheduleService>().GetAsync(OwnerApi(env), default)).Items;
        Assert.Equal([ScheduleKind.OwnerEvent, ScheduleKind.ApiEvent], two.Select(i => i.Kind).ToList());

        await env.Get<ISettings>().SetAsync("schedule.dedupe_tolerance_minutes", "30", null);
        Assert.Single((await env.Get<IScheduleService>().GetAsync(OwnerApi(env), default)).Items);
    }

    [Fact]
    public async Task A_mapping_resolver_links_by_event_type_without_any_stored_link()
    {
        using var env = new EventsEnv();
        await env.Home();
        var owner = await env.EventAsync("swordland-showdown", inHours: 24);
        ApiEvents(env, Api("Swordland!", owner.StartsUtc));
        var service = Rebuild(env, new FixedResolver(owner.TypeId));

        var result = await service.GetAsync(OwnerApi(env), default);

        var item = Assert.Single(result.Items);
        Assert.Equal(ScheduleKind.OwnerEvent, item.Kind);
        Assert.Equal([ScheduleKind.ApiEvent], item.AlsoFrom);
    }

    private sealed class FixedResolver(long typeId) : IApiEventTypeResolver
    {
        public Task<long?> ResolveAsync(int kid, string nameKey, string? category, CancellationToken ct) => Task.FromResult<long?>(typeId);
    }

    private static ScheduleService Rebuild(EventsEnv env, IApiEventTypeResolver resolver)
    {
        var sources = new IScheduleSource[]
        {
            new ApiEventsSource(env.Get<IMightPulseClient>(), env.Get<ISiteSettingsService>(), env.Get<ISettings>(), resolver),
            env.Get<IEnumerable<IScheduleSource>>().Single(s => s.Kind == ScheduleKind.OwnerEvent),
        };
        return new ScheduleService(sources, env.Get<ISettings>(), env.Clock, env.Events, env.Signups, env.Get<BearHuntStore>());
    }

    [Fact]
    public async Task Items_sort_by_start_then_kind_order_then_key_and_the_order_is_a_setting()
    {
        using var env = await NewEnvAsync();
        var owner = await env.EventAsync("bear-hunt", inHours: 24);
        ApiEvents(env, Api("Zeta", owner.StartsUtc), Api("Alpha", owner.StartsUtc));
        var service = env.Get<IScheduleService>();

        var first = (await service.GetAsync(Window(env, 3), default)).Items.Where(i => i.Kind != ScheduleKind.DailyReset).ToList();
        Assert.Equal([ScheduleKind.ApiEvent, ScheduleKind.ApiEvent, ScheduleKind.OwnerEvent], first.Select(i => i.Kind).ToList());
        Assert.Equal(["Alpha", "Zeta"], first.Take(2).Select(i => i.Title).ToList()); // same kind: by key

        Assert.True((await env.Get<ISettings>().SetAsync("schedule.kind_order", "[\"owner\",\"api\",\"kvk\",\"hunt\",\"reset\"]", null)).Ok);
        var second = (await service.GetAsync(Window(env, 3), default)).Items.Where(i => i.Kind != ScheduleKind.DailyReset).ToList();
        Assert.Equal(ScheduleKind.OwnerEvent, second[0].Kind);
    }

    [Fact]
    public async Task The_kind_order_setting_must_name_every_kind_once()
    {
        using var env = await NewEnvAsync();
        var settings = env.Get<ISettings>();
        Assert.False((await settings.SetAsync("schedule.kind_order", "[\"owner\",\"api\"]", null)).Ok);
        Assert.False((await settings.SetAsync("schedule.kind_order", "[\"owner\",\"owner\",\"kvk\",\"hunt\",\"reset\"]", null)).Ok);
        Assert.False((await settings.SetAsync("schedule.kind_order", "[\"owner\",\"api\",\"kvk\",\"hunt\",\"zzz\"]", null)).Ok);
        Assert.True((await settings.SetAsync("schedule.kind_order", "[\"reset\",\"hunt\",\"owner\",\"api\",\"kvk\"]", null)).Ok);
    }

    [Fact]
    public async Task State_follows_the_clock_and_ended_and_cancelled_items_need_include_ended()
    {
        using var env = await NewEnvAsync();
        var live = await env.EventAsync("bear-hunt", inHours: -0.25); // 15 minutes ago, 30 minutes long
        var past = await env.EventAsync("swordland-showdown", inHours: -5);
        var cancelled = await env.EventAsync("bear-hunt", inHours: 5);
        await env.Events.SetCancelledAsync(cancelled.Id, true);
        var service = env.Get<IScheduleService>();

        var now = await service.GetAsync(Window(env, 2), default);
        Assert.Equal(live.Id, Assert.Single(now.Items, i => i.Kind == ScheduleKind.OwnerEvent).EventId);
        Assert.Equal(ScheduleState.Live, now.Items.Single(i => i.Kind == ScheduleKind.OwnerEvent).State);

        var all = await service.GetAsync(new ScheduleQuery(env.Now.AddHours(-8), env.Now.AddHours(8), IncludeEnded: true), default);
        var states = all.Items.Where(i => i.Kind == ScheduleKind.OwnerEvent).ToDictionary(i => i.EventId!.Value, i => i.State);
        Assert.Equal(ScheduleState.Ended, states[past.Id]);
        Assert.Equal(ScheduleState.Live, states[live.Id]);
        Assert.Equal(ScheduleState.Cancelled, states[cancelled.Id]);
    }

    [Fact]
    public async Task An_item_without_an_end_lasts_the_default_duration()
    {
        using var env = await NewEnvAsync();
        ApiEvents(env, Api("Open ended", env.Now.AddMinutes(-59)), Api("Over", env.Now.AddMinutes(-61)));
        var items = (await env.Get<IScheduleService>().GetAsync(new ScheduleQuery(env.Now.AddHours(-2), env.Now.AddHours(1), IncludeEnded: true), default)).Items;

        Assert.Equal(ScheduleState.Live, items.Single(i => i.Title == "Open ended").State);
        Assert.Equal(ScheduleState.Ended, items.Single(i => i.Title == "Over").State);

        await env.Get<ISettings>().SetAsync("schedule.default_duration_minutes", "120", null);
        var longer = (await env.Get<IScheduleService>().GetAsync(new ScheduleQuery(env.Now.AddHours(-2), env.Now.AddHours(1), IncludeEnded: true), default)).Items;
        Assert.Equal(ScheduleState.Live, longer.Single(i => i.Title == "Over").State);
    }

    [Fact]
    public async Task A_failed_source_leaves_the_rest_and_marks_the_result_partial()
    {
        using var env = await NewEnvAsync();
        await env.EventAsync("bear-hunt", inHours: 24);
        var service = env.Get<IScheduleService>();

        env.MightPulse.Events.Returns(MightPulseStatus.Unavailable);
        var down = await service.GetAsync(Window(env), default);
        Assert.True(down.Partial);
        Assert.Contains(down.Items, i => i.Kind == ScheduleKind.OwnerEvent);

        env.MightPulse.Events.Throws = new InvalidOperationException("boom");
        var boom = await service.GetAsync(Window(env), default);
        Assert.True(boom.Partial);
        Assert.Contains(boom.Items, i => i.Kind == ScheduleKind.OwnerEvent);

        env.MightPulse.Events.Throws = null;
        ApiEvents(env, Api("Fine", env.Now.AddHours(3)));
        Assert.False((await service.GetAsync(Window(env), default)).Partial);
    }

    [Fact]
    public async Task Source_ages_carry_the_data_time_of_the_stored_copy()
    {
        using var env = await NewEnvAsync();
        var dataTime = env.Clock.GetUtcNow().AddHours(-2);
        env.MightPulse.Events.Result = new MightPulseResult<KingdomEventsDto>(
            MightPulseStatus.Ok,
            new KingdomEventsDto { Categories = [] },
            DataTime: dataTime
        );

        var result = await env.Get<IScheduleService>().GetAsync(Window(env), default);

        Assert.Equal(dataTime, result.SourceAges[ScheduleKind.ApiEvent]);
        Assert.Null(result.SourceAges[ScheduleKind.OwnerEvent]);
    }

    [Fact]
    public async Task The_limit_the_window_and_the_kinds_are_honoured_and_come_from_settings()
    {
        using var env = await NewEnvAsync();
        for (var i = 0; i < 40; i++)
            await env.EventAsync(inHours: 1 + i);
        var service = env.Get<IScheduleService>();
        var owner = new HashSet<ScheduleKind> { ScheduleKind.OwnerEvent };

        Assert.Equal(30, (await service.GetAsync(new ScheduleQuery(env.Now, env.Now.AddDays(7), owner), default)).Items.Count);
        Assert.Equal(5, (await service.GetAsync(new ScheduleQuery(env.Now, env.Now.AddDays(7), owner, Limit: 5), default)).Items.Count);
        // Uncut: the caller (the schedule page's chips) filters and cuts itself, so every item in the window comes back.
        Assert.Equal(40, (await service.GetAsync(new ScheduleQuery(env.Now, env.Now.AddDays(7), owner, Limit: 5, Uncut: true), default)).Items.Count);

        await env.Get<ISettings>().SetAsync("schedule.max_items", "10", null);
        Assert.Equal(10, (await service.GetAsync(new ScheduleQuery(env.Now, env.Now.AddDays(7), owner), default)).Items.Count);

        await env.Get<ISettings>().SetAsync("schedule.window_days_max", "1", null);
        var clamped = await service.GetAsync(new ScheduleQuery(env.Now, env.Now.AddDays(30), owner, Limit: 100), default);
        Assert.All(clamped.Items, i => Assert.True(i.StartsUtc < env.Now.AddDays(1)));
        Assert.Equal(23, clamped.Items.Count); // starts at +1h .. +23h; +24h is the open end

        Assert.Empty((await service.GetAsync(new ScheduleQuery(env.Now, env.Now), default)).Items);
    }

    [Fact]
    public async Task Daily_resets_are_listed_as_instant_items_and_their_count_is_a_setting()
    {
        using var env = await NewEnvAsync();
        await env.Configure(s => s with { GameDailyResetUtc = "02:30" });
        var service = env.Get<IScheduleService>();
        var kinds = new HashSet<ScheduleKind> { ScheduleKind.DailyReset };

        var resets = (await service.GetAsync(new ScheduleQuery(env.Now, env.Now.AddDays(7), kinds), default)).Items;

        Assert.Equal([new DateTime(2026, 11, 16, 2, 30, 0), new DateTime(2026, 11, 17, 2, 30, 0)], resets.Select(r => r.StartsUtc).ToList());
        Assert.Equal(["reset:20261116", "reset:20261117"], resets.Select(r => r.Key).ToList());
        Assert.All(resets, r => Assert.Equal("Schedule.Reset.Item", r.TitleKey));

        await env.Get<ISettings>().SetAsync("schedule.reset_items", "4", null);
        Assert.Equal(4, (await service.GetAsync(new ScheduleQuery(env.Now, env.Now.AddDays(7), kinds), default)).Items.Count);
        await env.Get<ISettings>().SetAsync("schedule.reset_items", "0", null);
        Assert.Empty((await service.GetAsync(new ScheduleQuery(env.Now, env.Now.AddDays(7), kinds), default)).Items);
    }

    [Fact]
    public async Task Kvk_days_come_from_the_stored_scores_with_a_numeral_title()
    {
        using var env = await NewEnvAsync();
        env.MightPulse.KvkScores.Returns(
            new KvkScoresDto
            {
                Season = 7,
                Days =
                [
                    new KvkDayScoreDto { Day = 1, BeginTs = Unix(env.Now.AddHours(-30)), EndTs = Unix(env.Now.AddHours(-6)) },
                    new KvkDayScoreDto { Day = 2, BeginTs = Unix(env.Now.AddHours(-6)), EndTs = Unix(env.Now.AddHours(18)) },
                    new KvkDayScoreDto { Day = 3, BeginTs = Unix(env.Now.AddHours(18)), EndTs = Unix(env.Now.AddHours(42)) },
                    new KvkDayScoreDto { Day = 4 }, // no times yet: not listed
                ],
            }
        );

        var items = (await env.Get<IScheduleService>().GetAsync(Window(env, 3), default)).Items.Where(i => i.Kind == ScheduleKind.KvkDay).ToList();

        Assert.Equal(["kvk:1241:7:2", "kvk:1241:7:3"], items.Select(i => i.Key).ToList());
        Assert.Equal([ScheduleState.Live, ScheduleState.Upcoming], items.Select(i => i.State).ToList());
        Assert.Equal("KvK prep day II", items[0].Title);
        Assert.Equal("Kvk.Day.Item", items[0].TitleKey);
        var ended = (await env.Get<IScheduleService>().GetAsync(new ScheduleQuery(env.Now.AddDays(-2), env.Now.AddDays(3), IncludeEnded: true), default)).Items;
        Assert.Equal(ScheduleState.Ended, ended.Single(i => i.Key == "kvk:1241:7:1").State);
    }

    [Fact]
    public async Task Bear_hunts_not_linked_to_an_event_are_items_and_linked_ones_ride_on_their_event()
    {
        using var env = await NewEnvAsync();
        var hunts = env.Get<BearHuntStore>();
        var alone = await hunts.CreateAsync(env.Now.AddHours(10), 2, null, null);
        var ev = await env.EventAsync("bear-hunt", inHours: 20);
        var linked = await hunts.CreateAsync(ev.StartsUtc, 1, null, ev.Id);

        var items = (await env.Get<IScheduleService>().GetAsync(Window(env), default)).Items;

        var hunt = Assert.Single(items, i => i.Kind == ScheduleKind.BearHunt);
        Assert.Equal(alone.Id, hunt.HuntId);
        Assert.Equal($"hunt:{alone.Id}", hunt.Key);
        Assert.Equal("Bear Hunt", hunt.Title);
        var folded = Assert.Single(items, i => i.Kind == ScheduleKind.OwnerEvent);
        Assert.Equal(linked.Id, folded.HuntId);
    }

    [Fact]
    public async Task Owner_events_include_the_starts_a_recurrence_has_not_created_yet()
    {
        using var env = await NewEnvAsync();
        var bear = await env.TypeAsync("bear-hunt");
        var rule = new Recurrence(RecurrenceKind.Weekly, 1, Recurrence.Bit(DayOfWeek.Saturday), null, new TimeOnly(20, 0), "Asia/Riyadh", new DateOnly(2026, 11, 1), null);
        await env.Types.SaveAsync(bear with { Recurrence = rule });

        var items = (await env.Get<IScheduleService>().GetAsync(Window(env, 21), default)).Items.Where(i => i.Kind == ScheduleKind.OwnerEvent).ToList();

        Assert.Equal([new DateTime(2026, 11, 21, 17, 0, 0), new DateTime(2026, 11, 28, 17, 0, 0), new DateTime(2026, 12, 5, 17, 0, 0)], items.Select(i => i.StartsUtc).ToList());
        Assert.All(items, i => Assert.Null(i.EventId));
        Assert.StartsWith("evt:t", items[0].Key, StringComparison.Ordinal);
        Assert.Equal(bear.Id, items[0].EventTypeId);
    }

    [Fact]
    public async Task Find_returns_an_item_by_its_stable_key_and_null_for_anything_else()
    {
        using var env = await NewEnvAsync();
        var owner = await env.EventAsync("bear-hunt", inHours: 24);
        await Sql(env, "UPDATE events SET api_name_key = 'bear hunt', api_kid = @kid WHERE id = @id", new { kid = Kid, id = owner.Id });
        ApiEvents(env, Api("Bear Hunt", owner.StartsUtc), Api("Other", env.Now.AddHours(30)));
        var hunt = await env.Get<BearHuntStore>().CreateAsync(env.Now.AddHours(40), null, null, null);
        var service = env.Get<IScheduleService>();

        Assert.Equal(owner.Id, (await service.FindAsync($"evt:{owner.Id}", default))!.EventId);
        var other = (await service.FindAsync(ScheduleKeys.Api(Kid, "other", env.Now.AddHours(30)), default))!;
        Assert.Equal(ScheduleKind.ApiEvent, other.Kind);
        // The API key of an event that was folded into the owner's finds the owner's item.
        Assert.Equal(owner.Id, (await service.FindAsync(ScheduleKeys.Api(Kid, "bear hunt", owner.StartsUtc), default))!.EventId);
        Assert.Equal(hunt.Id, (await service.FindAsync($"hunt:{hunt.Id}", default))!.HuntId);
        Assert.NotNull(await service.FindAsync("reset:20261116", default));

        Assert.Null(await service.FindAsync("evt:999999", default));
        Assert.Null(await service.FindAsync("hunt:999999", default));
        Assert.Null(await service.FindAsync("reset:20301231", default));
        Assert.Null(await service.FindAsync("nonsense", default));
        Assert.Null(await service.FindAsync("", default));
        Assert.Null(await service.FindAsync("api:x", default));
    }

    [Fact]
    public async Task Next_and_live_now()
    {
        using var env = await NewEnvAsync();
        var live = await env.EventAsync("bear-hunt", inHours: -0.25);
        var soon = await env.EventAsync("swordland-showdown", inHours: 3);
        ApiEvents(env, Api("Later", env.Now.AddHours(6)));
        var service = env.Get<IScheduleService>();

        Assert.Equal(live.Id, (await service.LiveNowAsync(null, default))!.EventId);
        Assert.Equal(soon.Id, (await service.NextAsync(ScheduleKind.OwnerEvent, null, default))!.EventId);
        Assert.Equal("Later", (await service.NextAsync(ScheduleKind.ApiEvent, Kid, default))!.Title);
        Assert.Equal(soon.Id, (await service.NextAsync(null, null, default))!.EventId);
        Assert.Null(await service.NextAsync(ScheduleKind.BearHunt, null, default));
    }

    [Fact]
    public async Task The_mine_filter_keeps_events_the_governor_signed_up_for()
    {
        using var env = await NewEnvAsync();
        var type = await env.TypeAsync("swordland-showdown");
        env.KnowPlayer("123456789");
        var mine = await env.EventAsync("swordland-showdown", inHours: 10);
        await env.EventAsync("swordland-showdown", inHours: 20);
        await env.Signups.AddByOwnerAsync(mine, type, new SignupInput("123456789", null, null, null, null, null));

        var items = (await env.Get<IScheduleService>().GetAsync(OwnerApi(env) with { GovernorId = "123456789" }, default)).Items;

        Assert.Equal(mine.Id, Assert.Single(items).EventId);
        Assert.Empty((await env.Get<IScheduleService>().GetAsync(OwnerApi(env) with { GovernorId = "987654321" }, default)).Items);
    }

    [Fact]
    public async Task Cancelled_events_do_not_use_up_the_limit()
    {
        using var env = await NewEnvAsync();
        for (var i = 0; i < 3; i++)
            await env.Events.SetCancelledAsync((await env.EventAsync(inHours: 1 + i)).Id, true);
        var live = new[] { await env.EventAsync(inHours: 10), await env.EventAsync(inHours: 11) };

        var items = (await env.Get<IScheduleService>().GetAsync(OwnerApi(env) with { Limit = 2 }, default)).Items;

        Assert.Equal(live.Select(e => e.Id), items.Select(i => i.EventId!.Value));
    }

    [Fact]
    public async Task The_mine_filter_is_applied_before_the_limit()
    {
        using var env = await NewEnvAsync();
        var type = await env.TypeAsync("swordland-showdown");
        for (var i = 0; i < 3; i++)
            await env.EventAsync("swordland-showdown", inHours: 1 + i);
        env.KnowPlayer("123456789");
        var mine = await env.EventAsync("swordland-showdown", inHours: 20);
        await env.Signups.AddByOwnerAsync(mine, type, new SignupInput("123456789", null, null, null, null, null));

        var items = (await env.Get<IScheduleService>().GetAsync(OwnerApi(env) with { GovernorId = "123456789", Limit = 1 }, default)).Items;

        Assert.Equal(mine.Id, Assert.Single(items).EventId);
    }

    [Fact]
    public async Task Find_is_not_cut_by_the_display_limits()
    {
        using var env = await NewEnvAsync();
        await env.Get<ISettings>().SetAsync("schedule.max_items", "5", null);
        var start = env.Now.AddHours(30);
        for (var i = 0; i < 8; i++)
            ApiEvents(env, Enumerable.Range(0, 8).Select(n => Api("Same time " + n, start)).ToArray());

        var found = await env.Get<IScheduleService>().FindAsync(ScheduleKeys.Api(Kid, "same time 7", start), default);

        Assert.Equal("Same time 7", found?.Title);
    }

    [Fact]
    public void Keys_are_stable_and_short_enough_for_a_varchar()
    {
        var longName = new string('x', 400);
        var key = ScheduleKeys.Api(1241, ScheduleKeys.NormalizeName(longName), new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc));
        Assert.True(key.Length <= 255);
        Assert.Equal("swordland showdown", ScheduleKeys.NormalizeName("  Swordland:   Showdown "));
        Assert.Equal("bear hunt", ScheduleKeys.NormalizeName("  Bear\tHunt  "));
        Assert.Equal(ScheduleKind.KvkDay, ScheduleKeys.KindOf("kvk:1:2:3"));
        Assert.Null(ScheduleKeys.KindOf("xyz:1"));
        Assert.Equal("bear hunt", ScheduleKeys.ApiNameOf(ScheduleKeys.Api(1, "bear hunt", DateTime.UnixEpoch)));
        Assert.Equal(1241, ScheduleKeys.KidOf("kvk:1241:7:2"));
    }

    [Fact]
    public void Every_schedule_setting_has_the_spec_default_and_range()
    {
        var defs = ScheduleSettings.Definitions.ToDictionary(d => d.Key);
        Assert.Equal(30, defs["schedule.max_items"].Default);
        Assert.Equal((5.0, 200.0), (defs["schedule.max_items"].Min!.Value, defs["schedule.max_items"].Max!.Value));
        Assert.Equal(60, defs["schedule.window_days_max"].Default);
        Assert.Equal(60, defs["schedule.default_duration_minutes"].Default);
        Assert.Equal(5, defs["schedule.dedupe_tolerance_minutes"].Default);
        Assert.Equal(true, defs["schedule.api_time_wins"].Default);
        Assert.Equal(["kvk", "api", "owner", "hunt", "reset"], (string[])defs["schedule.kind_order"].Default);
        Assert.Equal(2, defs["schedule.reset_items"].Default);
        Assert.All(defs.Values, d => Assert.Equal("schedule", d.Group));
    }

    [Fact]
    public void The_ranks_follow_the_order_and_a_forgotten_kind_comes_last()
    {
        var ranks = ScheduleSettings.KindRanks(["owner", "api"]);
        Assert.True(ranks[ScheduleKind.OwnerEvent] < ranks[ScheduleKind.ApiEvent]);
        Assert.True(ranks[ScheduleKind.ApiEvent] < ranks[ScheduleKind.KvkDay]);
        Assert.Equal(5, ranks.Count);
    }

    [Fact]
    public async Task A_reminder_lead_on_the_event_overrides_the_site_setting()
    {
        using var env = await NewEnvAsync();
        var early = await env.EventAsync("bear-hunt", inHours: 100.0 / 60); // in 100 minutes
        var normal = await env.EventAsync("swordland-showdown", inHours: 100.0 / 60);
        await Sql(env, "UPDATE events SET reminder_minutes = 120 WHERE id = @id", new { id = early.Id });

        var due = await env.Events.DueForReminderAsync(env.Now, 30);

        Assert.Equal([early.Id], due.Select(e => e.Id).ToList());
        Assert.Equal(120, due[0].ReminderMinutes);
        Assert.DoesNotContain(due, e => e.Id == normal.Id);
        Assert.Equal([early.Id, normal.Id], (await env.Events.DueForReminderAsync(env.Now, 120)).Select(e => e.Id).Order().ToList());
    }

    [Fact]
    public async Task New_events_remember_their_origin()
    {
        using var env = await NewEnvAsync();
        var type = await env.TypeAsync("bear-hunt");
        var byHand = (await env.Events.CreateAsync(type, env.Now.AddHours(5), null, fromRule: false))!;
        var byRule = (await env.Events.CreateAsync(type, env.Now.AddHours(6), null, fromRule: true))!;

        Assert.Equal(EventOrigin.Owner, byHand.Origin);
        Assert.Equal(EventOrigin.Rule, byRule.Origin);
        Assert.Null(byHand.ApiNameKey);
        Assert.Null(byHand.ReminderMinutes);
    }

    [Fact]
    public async Task The_recurrence_survives_a_save_and_a_read()
    {
        using var env = await NewEnvAsync();
        var bear = await env.TypeAsync("bear-hunt");
        var rule = new Recurrence(
            RecurrenceKind.Weekly, 2, (byte)(Recurrence.Bit(DayOfWeek.Saturday) | Recurrence.Bit(DayOfWeek.Monday)), null,
            new TimeOnly(20, 15), "Asia/Riyadh", new DateOnly(2026, 12, 1), new DateOnly(2027, 6, 30)
        );
        await env.Types.SaveAsync(bear with { Recurrence = rule });
        Assert.Equal(rule, (await env.Types.GetAsync(bear.Id))!.Recurrence);

        var monthly = new Recurrence(RecurrenceKind.Monthly, 3, 0, 0, new TimeOnly(1, 0), "UTC", new DateOnly(2026, 12, 1), null);
        await env.Types.SaveAsync(bear with { Recurrence = monthly });
        Assert.Equal(monthly, (await env.Types.GetAsync(bear.Id))!.Recurrence);

        var legacy = new RepeatRule(4, new DateTime(2026, 11, 20, 18, 0, 0, DateTimeKind.Utc));
        await env.Types.SaveAsync(bear with { Recurrence = legacy.ToRecurrence() });
        var read = (await env.Types.GetAsync(bear.Id))!;
        Assert.Equal(legacy, read.Repeat);
        Assert.Equal(4, await env.Db.ExecuteScalarAsync<long>("SELECT repeat_every_days FROM event_types WHERE id = @id", new { id = bear.Id }));

        await env.Types.SaveAsync(bear with { Recurrence = null });
        Assert.Null((await env.Types.GetAsync(bear.Id))!.Recurrence);
        Assert.Null(await env.Db.ExecuteScalarAsync<long?>("SELECT repeat_every_days FROM event_types WHERE id = @id", new { id = bear.Id }));
    }

    [Fact]
    public async Task The_job_creates_events_from_a_zoned_recurrence()
    {
        using var env = await NewEnvAsync();
        var bear = await env.TypeAsync("bear-hunt");
        var rule = new Recurrence(RecurrenceKind.EveryNDays, 1, 0, null, new TimeOnly(20, 0), "Asia/Riyadh", new DateOnly(2026, 11, 1), null);
        await env.Types.SaveAsync(bear with { Recurrence = rule });
        await env.Configure(s => s with { EventCreateAheadHours = 48 });

        var tick = await env.NewJob().TickAsync(env.Now, CancellationToken.None);

        Assert.Equal(2, tick.Created); // 17:00 UTC today (after 10:00) and tomorrow
        var made = await env.Db.QueryAsync<DateTime>("SELECT starts_utc FROM events WHERE type_id = @t ORDER BY starts_utc", new { t = bear.Id });
        Assert.Equal([new DateTime(2026, 11, 15, 17, 0, 0), new DateTime(2026, 11, 16, 17, 0, 0)], made.ToList());
        Assert.Equal(2, await env.Db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM events WHERE origin = 'rule'"));
        _ = CultureInfo.InvariantCulture;
    }
}

using Kingshot_Utils.Data;
using Kingshot_Utils.Features.BearHunt;
using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Features.Schedule;
using Kingshot_Utils.Jobs;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Events;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Schedule;

/// <summary>The API-event mapping job against the test database: creating, adopting, moving, skipping, reporting. Needs MySQL.</summary>
public class ScheduleMappingJobTests
{
    private const int Kid = 1241;

    private static long Unix(DateTime utc) => new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)).ToUnixTimeSeconds();

    private static void ApiEvents(EventsEnv env, params KingdomEventDto[] events) =>
        env.MightPulse.Events.Returns(new KingdomEventsDto { Ok = true, Kid = Kid, Categories = [new EventCategoryDto { Name = "Kingdom", Events = events }] });

    private static KingdomEventDto Api(string name, DateTime start, DateTime? end = null) =>
        new()
        {
            Name = name,
            BeginTs = Unix(start),
            EndTs = end is { } e ? Unix(e) : null,
        };

    private static async Task<EventsEnv> NewEnvAsync()
    {
        var env = new EventsEnv();
        await env.Home();
        return env;
    }

    private static async Task<long> MapAsync(
        EventsEnv env,
        string pattern,
        string typeSlug = "bear-hunt",
        bool createEvent = true,
        bool createHunt = false,
        int? lead = null,
        MappingMatchKind kind = MappingMatchKind.Exact
    )
    {
        var type = await env.TypeAsync(typeSlug);
        var id = await env.Get<ScheduleMappingStore>().AddAsync(new ScheduleMapping(0, kind, pattern, null, type.Id, createEvent, createHunt, lead, true, 0));
        return id!.Value;
    }

    private static Task<MappingRun> RunAsync(EventsEnv env) => env.Get<ScheduleMappingJob>().RunAsync(env.Now, default);

    private static Task<IReadOnlyList<EventInstance>> AllEventsAsync(EventsEnv env) => env.Events.RecentAsync(env.Now.AddYears(-1), 100);

    [Fact]
    public async Task A_mapped_name_makes_one_event_and_one_hunt_and_a_second_run_makes_no_more()
    {
        using var env = await NewEnvAsync();
        await MapAsync(env, "Bear Hunt", createHunt: true);
        var start = env.Now.AddDays(2);
        ApiEvents(env, Api("Bear  Hunt", start, start.AddMinutes(30)));

        var first = await RunAsync(env);
        Assert.Equal((1, 0, 0, 1), (first.Created, first.Adopted, first.Moved, first.Hunts));
        var second = await RunAsync(env);
        Assert.Equal((0, 0, 0, 0), (second.Created, second.Adopted, second.Moved, second.Hunts));

        var ev = Assert.Single(await AllEventsAsync(env));
        Assert.Equal(EventOrigin.Api, ev.Origin);
        Assert.Equal(("bear hunt", Kid, start), (ev.ApiNameKey, ev.ApiKid, ev.StartsUtc));
        var hunts = env.Get<BearHuntStore>();
        Assert.Equal(1, await hunts.CountAsync());
        Assert.True((await hunts.HuntIdsByEventAsync([ev.Id])).ContainsKey(ev.Id));
        Assert.Single(env.Raised.All.OfType<EventScheduled>());
    }

    [Fact]
    public async Task The_game_end_time_is_used_when_it_wins_and_the_type_length_when_it_does_not()
    {
        using var env = await NewEnvAsync();
        await MapAsync(env, "Bear Hunt");
        var type = await env.TypeAsync("bear-hunt");
        var start = env.Now.AddDays(2);
        ApiEvents(env, Api("Bear Hunt", start, start.AddMinutes(25)));
        await RunAsync(env);
        Assert.Equal(start.AddMinutes(25), Assert.Single(await AllEventsAsync(env)).EndsUtc);

        using var other = await NewEnvAsync();
        await MapAsync(other, "Bear Hunt");
        await other.Get<ISettings>().SetAsync("schedule.api_time_wins", "false", null);
        ApiEvents(other, Api("Bear Hunt", start, start.AddMinutes(25)));
        await RunAsync(other);
        Assert.Equal(start.AddMinutes(type.DurationMinutes), Assert.Single(await AllEventsAsync(other)).EndsUtc);
    }

    [Fact]
    public async Task An_event_the_repeat_rule_already_made_is_adopted_not_duplicated()
    {
        using var env = await NewEnvAsync();
        await MapAsync(env, "Bear Hunt", lead: 15);
        var made = await env.EventAsync("bear-hunt", inHours: 48);
        ApiEvents(env, Api("Bear Hunt", made.StartsUtc.AddMinutes(3)));

        var run = await RunAsync(env);

        Assert.Equal((0, 1), (run.Created, run.Adopted));
        var ev = Assert.Single(await AllEventsAsync(env));
        Assert.Equal(made.Id, ev.Id);
        Assert.Equal(("bear hunt", Kid, 15), (ev.ApiNameKey, ev.ApiKid, ev.ReminderMinutes));
        Assert.Equal(EventOrigin.Owner, ev.Origin); // origin is unchanged
        Assert.Equal(made.StartsUtc, ev.StartsUtc); // and so is its time: the schedule merge lets the game's time win
    }

    [Fact]
    public async Task An_event_the_owner_cancelled_is_not_brought_back()
    {
        using var env = await NewEnvAsync();
        await MapAsync(env, "Bear Hunt");
        var start = env.Now.AddDays(2);
        ApiEvents(env, Api("Bear Hunt", start));
        await RunAsync(env);
        var ev = Assert.Single(await AllEventsAsync(env));
        await env.Events.SetCancelledAsync(ev.Id, true);

        var run = await RunAsync(env);

        Assert.Equal(0, run.Created);
        var after = Assert.Single(await AllEventsAsync(env));
        Assert.True(after.Cancelled);
    }

    [Fact]
    public async Task A_start_the_game_moved_two_hours_moves_the_event_once_and_raises_one_rescheduled()
    {
        using var env = await NewEnvAsync();
        await MapAsync(env, "Bear Hunt", createHunt: true);
        var start = env.Now.AddDays(2);
        ApiEvents(env, Api("Bear Hunt", start));
        await RunAsync(env);
        var ev = Assert.Single(await AllEventsAsync(env));
        await env.Events.MarkRemindedAsync(ev.Id);

        ApiEvents(env, Api("Bear Hunt", start.AddHours(2)));
        var run = await RunAsync(env);
        var again = await RunAsync(env);

        Assert.Equal((1, 0), (run.Moved, again.Moved));
        var moved = Assert.Single(await AllEventsAsync(env));
        Assert.Equal(ev.Id, moved.Id);
        Assert.Equal(start.AddHours(2), moved.StartsUtc);
        Assert.Null(moved.RemindedUtc);
        var raised = Assert.Single(env.Raised.All.OfType<EventRescheduled>());
        Assert.Equal((ev.Id, ev.Code, start, start.AddHours(2)), (raised.EventId, raised.Code, raised.OldStartsUtc, raised.NewStartsUtc));
        var hunt = Assert.Single(await env.Get<BearHuntStore>().RecentAsync(10));
        Assert.Equal(start.AddHours(2), hunt.HuntUtc);
    }

    [Fact]
    public async Task A_move_onto_a_start_the_type_already_has_is_skipped_and_nothing_is_raised()
    {
        using var env = await NewEnvAsync();
        await MapAsync(env, "Bear Hunt");
        var start = env.Now.AddDays(2);
        ApiEvents(env, Api("Bear Hunt", start));
        await RunAsync(env);
        var type = await env.TypeAsync("bear-hunt");
        var taken = start.AddHours(2);
        await env.Events.CreateAsync(type, taken, null, false);

        ApiEvents(env, Api("Bear Hunt", taken));
        var run = await RunAsync(env);

        Assert.Equal((0, 0), (run.Moved, run.Created));
        Assert.Empty(env.Raised.All.OfType<EventRescheduled>());
        Assert.Equal(2, (await AllEventsAsync(env)).Count);
    }

    [Fact]
    public async Task An_event_the_owner_took_over_never_moves_and_no_second_one_is_made()
    {
        using var env = await NewEnvAsync();
        await MapAsync(env, "Bear Hunt");
        var start = env.Now.AddDays(2);
        ApiEvents(env, Api("Bear Hunt", start));
        await RunAsync(env);
        var ev = Assert.Single(await AllEventsAsync(env));
        await env.Db.ExecuteAsync("UPDATE events SET origin = 'owner' WHERE id = @id", new { id = ev.Id });

        ApiEvents(env, Api("Bear Hunt", start.AddHours(2)));
        var run = await RunAsync(env);

        Assert.Equal((0, 0), (run.Moved, run.Created));
        Assert.Equal(start, Assert.Single(await AllEventsAsync(env)).StartsUtc);
        Assert.Empty(env.Raised.All.OfType<EventRescheduled>());
    }

    [Fact]
    public async Task A_mapping_lead_makes_the_reminder_fire_that_many_minutes_before()
    {
        using var env = await NewEnvAsync();
        await MapAsync(env, "Bear Hunt", lead: 15);
        var start = env.Now.AddDays(2);
        ApiEvents(env, Api("Bear Hunt", start));
        await RunAsync(env);
        var job = env.NewJob();

        await job.TickAsync(start.AddMinutes(-16), default);
        Assert.Empty(env.Raised.All.OfType<EventStartingSoon>());
        await job.TickAsync(start.AddMinutes(-14), default);
        Assert.Single(env.Raised.All.OfType<EventStartingSoon>());
    }

    [Fact]
    public async Task An_unmapped_name_is_noted_once_with_a_growing_count_and_leaves_the_list_when_mapped()
    {
        using var env = await NewEnvAsync();
        var start = env.Now.AddDays(2);
        ApiEvents(env, Api("Mystery Event", start));
        var queue = env.Get<IScheduleMappingQueue>();

        var first = await RunAsync(env);
        await RunAsync(env);
        await RunAsync(env);

        Assert.Equal(1, first.Unmapped);
        var listed = Assert.Single((await queue.ListUnmappedAsync(new Kingshot_Utils.Paging.PageRequest(1, 20), default)).Items);
        Assert.Equal(("mystery event", Kid, 3), (listed.NameKey, listed.Kid, listed.SeenCount));
        Assert.Equal(1, await queue.CountUnmappedAsync(default));
        var seen = Assert.Single(env.Raised.All.OfType<UnmappedApiEventSeen>());
        Assert.Equal(("mystery event", Kid), (seen.NameKey, seen.Kid));

        await MapAsync(env, "Mystery Event");
        Assert.Equal(0, await queue.CountUnmappedAsync(default));
        await RunAsync(env);
        Assert.Equal(0L, await env.Db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM schedule_unmapped"));
    }

    [Fact]
    public async Task A_dismissed_name_is_not_counted_and_old_names_are_pruned_daily()
    {
        using var env = await NewEnvAsync();
        ApiEvents(env, Api("Mystery Event", env.Now.AddDays(2)));
        await RunAsync(env);
        var store = env.Get<ScheduleMappingStore>();
        await store.DismissAsync("mystery event", Kid, true);
        Assert.Equal(0, await env.Get<IScheduleMappingQueue>().CountUnmappedAsync(default));

        env.Clock.Advance(TimeSpan.FromHours(25)); // the prune runs once a day
        await env.Db.ExecuteAsync("UPDATE schedule_unmapped SET last_seen_utc = @old", new { old = env.Now.AddDays(-91) });
        ApiEvents(env); // nothing listed now
        await RunAsync(env);
        Assert.Equal(0L, await env.Db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM schedule_unmapped"));
    }

    [Fact]
    public async Task A_hunt_only_mapping_makes_one_hunt_with_no_event()
    {
        using var env = await NewEnvAsync();
        await MapAsync(env, "Bear Hunt", createEvent: false, createHunt: true);
        ApiEvents(env, Api("Bear Hunt", env.Now.AddDays(2)));

        await RunAsync(env);
        await RunAsync(env);

        Assert.Empty(await AllEventsAsync(env));
        var hunt = Assert.Single(await env.Get<BearHuntStore>().RecentAsync(10));
        Assert.Null(hunt.EventId);
    }

    [Fact]
    public async Task Only_starts_inside_the_ahead_window_are_mapped_and_the_window_is_a_setting()
    {
        using var env = await NewEnvAsync();
        await MapAsync(env, "Bear Hunt");
        ApiEvents(env, Api("Bear Hunt", env.Now.AddDays(10)), Api("Bear Hunt", env.Now.AddDays(20)));
        await RunAsync(env);
        Assert.Single(await AllEventsAsync(env));

        await env.Get<ISettings>().SetAsync("schedule.mapping_ahead_days", "30", null);
        await RunAsync(env);
        Assert.Equal(2, (await AllEventsAsync(env)).Count);
    }

    [Fact]
    public async Task Only_the_listed_kingdoms_are_read_and_with_none_listed_the_home_kingdom_is()
    {
        using var env = await NewEnvAsync();
        ApiEvents(env, Api("Mystery Event", env.Now.AddDays(1)));
        await RunAsync(env);
        Assert.Equal(1, env.MightPulse.Events.Calls);

        await env.Get<ISettings>().SetAsync("schedule.mapped_kingdoms", "[1241, 1300]", null);
        await RunAsync(env);
        Assert.Equal(3, env.MightPulse.Events.Calls);
    }

    [Fact]
    public async Task A_source_that_is_down_changes_nothing_and_a_stored_copy_is_never_refetched()
    {
        using var env = await NewEnvAsync();
        await MapAsync(env, "Bear Hunt");
        var run = await RunAsync(env); // the fake answers "not found"
        Assert.Equal((0, 0, 0), (run.Created, run.Moved, run.Unmapped));
        Assert.Empty(env.MightPulse.Events.Priorities.Where(p => p != Kingshot_Utils.MightPulse.CallPriority.Background));
    }

    [Fact]
    public async Task A_paused_job_does_not_run_and_the_overview_row_records_a_run()
    {
        using var env = await NewEnvAsync();
        await MapAsync(env, "Bear Hunt");
        ApiEvents(env, Api("Bear Hunt", env.Now.AddDays(2)));
        var status = new JobStatus(env.Db, env.Clock);
        var job = new ScheduleMappingJob(
            env.MightPulse,
            env.Get<ISettings>(),
            env.Get<ISiteSettingsService>(),
            env.Types,
            env.Events,
            env.Get<BearHuntStore>(),
            env.Get<ScheduleMappingStore>(),
            env.Get<Kingshot_Utils.DomainEvents.IDomainEventPublisher>(),
            env.Clock,
            null,
            null,
            status
        );

        await status.SetStateAsync(JobNames.ScheduleMapping, JobState.Paused, null, null);
        Assert.Null(await job.TickAsync(env.Clock.GetUtcNow(), default));
        Assert.Empty(await AllEventsAsync(env));

        await status.HeartbeatAsync(JobNames.ScheduleMapping, null, null); // Resume
        var run = await job.TickAsync(env.Clock.GetUtcNow(), default);
        Assert.Equal(1, run!.Created);
        Assert.Equal(JobState.Idle, await status.StateOfAsync(JobNames.ScheduleMapping));

        // Not due again until the tick has passed.
        Assert.Null(await job.TickAsync(env.Clock.GetUtcNow().AddMinutes(2), default));
        env.Clock.Advance(TimeSpan.FromMinutes(6));
        Assert.NotNull(await job.TickAsync(env.Clock.GetUtcNow(), default));
    }

    [Fact]
    public async Task A_mapping_resolver_answers_with_the_first_match_and_forgets_on_invalidate()
    {
        using var env = await NewEnvAsync();
        var resolver = env.Get<MappingApiEventTypeResolver>();
        Assert.Null(await resolver.ResolveAsync(Kid, "bear hunt", null, default));

        var id = await MapAsync(env, "Bear Hunt");
        Assert.Null(await resolver.ResolveAsync(Kid, "bear hunt", null, default)); // still cached
        resolver.Invalidate();
        Assert.Equal((await env.TypeAsync("bear-hunt")).Id, await resolver.ResolveAsync(Kid, "bear hunt", null, default));

        await env.Get<ScheduleMappingStore>().SetEnabledAsync(id, false);
        resolver.Invalidate();
        Assert.Null(await resolver.ResolveAsync(Kid, "bear hunt", null, default));
    }

    [Fact]
    public async Task Mappings_keep_their_order_and_move_up_and_down()
    {
        using var env = await NewEnvAsync();
        var store = env.Get<ScheduleMappingStore>();
        var a = await MapAsync(env, "a");
        var b = await MapAsync(env, "b");
        var c = await MapAsync(env, "c");

        Assert.Equal([a, b, c], (await store.AllAsync()).Select(m => m.Id));
        Assert.True(await store.MoveAsync(c, -1));
        Assert.Equal([a, c, b], (await store.AllAsync()).Select(m => m.Id));
        Assert.False(await store.MoveAsync(a, -1));
        Assert.False(await store.MoveAsync(b, 1));
        Assert.True(await store.DeleteAsync(c));
        Assert.Equal([a, b], (await store.AllAsync()).Select(m => m.Id));
    }
}

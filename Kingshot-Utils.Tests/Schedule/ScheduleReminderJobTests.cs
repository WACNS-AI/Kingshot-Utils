using Kingshot_Utils.Features.Schedule;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Events;

namespace Kingshot_Utils.Tests.Schedule;

/// <summary>The reminder job: ScheduleItemStartingSoon once per item and lead, KvkDayEnded once per day. Needs MySQL.</summary>
public class ScheduleReminderJobTests
{
    private const int Kid = 1241;

    private static long Unix(DateTime utc) => new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)).ToUnixTimeSeconds();

    private static void ApiEvents(EventsEnv env, params (string Name, DateTime Start)[] events) =>
        env.MightPulse.Events.Returns(
            new KingdomEventsDto
            {
                Ok = true,
                Kid = Kid,
                Categories = [new EventCategoryDto { Name = "Kingdom", Events = events.Select(e => new KingdomEventDto { Name = e.Name, BeginTs = Unix(e.Start) }).ToList() }],
            }
        );

    private static async Task<EventsEnv> NewEnvAsync()
    {
        var env = new EventsEnv();
        await env.Home();
        return env;
    }

    private static ScheduleReminderJob Job(EventsEnv env) => env.Get<ScheduleReminderJob>();

    [Fact]
    public async Task An_api_event_is_announced_once_when_it_comes_within_its_lead_and_not_again()
    {
        using var env = await NewEnvAsync();
        var start = env.Now.AddMinutes(60);
        ApiEvents(env, ("Mystery Event", start));

        await Job(env).RunAsync(env.Now, default); // 60 minutes away: lead is 30
        Assert.Empty(env.Raised.All.OfType<ScheduleItemStartingSoon>());

        var near = env.Now.AddMinutes(40);
        env.Clock.Advance(TimeSpan.FromMinutes(40));
        var first = await Job(env).RunAsync(near, default);
        var second = await Job(env).RunAsync(near.AddMinutes(1), default);

        Assert.Equal((1, 0), (first.StartingSoon, second.StartingSoon));
        var raised = Assert.Single(env.Raised.All.OfType<ScheduleItemStartingSoon>());
        Assert.Equal((ScheduleKind.ApiEvent, 30, start), (raised.Kind, raised.LeadMinutes, raised.StartsUtc));
        Assert.StartsWith("api:1241:mystery event:", raised.ItemKey);
    }

    [Fact]
    public async Task The_lead_is_a_setting_and_a_mapping_can_override_it()
    {
        using var env = await NewEnvAsync();
        var start = env.Now.AddMinutes(50);
        ApiEvents(env, ("Mystery Event", start));
        await env.Get<ISettings>().SetAsync("schedule.reminder_minutes.api", "60", null);

        await Job(env).RunAsync(env.Now, default);

        Assert.Equal(60, Assert.Single(env.Raised.All.OfType<ScheduleItemStartingSoon>()).LeadMinutes);
    }

    [Fact]
    public async Task An_api_event_that_became_an_owner_event_is_left_to_the_owner_reminder()
    {
        using var env = await NewEnvAsync();
        var type = await env.TypeAsync("bear-hunt");
        await env.Get<ScheduleMappingStore>().AddAsync(new ScheduleMapping(0, MappingMatchKind.Exact, "Bear Hunt", null, type.Id, true, false, null, true, 0));
        var start = env.Now.AddMinutes(20);
        ApiEvents(env, ("Bear Hunt", start));
        await env.Get<ScheduleMappingJob>().RunAsync(env.Now, default);

        await Job(env).RunAsync(env.Now, default);

        Assert.Empty(env.Raised.All.OfType<ScheduleItemStartingSoon>());
    }

    [Fact]
    public async Task A_kvk_day_ended_is_raised_once_and_only_while_it_is_recent()
    {
        using var env = await NewEnvAsync();
        var ended = env.Now.AddHours(-2);
        env.MightPulse.KvkScores.Returns(
            new KvkScoresDto
            {
                Ok = true,
                Season = 7,
                Days =
                [
                    new KvkDayScoreDto { Day = 1, Status = "Ended", KingdomScore = 900, OpponentScore = 400, BeginTs = Unix(ended.AddHours(-24)), EndTs = Unix(ended) },
                    new KvkDayScoreDto { Day = 2, Status = "Ended", KingdomScore = 1, OpponentScore = 2, BeginTs = Unix(env.Now.AddDays(-5)), EndTs = Unix(env.Now.AddDays(-4)) },
                    new KvkDayScoreDto { Day = 3, Status = "In Progress", BeginTs = Unix(env.Now.AddHours(-1)), EndTs = Unix(env.Now.AddHours(23)) },
                ],
            }
        );

        await Job(env).RunAsync(env.Now, default);
        await Job(env).RunAsync(env.Now.AddMinutes(1), default);

        var raised = Assert.Single(env.Raised.All.OfType<KvkDayEnded>());
        Assert.Equal((Kid, 7, 1, "win", 900L, 400L), (raised.Kid, raised.Season, raised.Day, raised.Outcome, raised.HomeScore, raised.OpponentScore));
        Assert.Equal(1L, await env.Db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM schedule_reminders_sent WHERE item_key = 'kvkend:1241:7:1' AND lead_minutes = 0"));
    }

    [Fact]
    public async Task Reminder_markers_older_than_the_keep_setting_are_pruned()
    {
        using var env = await NewEnvAsync();
        var store = env.Get<ScheduleMappingStore>();
        Assert.True(await store.TryMarkReminderAsync("api:1241:old:1", 30));
        Assert.False(await store.TryMarkReminderAsync("api:1241:old:1", 30));
        await env.Db.ExecuteAsync("UPDATE schedule_reminders_sent SET sent_utc = @old", new { old = env.Now.AddDays(-8) });
        Assert.True(await store.TryMarkReminderAsync("api:1241:new:1", 30));

        await Job(env).RunAsync(env.Now, default);

        Assert.Equal(1L, await env.Db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM schedule_reminders_sent"));
    }
}

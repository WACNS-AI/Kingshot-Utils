using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Paging;

namespace Kingshot_Utils.Tests.Events;

public class EventPagingTests
{
    private static Dictionary<string, string> En(string text) => new() { ["en"] = text };

    [Fact]
    public async Task Upcoming_page_is_bounded_and_counts_all()
    {
        using var env = new EventsEnv();
        for (var i = 0; i < 12; i++)
            await env.EventAsync(inHours: 24 + i * 24);

        var p1 = await env.Events.UpcomingPageAsync(env.Now, env.Now.AddDays(400), new PageRequest(1, 5));
        var p3 = await env.Events.UpcomingPageAsync(env.Now, env.Now.AddDays(400), new PageRequest(3, 5));

        Assert.Equal(5, p1.Items.Count);
        Assert.Equal(12, p1.Total);
        Assert.Equal(2, p3.Items.Count);
        Assert.True(p1.Items.Zip(p1.Items.Skip(1)).All(x => x.First.StartsUtc <= x.Second.StartsUtc));
    }

    [Fact]
    public async Task Past_page_is_newest_first_bounded_and_skips_cancelled()
    {
        using var env = new EventsEnv();
        for (var i = 0; i < 9; i++)
        {
            var ev = await env.EventAsync(inHours: -(24 * i) - 10);
            if (i == 1)
                await env.Events.SetCancelledAsync(ev.Id, true);
        }

        var page = await env.Events.PastPageAsync(env.Now, new PageRequest(1, 3));

        Assert.Equal(8, page.Total);
        Assert.Equal(3, page.Items.Count);
        Assert.Equal(env.Now.AddHours(-10), page.Items[0].StartsUtc); // i = 0 is the newest; i = 1 is cancelled
        Assert.True(page.Items.Zip(page.Items.Skip(1)).All(x => x.First.StartsUtc >= x.Second.StartsUtc));
        Assert.All(page.Items, e => Assert.False(e.Cancelled));
    }

    [Fact]
    public async Task Limited_upcoming_never_returns_more_than_the_limit()
    {
        using var env = new EventsEnv();
        for (var i = 0; i < 10; i++)
            await env.EventAsync(inHours: 24 + i * 24);

        var limited = await env.Events.UpcomingAsync(env.Now, env.Now.AddDays(400), 4);

        Assert.Equal(4, limited.Count);
    }

    [Fact]
    public async Task CountOpen_counts_only_open_events_of_enabled_types()
    {
        using var env = new EventsEnv();
        await env.EventAsync(inHours: 48); // open
        await env.EventAsync(inHours: 5); // deadline (12 hours before the start) has passed
        var closed = await env.EventAsync(inHours: 72);
        await env.Events.SetClosedAsync(closed.Id, true);
        var bearHunt = await env.TypeAsync("bear-hunt");
        await env.Types.SaveAsync(bearHunt with { Enabled = false });
        await env.Events.CreateAsync(bearHunt, env.Now.AddHours(48), null, false);

        Assert.Equal(1, await env.Events.CountOpenAsync(env.Now));
    }

    [Fact]
    public async Task Bench_page_is_bounded_and_placed_slots_exclude_the_bench()
    {
        using var env = new EventsEnv();
        var typeId = await env.Types.AddAsync(
            new EventType(
                0,
                "test-teams",
                En("Test teams"),
                new Dictionary<string, string>(),
                true,
                99,
                HasTeams: true,
                Teams: 2,
                RowsPerTeam: 2,
                RowSize: 2,
                MaxSignups: 0,
                DeadlineMinutes: 0,
                DurationMinutes: 60,
                AskAvailability: false,
                AskTroopType: false,
                AskTroopTier: false,
                TroopTierMax: 0,
                AskTruegold: false,
                TruegoldMax: 0,
                AskNote: false,
                Recurrence: null
            )
        );
        var type = (await env.Types.GetAsync(typeId!.Value))!;
        var ev = (await env.Events.CreateAsync(type, env.Now.AddHours(48), null, false))!;
        for (var i = 0; i < 14; i++)
        {
            var id = (100000 + i).ToString();
            env.KnowPlayer(id, name: "P" + i, power: (i + 1) * 1_000_000);
            await env.Signups.AddByOwnerAsync(ev, type, new SignupInput(id, null, null, null, null, null));
        }
        var lineup = env.Get<LineupService>();
        Assert.True(await lineup.SuggestAsync(ev, type));

        var placed = await lineup.PlacedAsync(ev.Id, type);
        var bench1 = await lineup.BenchPageAsync(ev.Id, type, new PageRequest(1, 3));
        var bench2 = await lineup.BenchPageAsync(ev.Id, type, new PageRequest(2, 3));

        Assert.Equal(10, placed.Count); // 2 teams × (captain + 2 rows × 2)
        Assert.Equal(3, bench1.Items.Count);
        Assert.Equal(4, bench1.Total);
        Assert.Equal(1, bench2.Items.Count);
        var benchIds = bench1.Items.Concat(bench2.Items).Select(m => m.Slot.GovernorId).ToList();
        Assert.Equal(4, benchIds.Distinct().Count());
        Assert.Empty(benchIds.Intersect(placed.Select(s => s.GovernorId)));
    }
}

using Kingshot_Utils.Features.BearHunt;
using Kingshot_Utils.Paging;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Events;

namespace Kingshot_Utils.Tests.BearHunt;

public class BearHuntPagingTests
{
    private static BearHuntStore Store(EventsEnv env) => env.Get<BearHuntStore>();

    [Fact]
    public async Task Hunts_page_is_bounded_and_newest_first()
    {
        using var env = new EventsEnv();
        var store = Store(env);
        for (var i = 0; i < 12; i++)
            await store.CreateAsync(env.Now.AddDays(-i), null, null, null);

        var p1 = await store.HuntsPageAsync(new PageRequest(1, 5));
        var p3 = await store.HuntsPageAsync(new PageRequest(3, 5));

        Assert.Equal(5, p1.Items.Count);
        Assert.Equal(12, p1.Total);
        Assert.Equal(env.Now, p1.Items[0].HuntUtc);
        Assert.Equal(2, p3.Items.Count);
        Assert.Equal(12, await store.CountAsync());
    }

    [Fact]
    public async Task Entries_page_sorts_by_whitelist_and_ignores_unknown()
    {
        using var env = new EventsEnv();
        var store = Store(env);
        var s = await env.Get<ISiteSettingsService>().GetAsync();
        var hunt = await store.CreateAsync(env.Now, null, null, null);
        string[] names = ["Ann", "Bo", "Cy", "Dee", "Eve", "Fay"];
        foreach (var name in names)
            await store.AddAsync(hunt.Id, name, null, s);
        var lines = await store.EntriesAsync(hunt.Id);
        var byName = lines.ToDictionary(e => e.Name!);
        // damage / rank / row per name; Eve has no rank, Fay has nothing entered
        var values = new Dictionary<string, (long? Damage, int? Rank, int? Row)>
        {
            ["Ann"] = (600, 3, 2),
            ["Bo"] = (500, 1, 1),
            ["Cy"] = (400, 6, 3),
            ["Dee"] = (300, 2, 1),
            ["Eve"] = (200, null, 2),
            ["Fay"] = (null, null, null),
        };
        await store.SaveEntriesAsync(
            hunt,
            names.Select(n => new EntryEdit(byName[n].Id, true, true, values[n].Damage, values[n].Rank, values[n].Row)).ToList()
        );

        var rank = await store.EntriesPageAsync(hunt.Id, "rank", new PageRequest(1, 10));
        var row = await store.EntriesPageAsync(hunt.Id, "row", new PageRequest(1, 10));
        var damage = await store.EntriesPageAsync(hunt.Id, "damage", new PageRequest(1, 10));
        var hostile = await store.EntriesPageAsync(hunt.Id, "'; DROP TABLE x", new PageRequest(1, 10));
        var page = await store.EntriesPageAsync(hunt.Id, "damage", new PageRequest(1, 4));

        Assert.Equal(["Bo", "Dee", "Ann", "Cy", "Eve", "Fay"], rank.Items.Select(e => e.Name));
        Assert.Equal(["Bo", "Dee", "Ann", "Eve", "Cy", "Fay"], row.Items.Select(e => e.Name));
        Assert.Equal(["Ann", "Bo", "Cy", "Dee", "Eve", "Fay"], damage.Items.Select(e => e.Name));
        Assert.Equal(damage.Items.Select(e => e.Id), hostile.Items.Select(e => e.Id));
        Assert.Equal(4, page.Items.Count);
        Assert.Equal(6, page.Total);
    }

    [Fact]
    public async Task Summary_matches_Summarize()
    {
        using var env = new EventsEnv();
        var store = Store(env);
        var s = await env.Get<ISiteSettingsService>().GetAsync();
        var hunt = await store.CreateAsync(env.Now, null, null, null);
        string[] names = ["Ann", "Bo", "Cy", "Dee"];
        foreach (var name in names)
            await store.AddAsync(hunt.Id, name, null, s);
        var lines = (await store.EntriesAsync(hunt.Id)).ToDictionary(e => e.Name!);
        await store.SaveEntriesAsync(
            hunt,
            [
                new EntryEdit(lines["Ann"].Id, true, true, 100, null, null),
                new EntryEdit(lines["Bo"].Id, false, true, null, null, null),
                new EntryEdit(lines["Cy"].Id, true, false, 50, null, null),
                new EntryEdit(lines["Dee"].Id, true, null, 25, null, null),
            ]
        );

        var sql = await store.SummaryAsync(hunt);
        var expected = BearHuntStats.Summarize(hunt, await store.EntriesAsync(hunt.Id));

        Assert.Equal(
            (expected.Expected, expected.Joined, expected.Marked, expected.TotalDamage),
            (sql.Expected, sql.Joined, sql.Marked, sql.TotalDamage)
        );
        Assert.Equal(3, sql.Expected);
        Assert.Equal(2, sql.Joined);
        Assert.Equal(3, sql.Marked);
        Assert.Equal(175L, sql.TotalDamage);

        var empty = await store.CreateAsync(env.Now.AddDays(-1), null, null, null);
        await store.AddAsync(empty.Id, "Ann", null, s);
        Assert.Null((await store.SummaryAsync(empty)).TotalDamage);
    }

    [Fact]
    public async Task Hunts_service_page_loads_entries_for_one_page_only()
    {
        using var env = new EventsEnv();
        var store = Store(env);
        for (var i = 0; i < 12; i++)
            await store.CreateAsync(env.Now.AddDays(-i), null, null, null);

        var page = await env.Get<BearHuntService>().HuntsPageAsync(new PageRequest(1, 5));

        Assert.Equal(5, page.Items.Count);
        Assert.Equal(12, page.Total);
    }
}

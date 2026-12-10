using System.Net;
using System.Text.RegularExpressions;
using Kingshot_Utils.Features.BearHunt;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Events;
using Kingshot_Utils.Tests.Infrastructure;

namespace Kingshot_Utils.Tests.BearHunt;

public class BearHuntPublicPagingTests
{
    private static async Task<string> GetAsync(EventsEnv env, string path)
    {
        var response = await new UserSession(env.Site).GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadAsStringAsync();
    }

    private static int Count(string html, string needle) => Regex.Matches(html, Regex.Escape(needle)).Count;

    private static List<string> EntryKeys(string html) =>
        Regex.Matches(html, "data-hunt-entry=\"([^\"]+)\"").Select(m => m.Groups[1].Value).ToList();

    [Fact]
    public async Task Hunts_table_is_paged_over_all_hunts_not_just_the_window()
    {
        using var env = new EventsEnv();
        await env.Configure(s => s with { ListPageSize = 5, BearHuntRecentHunts = 3 });
        var store = env.Get<BearHuntStore>();
        for (var i = 0; i < 12; i++)
            await store.CreateAsync(env.Now.AddDays(-i), null, null, null);

        var page1 = await GetAsync(env, "/bear-hunt");
        var page2 = await GetAsync(env, "/bear-hunt?hunts=3");

        Assert.Contains("data-bearhunt-window=\"3\"", page1);
        Assert.Equal(5, Count(page1, "data-hunt=\""));
        Assert.Contains("href=\"/bear-hunt?hunts=2\"", page1);
        Assert.Equal(2, Count(page2, "data-hunt=\""));
    }

    [Fact]
    public async Task Hunt_results_are_paged_and_sorted_on_the_server()
    {
        using var env = new EventsEnv();
        await env.Configure(s => s with { ListPageSize = 5 });
        var store = env.Get<BearHuntStore>();
        var s = await env.Get<ISiteSettingsService>().GetAsync();
        var hunt = await store.CreateAsync(env.Now, null, null, null);
        string[] names = ["Ann", "Bo", "Cy", "Dee", "Eve", "Fay", "Gus", "Hal"];
        foreach (var name in names)
            await store.AddAsync(hunt.Id, name, null, s);
        var lines = (await store.EntriesAsync(hunt.Id)).ToDictionary(e => e.Name!);
        // damage 1M..8M in name order; ranks are shuffled so rank order differs from damage order
        var ranks = new Dictionary<string, int>
        {
            ["Ann"] = 5,
            ["Bo"] = 2,
            ["Cy"] = 8,
            ["Dee"] = 1,
            ["Eve"] = 7,
            ["Fay"] = 3,
            ["Gus"] = 6,
            ["Hal"] = 4,
        };
        await store.SaveEntriesAsync(
            hunt,
            names.Select((n, i) => new EntryEdit(lines[n].Id, true, true, (i + 1) * 1_000_000L, ranks[n], i + 1)).ToList()
        );
        var url = $"/bear-hunt/{hunt.Id}";

        var byDamage = await GetAsync(env, url);
        var byRank = await GetAsync(env, url + "?sort=rank");
        var bogus = await GetAsync(env, url + "?sort=bogus");
        var page2 = await GetAsync(env, url + "?page=2");

        Assert.Equal(5, EntryKeys(byDamage).Count);
        Assert.Equal("name:dee", EntryKeys(byRank)[0]);
        Assert.Equal(EntryKeys(byDamage), EntryKeys(bogus));
        Assert.Equal(3, EntryKeys(page2).Count);
        Assert.DoesNotContain("data-sortable", byRank);
        Assert.Contains("href=\"/bear-hunt/" + hunt.Id + "?sort=rank\"", byDamage);
        // the total is over every line, not just the page on screen (1M + 2M + ... + 8M)
        Assert.Contains("data-hunt-total data-value=\"36000000\"", byDamage);
        Assert.Matches("<div class=\"k-bh-stats\" data-reveal=\"count\">", byDamage);
    }

    [Fact]
    public async Task Hunt_sort_column_carries_a_real_aria_sort_attribute()
    {
        using var env = new EventsEnv();
        var store = env.Get<BearHuntStore>();
        var s = await env.Get<ISiteSettingsService>().GetAsync();
        var hunt = await store.CreateAsync(env.Now, null, null, null);
        await store.AddAsync(hunt.Id, "Ann", null, s);
        var url = $"/bear-hunt/{hunt.Id}";

        var byDamage = await GetAsync(env, url);
        var byRank = await GetAsync(env, url + "?sort=rank");

        Assert.Equal(1, Count(byDamage, "aria-sort=\"descending\""));
        Assert.Equal(1, Count(byRank, "aria-sort=\"ascending\""));
        Assert.DoesNotContain("aria-sort=&quot;", byDamage);
        Assert.DoesNotContain("aria-sort=&quot;", byRank);
    }

    [Fact]
    public async Task Attendance_unreliable_and_promotion_are_sliced()
    {
        using var env = new EventsEnv();
        await env.Configure(s => s with { ListPageSize = 5 });
        var store = env.Get<BearHuntStore>();
        var s = await env.Get<ISiteSettingsService>().GetAsync();
        var hunt = await store.CreateAsync(env.Now, null, null, null);
        string[] names = ["Ann", "Bo", "Cy", "Dee", "Eve", "Fay", "Gus"];
        foreach (var name in names)
            await store.AddAsync(hunt.Id, name, null, s);
        var lines = (await store.EntriesAsync(hunt.Id)).ToDictionary(e => e.Name!);
        await store.SaveEntriesAsync(hunt, names.Select(n => new EntryEdit(lines[n].Id, true, true, 1_000_000L, null, null)).ToList());

        var page1 = await GetAsync(env, "/bear-hunt");
        var page2 = await GetAsync(env, "/bear-hunt?attendance=2");

        Assert.Equal(5, Count(page1, "data-attendance=\""));
        Assert.Contains("href=\"/bear-hunt?attendance=2\"", page1);
        Assert.Equal(2, Count(page2, "data-attendance=\""));
        Assert.Contains("data-bearhunt-attendance", page1);
        // paging the fold must keep it open; page 1 keeps it closed
        var foldTag1 = Regex.Match(page1, "<details id=\"attendance\"[^>]*>").Value;
        var foldTag2 = Regex.Match(page2, "<details id=\"attendance\"[^>]*>").Value;
        Assert.DoesNotContain(" open", foldTag1);
        Assert.Contains(" open", foldTag2);
    }

    [Fact]
    public async Task Public_page_keeps_every_hook()
    {
        using var env = new EventsEnv();
        var store = env.Get<BearHuntStore>();
        var s = await env.Get<ISiteSettingsService>().GetAsync();
        var hunt = await store.CreateAsync(env.Now, 1, "Good run", null);
        await store.AddAsync(hunt.Id, "Ann", "123456789", s);
        await store.AddAsync(hunt.Id, "Bo", null, s);

        var html = await GetAsync(env, "/bear-hunt");

        foreach (
            var hook in new[]
            {
                "data-bearhunt-window",
                "data-bearhunt-trend",
                "data-bearhunt-top",
                "data-bearhunt-unreliable",
                "data-bearhunt-promotion",
                "data-bearhunt-attendance",
                "data-hunt-table",
                "data-hunt=",
            }
        )
            Assert.Contains(hook, html);
        Assert.DoesNotContain("data-bearhunt-empty", html);
        Assert.DoesNotContain("data-sortable", html);
    }

    [Fact]
    public async Task Empty_report_still_shows_the_notice()
    {
        using var env = new EventsEnv();

        var html = await GetAsync(env, "/bear-hunt");

        Assert.Contains("data-bearhunt-empty", html);
        Assert.DoesNotContain("data-bearhunt-trend", html);
        Assert.DoesNotContain("data-hunt-table", html);
    }

    [Fact]
    public async Task Local_time_on_the_hunt_page()
    {
        using var env = new EventsEnv();
        var store = env.Get<BearHuntStore>();
        var hunt = await store.CreateAsync(env.Now, 1, null, null);

        var html = await GetAsync(env, $"/bear-hunt/{hunt.Id}");

        Assert.Matches("<time[^>]*data-local", html);
    }

    [Fact]
    public async Task Upcoming_hunt_shows_a_countdown_and_the_phase_bar_and_a_past_one_only_the_bar()
    {
        using var env = new EventsEnv();
        var store = env.Get<BearHuntStore>();
        var ahead = await store.CreateAsync(env.Now.AddHours(5), null, null, null);
        var past = await store.CreateAsync(env.Now.AddDays(-2), null, null, null);

        var upcoming = await GetAsync(env, $"/bear-hunt/{ahead.Id}");
        var done = await GetAsync(env, $"/bear-hunt/{past.Id}");
        var index = await GetAsync(env, "/bear-hunt");

        Assert.Contains("data-hunt-phase=\"upcoming\"", upcoming);
        Assert.Contains("data-k-countdown", upcoming);
        Assert.Contains("k-phase", upcoming);
        Assert.Contains("data-hunt-phase=\"waiting\"", done);
        // The header strip (S7-b) has its own reset countdown on every page: this checks the page itself.
        Assert.DoesNotContain("data-k-countdown", done[done.IndexOf("<main", StringComparison.Ordinal)..]);
        Assert.Contains("data-bearhunt-next", index);
        Assert.Contains("data-k-countdown", index);
        foreach (var html in new[] { upcoming, done, index })
            Assert.DoesNotMatch(@"class=""[^""]*(?<![\w-])kc-", html);
    }

    private static string Phases(string html) =>
        string.Join(",", Regex.Matches(html, @"k-phase__step"" data-state=""(\w+)""").Select(m => m.Groups[1].Value));

    [Fact]
    public async Task Phase_states_are_exact_for_upcoming_waiting_and_done_hunts()
    {
        using var env = new EventsEnv();
        var store = env.Get<BearHuntStore>();
        var s = await env.Get<ISiteSettingsService>().GetAsync();
        var ahead = await store.CreateAsync(env.Now.AddHours(5), null, null, null);
        var waiting = await store.CreateAsync(env.Now.AddDays(-2), null, null, null);
        var done = await store.CreateAsync(env.Now.AddDays(-3), null, null, null);
        await store.AddAsync(done.Id, "Ann", null, s);
        var line = (await store.EntriesAsync(done.Id)).Single();
        await store.SaveEntriesAsync(done, [new EntryEdit(line.Id, true, true, 5_000_000L, 1, 1)]);

        var upcomingHtml = await GetAsync(env, $"/bear-hunt/{ahead.Id}");
        var waitingHtml = await GetAsync(env, $"/bear-hunt/{waiting.Id}");
        var doneHtml = await GetAsync(env, $"/bear-hunt/{done.Id}");

        Assert.Equal("now,next,next", Phases(upcomingHtml));
        Assert.Equal("done,done,now", Phases(waitingHtml));
        Assert.Contains("Waiting for results", waitingHtml);
        Assert.DoesNotContain("Results in", waitingHtml);
        Assert.Equal("done,done,done", Phases(doneHtml));
        Assert.Contains("data-hunt-phase=\"done\"", doneHtml);
        Assert.DoesNotContain("data-k-countdown", doneHtml[doneHtml.IndexOf("<main", StringComparison.Ordinal)..]);
        Assert.Matches("<p[^>]*data-hunt-updated>[^<]*<time[^>]*data-local", doneHtml);
    }

    [Fact]
    public async Task Ranking_tables_stack_on_phones_and_hide_their_duplicate_caption()
    {
        using var env = new EventsEnv();
        var store = env.Get<BearHuntStore>();
        var s = await env.Get<ISiteSettingsService>().GetAsync();
        var hunt = await store.CreateAsync(env.Now.AddDays(-1), null, null, null);
        await store.AddAsync(hunt.Id, "A very long player name that keeps going", "100000001", s);
        var line = (await store.EntriesAsync(hunt.Id)).Single();
        await store.SaveEntriesAsync(hunt, [new EntryEdit(line.Id, true, true, 5_000_000L, 1, 1)]);

        var html = await GetAsync(env, "/bear-hunt");

        var top = Regex.Match(html, "<table[^>]*>(?:(?!</table>).)*data-top=", RegexOptions.Singleline).Value;
        Assert.Contains("k-table--stack", top);
        Assert.Contains("k-bh-table", top);
    }
}

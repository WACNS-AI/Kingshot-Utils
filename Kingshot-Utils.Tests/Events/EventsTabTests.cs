using System.Net;
using System.Text.RegularExpressions;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.BearHunt;
using Kingshot_Utils.Features.Events;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;

namespace Kingshot_Utils.Tests.Events;

/// <summary>Cross-page pins for the Events tab: the active tab, bounded lists, RTL, local times and gates.</summary>
public class EventsTabTests
{
    private const string Ar = ".AspNetCore.Culture=c%3Dar%7Cuic%3Dar";

    private static async Task<string> GetAsync(EventsEnv env, string path, string? cookie = null)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, path);
        if (cookie is not null)
            req.Headers.Add("Cookie", cookie);
        var response = await new UserSession(env.Site).Client.SendAsync(req);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadAsStringAsync();
    }

    private static int Count(string html, string needle) => Regex.Matches(html, Regex.Escape(needle)).Count;

    [Fact]
    public async Task Every_events_page_marks_its_tab()
    {
        using var env = new EventsEnv();
        await env.Home();

        // The schedule is Today's; sign-ups and the Bear Hunt are the Alliance tab's.
        foreach (var (path, tab) in new[] { ("/events", "home"), ("/sign-ups", "alliance"), ("/bear-hunt", "alliance") })
        {
            var html = await GetAsync(env, path);
            Assert.Matches($"data-tab=\"{tab}\"[^>]*aria-current=\"page\"|aria-current=\"page\"[^>]*data-tab=\"{tab}\"", html);
        }
    }

    [Fact]
    public async Task No_events_page_lists_without_a_bound()
    {
        using var env = new EventsEnv();
        await env.Home();
        await env.Configure(s => s with { ListPageSize = 5 });
        for (var i = 0; i < 12; i++)
        {
            await env.EventAsync(inHours: 24 + i * 12);
            await env.EventAsync(inHours: -30 - i * 24);
        }
        var hunts = env.Get<BearHuntStore>();
        for (var i = 0; i < 12; i++)
            await hunts.CreateAsync(env.Now.AddDays(-i), null, null, null);

        var signups = await GetAsync(env, "/sign-ups");
        var past = await GetAsync(env, "/sign-ups?open=past");
        var bearHunt = await GetAsync(env, "/bear-hunt");

        Assert.Equal(5, Count(signups, "data-signup-event="));
        Assert.Equal(5, Count(past, "data-past-row="));
        Assert.Equal(5, Count(bearHunt, "data-hunt=\""));
    }

    [Fact]
    public async Task Arabic_pages_are_rtl()
    {
        using var env = new EventsEnv();
        await env.Home();
        var ev = await env.EventAsync(inHours: 48);
        var store = env.Get<BearHuntStore>();
        var hunt = await store.CreateAsync(env.Now, null, null, null);

        foreach (var path in new[] { "/events", "/sign-ups", "/sign-ups/" + ev.Code, "/bear-hunt", "/bear-hunt/" + hunt.Id })
            Assert.Contains("dir=\"rtl\"", await GetAsync(env, path, Ar));
    }

    [Fact]
    public async Task Local_times_everywhere()
    {
        using var env = new EventsEnv();
        await env.Home();
        env.MightPulse.Events.Returns(TestFixtures.Load<KingdomEventsDto>("events.json"));
        var ev = await env.EventAsync(inHours: 48);
        await env.Get<LineupService>().SetPublishedAsync(ev, true);
        var hunt = await env.Get<BearHuntStore>().CreateAsync(env.Now, null, null, null);

        foreach (
            var path in new[]
            {
                "/sign-ups",
                "/sign-ups/" + ev.Code,
                "/sign-ups/" + ev.Code + "/lineup",
                "/bear-hunt/" + hunt.Id,
                "/events/1241",
            }
        )
            Assert.Contains("data-local", await GetAsync(env, path));
    }

    [Fact]
    public async Task Gates_hold()
    {
        using var env = new EventsEnv();
        await env.Home();
        var access = env.Get<FeatureAccessStore>();
        await access.SaveAsync(EventFeatures.Signups, Audiences.Off);
        await access.SaveAsync(BearHuntFeatures.View, Audiences.Off);
        var s = new UserSession(env.Site);

        Assert.Equal(HttpStatusCode.NotFound, (await s.GetAsync("/sign-ups")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await s.GetAsync("/bear-hunt")).StatusCode);
        var hubResponse = await s.GetAsync("/events");
        Assert.Equal(HttpStatusCode.OK, hubResponse.StatusCode);
        var hub = await hubResponse.Content.ReadAsStringAsync();
        Assert.DoesNotContain("data-hub-tile=\"bear-hunt\"", hub);
        Assert.Contains("data-hub-tile=\"kingdom\"", hub);
    }
}

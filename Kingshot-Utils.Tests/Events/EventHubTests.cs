using System.Net;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.BearHunt;
using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Tests.Infrastructure;

namespace Kingshot_Utils.Tests.Events;

public class EventHubTests
{
    private const string OtherFold = "<details id=\"other-kingdom\" class=\"k-fold\"";

    private static async Task<string> HubAsync(UserSession s, string url = "/events") =>
        await (await s.GetAsync(url)).Content.ReadAsStringAsync();

    [Fact]
    public async Task Hub_renders_without_redirect_and_lists_tiles()
    {
        using var env = new EventsEnv();
        var s = new UserSession(env.Site);

        var res = await s.GetAsync("/events");
        var html = await res.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains("data-hub-tile=\"signups\"", html);
        Assert.Contains("data-hub-tile=\"bear-hunt\"", html);
        Assert.Contains("data-hub-tile=\"kingdom\"", html);
        Assert.Contains(OtherFold + " open=\"open\">", html);
    }

    [Fact]
    public async Task Home_kingdom_makes_the_kingdom_tile_a_link()
    {
        using var env = new EventsEnv();
        await env.Home();

        var html = await HubAsync(new UserSession(env.Site));

        Assert.Contains("href=\"/events/1241\"", html);
        Assert.Contains(OtherFold + ">", html); // closed: no " open"
    }

    [Fact]
    public async Task Open_signup_count_shows()
    {
        using var env = new EventsEnv();
        var s = new UserSession(env.Site);
        Assert.Contains("None open right now", await HubAsync(s));

        await env.EventAsync(inHours: 48);
        Assert.Contains("1 open now", await HubAsync(s));
    }

    [Fact]
    public async Task Hunt_count_shows()
    {
        using var env = new EventsEnv();
        var s = new UserSession(env.Site);
        Assert.Contains("No hunts recorded yet", await HubAsync(s));

        var store = env.Get<BearHuntStore>();
        await store.CreateAsync(env.Now, null, null, null);
        await store.CreateAsync(env.Now.AddDays(-1), null, null, null);
        Assert.Contains("2 hunts recorded", await HubAsync(s));
    }

    [Fact]
    public async Task Hidden_features_drop_their_tiles()
    {
        using var env = new EventsEnv();
        await env.Home();
        var access = env.Get<FeatureAccessStore>();
        await access.SaveAsync(EventFeatures.Signups, Audiences.Off);
        await access.SaveAsync(BearHuntFeatures.View, Audiences.Off);
        var html = await HubAsync(new UserSession(env.Site));

        Assert.DoesNotContain("data-hub-tile=\"signups\"", html);
        Assert.DoesNotContain("data-hub-tile=\"bear-hunt\"", html);
        Assert.Contains("data-hub-tile=\"kingdom\"", html);
    }

    [Fact]
    public async Task Go_with_a_bad_id_reopens_the_form_with_the_error()
    {
        using var env = new EventsEnv();
        var res = await new UserSession(env.Site).GetAsync("/events/go?kid=abc");
        var html = await res.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains(OtherFold + " open=\"open\">", html);
        Assert.Contains("data-validation=\"KingdomGo\"", html);
    }

    [Fact]
    public async Task Arabic_hub_is_rtl_with_arabic_labels()
    {
        using var env = new EventsEnv();
        var s = new UserSession(env.Site);
        using var req = new HttpRequestMessage(HttpMethod.Get, "/events");
        req.Headers.Add("Cookie", ".AspNetCore.Culture=c%3Dar%7Cuic%3Dar");
        var html = await (await s.Client.SendAsync(req)).Content.ReadAsStringAsync();

        Assert.Contains("dir=\"rtl\"", html);
        Assert.Contains("فعاليات مملكة أخرى", html);
    }
}

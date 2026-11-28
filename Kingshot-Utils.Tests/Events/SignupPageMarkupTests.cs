using System.Net;
using System.Text.RegularExpressions;
using Kingshot_Utils.Events;
using Kingshot_Utils.Features;
using Kingshot_Utils.Tests.Infrastructure;

namespace Kingshot_Utils.Tests.Events;

/// <summary>The sign-up page's markup: the local-time elements, every form hook, and the open and closed states.</summary>
public class SignupPageMarkupTests
{
    private const string Gid = "123456789";

    private static async Task<string> PageAsync(UserSession s, string path)
    {
        var res = await s.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return await res.Content.ReadAsStringAsync();
    }

    /// <summary>An open event of a type that asks every question (availability, troop, tier, truegold, note).</summary>
    private static async Task<EventInstance> AllAsksAsync(EventsEnv env)
    {
        var typeId = await env.Types.AddAsync(
            new EventType(
                0,
                "all-asks",
                new Dictionary<string, string> { ["en"] = "All asks" },
                new Dictionary<string, string>(),
                true,
                98,
                HasTeams: false,
                Teams: 0,
                RowsPerTeam: 0,
                RowSize: 0,
                MaxSignups: 0,
                DeadlineMinutes: 0,
                DurationMinutes: 60,
                AskAvailability: true,
                AskTroopType: true,
                AskTroopTier: true,
                TroopTierMax: 10,
                AskTruegold: true,
                TruegoldMax: 10,
                AskNote: true,
                Repeat: null
            )
        );
        var type = (await env.Types.GetAsync(typeId!.Value))!;
        return (await env.Events.CreateAsync(type, env.Now.AddHours(48), null, false))!;
    }

    [Fact]
    public async Task Start_and_deadline_are_local_time_elements()
    {
        using var env = new EventsEnv();
        var ev = await AllAsksAsync(env);

        var html = await PageAsync(new UserSession(env.Site), "/sign-ups/" + ev.Code);

        var locals = Regex.Matches(html, "<time[^>]*data-local[^>]*datetime=\"[^\"]+Z\"");
        Assert.True(locals.Count >= 2, $"expected start and deadline as local times, found {locals.Count}");
        Assert.Contains("UTC)", html);
        var hours = Regex.Matches(html, "data-utc-instant=\"([^\"]+)\"").Select(match => match.Groups[1].Value);
        Assert.Equal(Enumerable.Range(0, 24).Select(hour => UtcTime.Iso(ev.StartsUtc.Date.AddHours(hour))), hours);
        Assert.Contains("class=\"hour-local\"", html);
    }

    [Fact]
    public async Task Form_keeps_every_field_and_hook()
    {
        using var env = new EventsEnv();
        await env.Home();
        env.KnowPlayer(Gid, name: "Ann");
        var ev = await AllAsksAsync(env);
        var s = new UserSession(env.Site);
        var url = "/sign-ups/" + ev.Code;

        var form = await PageAsync(s, url);
        foreach (var needle in new[]
                 {
                     "name=\"governorId\"", "name=\"hours\"", "name=\"troopType\"", "name=\"troopTier\"", "name=\"truegold\"",
                     "name=\"note\"", "data-signup-form", "data-signup-submit",
                 })
            Assert.Contains(needle, form);

        var post = await s.PostFormAsync(
            url,
            url,
            new()
            {
                ["governorId"] = Gid,
                ["hours"] = "20",
                ["troopType"] = "cavalry",
                ["troopTier"] = "9",
                ["truegold"] = "3",
                ["note"] = "Front line",
            }
        );
        Assert.Equal(HttpStatusCode.Redirect, post.StatusCode);

        var mine = await PageAsync(s, url + "?done=saved");
        Assert.Contains($"data-signup-mine=\"{Gid}\"", mine);
        Assert.Contains("data-signup-edit-link", mine);
        Assert.Contains("data-signup-withdraw", mine);
        Assert.Contains("data-signup-submit", mine);
    }

    [Fact]
    public async Task Open_page_has_a_deadline_countdown_closed_page_does_not()
    {
        using var env = new EventsEnv();
        var ev = await env.EventAsync(inHours: 48);
        var s = new UserSession(env.Site);
        var url = "/sign-ups/" + ev.Code;

        var open = await PageAsync(s, url);
        Assert.Contains("data-countdown", open);
        Assert.Contains("data-signup-form", open);

        await env.Events.SetClosedAsync(ev.Id, true);
        var closed = await PageAsync(s, url);
        Assert.Contains("data-signup-closed", closed);
        Assert.DoesNotContain("data-signup-form", closed);
        Assert.DoesNotContain("data-countdown", closed);
    }
}

using System.Net;
using System.Text.RegularExpressions;
using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Features;
using Kingshot_Utils.Tests.Admin;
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
                Recurrence: null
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
        Assert.Contains("class=\"k-hour-local\"", html);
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

        var page = await PageAsync(s, url);
        foreach (var needle in new[] { "data-signup-form", "data-signup-submit" })
            Assert.Contains(needle, page);
        // The form posts what the page renders: every question the type asks, under the names the controller reads.
        var form = RenderedForm.One(page, url);
        Assert.Equal(["governorId", "hours", "note", "troopTier", "troopType", "truegold"], form.Offered);
        Assert.Equal(24, Regex.Matches(page, "<input class=\"k-hour__input\" type=\"checkbox\" name=\"hours\"").Count);

        var post = await form.SubmitAsync(
            s,
            RenderedForm.Changes(
                ("governorId", Gid),
                ("hours", "20"),
                ("troopType", "cavalry"),
                ("troopTier", "9"),
                ("truegold", "3"),
                ("note", "Front line")
            )
        );
        Assert.Equal(HttpStatusCode.Redirect, post.StatusCode);

        var mine = await PageAsync(s, url + "?done=saved");
        Assert.Contains($"data-signup-mine=\"{Gid}\"", mine);
        Assert.Contains("data-signup-edit-link", mine);
        Assert.Contains("data-signup-withdraw", mine);
        Assert.Contains("data-signup-submit", mine);

        // The saved entry is what the edit form shows back, and the withdraw form takes it away again.
        var saved = (await env.Get<SignupService>().ListAsync(ev.Id)).Single();
        Assert.Equal(Gid, saved.GovernorId);
        Assert.Equal([20], saved.Hours);
        Assert.Equal("cavalry", saved.TroopType);
        Assert.Equal(9, saved.TroopTier);
        Assert.Equal(3, saved.Truegold);
        Assert.Equal("Front line", saved.Note);
        var withdraw = RenderedForm.One(mine, url + "/withdraw");
        Assert.True(withdraw.InsideConfirm, "Withdraw asks before it acts: the first press only opens the confirm");
        Assert.Equal(HttpStatusCode.Redirect, (await withdraw.SubmitAsync(s)).StatusCode);
        Assert.DoesNotContain("data-signup-mine", await PageAsync(s, url));
        Assert.Empty(await env.Get<SignupService>().ListAsync(ev.Id));
    }

    [Fact]
    public async Task Open_page_has_a_deadline_countdown_closed_page_does_not()
    {
        using var env = new EventsEnv();
        var ev = await env.EventAsync(inHours: 48);
        var s = new UserSession(env.Site);
        var url = "/sign-ups/" + ev.Code;

        var open = await PageAsync(s, url);
        Assert.Contains("data-k-countdown", open);
        Assert.Contains("data-signup-form", open);

        await env.Events.SetClosedAsync(ev.Id, true);
        var closed = await PageAsync(s, url);
        Assert.Contains("data-signup-closed", closed);
        Assert.DoesNotContain("data-signup-form", closed);
        // The header strip (S7-b) carries its own reset countdown: this checks the page itself.
        Assert.DoesNotContain("data-k-countdown", closed[closed.IndexOf("<main", StringComparison.Ordinal)..]);
    }
}

using System.Net;
using System.Text.RegularExpressions;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Features.Events.Controllers;
using Kingshot_Utils.Features.Schedule;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;

namespace Kingshot_Utils.Tests.Events;

public class EventPagesTests
{
    private const string Gid = "123456789";

    private static string EditLink(string html) =>
        WebUtility.HtmlDecode(Regex.Match(html, "data-copy=\"([^\"]+\\?edit=[^\"]+)\"").Groups[1].Value);

    [Fact]
    public async Task Public_event_pages_use_the_app_layout_and_no_kc_markup()
    {
        using var env = new EventsEnv();
        await env.Home();
        var ev = await env.EventAsync(inHours: 48);
        var s = new UserSession(env.Site);

        foreach (var path in new[] { "/schedule", "/sign-ups", "/sign-ups/" + ev.Code })
        {
            var html = await (await s.GetAsync(path)).Content.ReadAsStringAsync();
            Assert.Contains("/css/app.min.css", html);
            Assert.DoesNotContain("/css/site.min.css", html);
            Assert.DoesNotMatch(@"(class|data)=""[^""]*kc-", html);
        }
    }

    [Fact]
    public async Task Open_events_on_the_schedule_each_count_down()
    {
        using var env = new EventsEnv();
        await env.Home();
        var first = await env.EventAsync(inHours: 30);
        var second = await env.EventAsync(inHours: 50);

        var html = await (await new UserSession(env.Site).GetAsync("/schedule?view=week")).Content.ReadAsStringAsync();

        foreach (var ev in new[] { first, second })
        {
            var row = Regex.Match(html, $"<li[^>]*data-schedule-row=\"evt:{ev.Id}\"[^>]*>.*?</li>", RegexOptions.Singleline);
            Assert.True(row.Success, $"no row for event {ev.Id}");
            Assert.Contains("data-countdown", row.Value);
            Assert.Contains($"href=\"/sign-ups/{ev.Code}\"", row.Value);
        }
    }

    [Fact]
    public async Task The_organisers_note_is_drawn_as_a_batch_5_note_panel()
    {
        using var env = new EventsEnv();
        await env.Home();
        var ev = (await env.Events.CreateAsync(await env.TypeAsync("swordland-showdown"), env.Now.AddHours(48), "Bring shields", false))!;

        var html = await (await new UserSession(env.Site).GetAsync("/sign-ups/" + ev.Code)).Content.ReadAsStringAsync();
        var note = Regex.Match(html, "<div class=\"k-notice k-notice--info k-ev-note\" data-signup-note>.*?</div>", RegexOptions.Singleline).Value;
        Assert.NotEmpty(note); // was: <div class="notice notice--info signup-note" data-signup-note>
        Assert.Contains("Bring shields", note);
    }

    [Fact]
    public async Task Member_signs_up_and_edits_from_the_cookie()
    {
        using var env = new EventsEnv();
        await env.Home();
        env.KnowPlayer(Gid, name: "Ann");
        var ev = await env.EventAsync();
        var s = new UserSession(env.Site);
        var url = "/sign-ups/" + ev.Code;

        var list = await (await s.GetAsync("/sign-ups")).Content.ReadAsStringAsync();
        Assert.Contains($"data-signup-event=\"{ev.Code}\"", list);

        var form = await (await s.GetAsync(url)).Content.ReadAsStringAsync();
        Assert.Contains("data-signup-form", form);
        Assert.Contains("name=\"hours\"", form); // Swordland asks for availability
        Assert.Contains("data-signup-qr", form);

        var post = await s.PostFormAsync(url, url, new() { ["governorId"] = Gid, ["troopTier"] = "9" });
        Assert.Equal(HttpStatusCode.Redirect, post.StatusCode);
        Assert.Equal(url + "?done=saved", post.Headers.Location!.OriginalString);
        Assert.True(s.HasCookie(SignupsController.CookieName(ev)));

        var mine = await (await s.GetAsync(url + "?done=saved")).Content.ReadAsStringAsync();
        Assert.Contains($"data-signup-mine=\"{Gid}\"", mine);
        Assert.Contains("data-signup-edit-link", mine);
        Assert.DoesNotContain("name=\"governorId\"", mine);

        var change = await s.PostFormAsync(url, url, new() { ["troopTier"] = "10", ["hours"] = "20" });
        Assert.Equal(url + "?done=updated", change.Headers.Location!.OriginalString);
        var row = Assert.Single(await env.Signups.ListAsync(ev.Id));
        Assert.Equal(10, row.TroopTier);
        Assert.Equal([20], row.Hours);
    }

    [Fact]
    public async Task Edit_link_works_from_another_browser_and_withdraws()
    {
        using var env = new EventsEnv();
        env.KnowPlayer(Gid);
        var ev = await env.EventAsync();
        var url = "/sign-ups/" + ev.Code;
        var phone1 = new UserSession(env.Site);
        await phone1.PostFormAsync(url, url, new() { ["governorId"] = Gid });
        var link = EditLink(await (await phone1.GetAsync(url)).Content.ReadAsStringAsync());
        Assert.Contains("?edit=", link);

        var phone2 = new UserSession(env.Site);
        var redeemed = await phone2.GetAsync(new Uri(link).PathAndQuery);
        Assert.Equal(HttpStatusCode.Redirect, redeemed.StatusCode);
        Assert.Equal(url, redeemed.Headers.Location!.OriginalString);
        Assert.True(redeemed.Headers.CacheControl!.NoStore);
        Assert.Equal("no-referrer", Assert.Single(redeemed.Headers.GetValues("Referrer-Policy")));
        var personalized = await phone2.GetAsync(url);
        Assert.True(personalized.Headers.CacheControl!.Private);
        Assert.True(personalized.Headers.CacheControl.NoStore);
        var opened = await personalized.Content.ReadAsStringAsync();
        Assert.Contains($"data-signup-mine=\"{Gid}\"", opened);

        var withdraw = await phone2.PostFormAsync(url, url + "/withdraw");
        Assert.Equal(url + "?done=withdrawn", withdraw.Headers.Location!.OriginalString);
        Assert.Empty(await env.Signups.ListAsync(ev.Id));

        var phone3 = new UserSession(env.Site);
        var invalid = await phone3.GetAsync(url + "?edit=nope");
        Assert.Equal(url + "?done=bad-link", invalid.Headers.Location!.OriginalString);
        var bad = await (await phone3.GetAsync(invalid.Headers.Location.OriginalString)).Content.ReadAsStringAsync();
        Assert.Contains("data-signup-notice=\"bad-link\"", bad);
    }

    [Fact]
    public async Task Refusals_are_explained()
    {
        using var env = new EventsEnv();
        await env.Home();
        env.KnowPlayer(Gid, tag: "XYZ");
        var ev = await env.EventAsync();
        var url = "/sign-ups/" + ev.Code;
        var s = new UserSession(env.Site);

        var bad = await s.PostFormAsync(url, url, new() { ["governorId"] = "12ab" });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Contains("data-signup-notice=\"invalid-id\"", await bad.Content.ReadAsStringAsync());

        var other = await s.PostFormAsync(url, url, new() { ["governorId"] = Gid });
        Assert.Contains("data-signup-notice=\"not-allowed\"", await other.Content.ReadAsStringAsync());

        var tier = await s.PostFormAsync(url, url, new() { ["governorId"] = Gid, ["troopTier"] = "x" });
        Assert.Contains("data-signup-notice=\"invalid-answer\"", await tier.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Closed_event_shows_no_form()
    {
        using var env = new EventsEnv();
        var ev = await env.EventAsync(inHours: 2); // inside the 12-hour deadline
        var html = await (await new UserSession(env.Site).GetAsync("/sign-ups/" + ev.Code)).Content.ReadAsStringAsync();
        Assert.Contains("data-signup-closed", html);
        Assert.DoesNotContain("data-signup-form", html);
    }

    [Fact]
    public async Task Next_link_redirects_to_upcoming_instance()
    {
        using var env = new EventsEnv();
        var s = new UserSession(env.Site);
        var none = await s.GetAsync("/sign-ups/next/swordland-showdown");
        Assert.Equal("/sign-ups?done=no-next", none.Headers.Location!.OriginalString);

        var later = await env.EventAsync(inHours: 72);
        var sooner = await env.EventAsync(inHours: 24);
        var next = await s.GetAsync("/sign-ups/next/swordland-showdown");
        Assert.Equal("/sign-ups/" + sooner.Code, next.Headers.Location!.OriginalString);
        Assert.NotEqual(later.Code, sooner.Code);
        Assert.Equal(HttpStatusCode.NotFound, (await s.GetAsync("/sign-ups/next/nothing")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await s.GetAsync("/sign-ups/zzzzzzzzzz")).StatusCode);
    }

    [Fact]
    public async Task Qr_code_is_svg()
    {
        using var env = new EventsEnv();
        var ev = await env.EventAsync();
        var res = await new UserSession(env.Site).GetAsync($"/sign-ups/{ev.Code}/qr.svg");
        Assert.Equal("image/svg+xml", res.Content.Headers.ContentType!.MediaType);
        Assert.Contains("<svg", await res.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task The_schedule_page_lists_events_with_local_times_and_no_kc_markup()
    {
        using var env = new EventsEnv();
        await env.Home();
        var first = await env.EventAsync(inHours: 30);
        var second = await env.EventAsync(inHours: 50);
        var s = new UserSession(env.Site);

        var schedule = await (await s.GetAsync("/schedule?view=week")).Content.ReadAsStringAsync();
        Assert.Contains("data-schedule-row=\"evt:" + first.Id + "\"", schedule);
        Assert.Contains("data-schedule-row=\"evt:" + second.Id + "\"", schedule);
        Assert.Contains("data-local=\"time\"", schedule);
        Assert.DoesNotMatch(@"class=""[^""]*(?<![\w-])kc-", schedule);
    }

    [Fact]
    public async Task A_schedule_row_links_to_signup_when_open_and_not_when_signups_are_off()
    {
        using var env = new EventsEnv();
        await env.Home();
        var ev = await env.EventAsync(inHours: 48);
        var s = new UserSession(env.Site);

        var html = await (await s.GetAsync("/schedule?view=week")).Content.ReadAsStringAsync();
        Assert.Matches($"<a[^>]*k-btn--filled[^>]*href=\"/sign-ups/{ev.Code}\"", html);

        await env.Get<FeatureAccessStore>().SaveAsync(EventFeatures.Signups, Audiences.Off);
        var off = await (await s.GetAsync("/schedule?view=week")).Content.ReadAsStringAsync();
        Assert.DoesNotContain($"/sign-ups/{ev.Code}", off);
        Assert.Contains("data-schedule-row=\"evt:" + ev.Id + "\"", off); // the row stays, the button goes
    }

    [Fact]
    public async Task Calendar_and_signups_hidden_when_feature_off()
    {
        using var env = new EventsEnv();
        var ev = await env.EventAsync();
        var access = env.Get<FeatureAccessStore>();
        await access.SaveAsync(ScheduleFeatures.View, Audiences.Off);
        await access.SaveAsync(EventFeatures.Signups, Audiences.Off);
        var s = new UserSession(env.Site);

        Assert.Equal(HttpStatusCode.NotFound, (await s.GetAsync("/schedule")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await s.GetAsync("/sign-ups/" + ev.Code)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await s.GetAsync("/sign-ups")).StatusCode);
    }

    // ------------------------------------------------------------------ owner pages --

    [Fact]
    public async Task Owner_creates_an_event_and_manages_entries()
    {
        using var env = new EventsEnv();
        env.KnowPlayer(Gid, name: "Ann", power: 55_000_000);
        var owner = await AdminSession.SignedInAsync(env.Site);
        var type = await env.TypeAsync();

        var create = await owner.PostFormAsync(
            "/admin/events",
            "/admin/events",
            new()
            {
                ["typeId"] = type.Id.ToString(),
                ["starts"] = "2026-11-20T18:00",
                ["note"] = "Shields up",
            }
        );
        Assert.Equal(HttpStatusCode.Redirect, create.StatusCode);
        var eventUrl = create.Headers.Location!.OriginalString.Split('?')[0];
        var ev = (await env.Events.RecentAsync(env.Now.AddDays(-1), 5)).Single();
        Assert.Equal(new DateTime(2026, 11, 20, 18, 0, 0), ev.StartsUtc);

        var add = await owner.PostFormAsync(eventUrl, eventUrl + "/signups", new() { ["governorId"] = Gid });
        Assert.EndsWith("?done=added", add.Headers.Location!.OriginalString);
        var page = await (await owner.GetAsync(eventUrl)).Content.ReadAsStringAsync();
        Assert.Contains($"data-admin-signup=\"{Gid}\"", page);
        Assert.Contains("data-chat-summary", page);
        Assert.Contains("1. Ann · 55M", WebUtility.HtmlDecode(page));

        var csv = await owner.GetAsync(eventUrl + "/signups.csv");
        Assert.Equal("text/csv", csv.Content.Headers.ContentType!.MediaType);
        Assert.Contains(Gid + ",Ann,", await csv.Content.ReadAsStringAsync());

        var row = Assert.Single(await env.Signups.ListAsync(ev.Id));
        var att = await owner.PostFormAsync(eventUrl, $"{eventUrl}/signups/{row.Id}/attendance", new() { ["attendance"] = "joined" });
        Assert.Contains("done=attendance", att.Headers.Location!.OriginalString);
        Assert.Equal("joined", (await env.Signups.GetAsync(row.Id))!.Attendance);

        var remove = await owner.PostFormAsync(eventUrl, $"{eventUrl}/signups/{row.Id}/remove", new());
        Assert.EndsWith("?done=removed", remove.Headers.Location!.OriginalString);
        Assert.Empty(await env.Signups.ListAsync(ev.Id));
    }

    [Fact]
    public async Task Owner_pages_and_csv_are_owner_only()
    {
        using var env = new EventsEnv();
        var ev = await env.EventAsync();
        var s = new UserSession(env.Site);
        Assert.NotEqual(HttpStatusCode.OK, (await s.GetAsync($"/admin/events/{ev.Id}/signups.csv")).StatusCode);
        Assert.NotEqual(HttpStatusCode.OK, (await s.GetAsync("/admin/events")).StatusCode);
        Assert.NotEqual(HttpStatusCode.OK, (await s.GetAsync("/admin/event-types")).StatusCode);
    }

    [Fact]
    public async Task Owner_edits_type_names_per_language_and_repeat_rule()
    {
        using var env = new EventsEnv();
        var owner = await AdminSession.SignedInAsync(env.Site);
        var bear = await env.TypeAsync("bear-hunt");
        var url = $"/admin/event-types/{bear.Id}";

        var save = await owner.PostFormAsync(
            url,
            url,
            new()
            {
                ["Slug"] = "bear",
                ["Name[en]"] = "Bear Trap",
                ["Name[ar]"] = "فخ الدب",
                ["Enabled"] = "true",
                ["SortOrder"] = "5",
                ["MaxSignups"] = "0",
                ["DeadlineMinutes"] = "15",
                ["DurationMinutes"] = "30",
                ["TroopTierMax"] = "10",
                ["TruegoldMax"] = "10",
                ["RepeatKind"] = "every_n_days",
                ["RepeatEvery"] = "2",
                ["RepeatTime"] = "20:00",
                ["RepeatZone"] = "UTC",
                ["RepeatStart"] = "2026-11-16",
                ["WaitlistMax"] = "20",
            }
        );
        Assert.Equal("/admin/event-types?done=saved", save.Headers.Location!.OriginalString);
        var saved = (await env.Types.GetAsync(bear.Id))!;
        Assert.Equal("bear", saved.Slug);
        Assert.Equal("فخ الدب", saved.Names["ar"]);
        Assert.Equal(new RepeatRule(2, new DateTime(2026, 11, 16, 20, 0, 0, DateTimeKind.Utc)), saved.Repeat);
        Assert.False(saved.AskTroopType); // unticked boxes are off

        var bad = await owner.PostFormAsync(
            url,
            url,
            new()
            {
                ["Slug"] = "bear",
                ["Name[en]"] = "Bear",
                ["SortOrder"] = "5",
                ["HasTeams"] = "true",
                ["Teams"] = "0",
                ["RowsPerTeam"] = "1",
                ["RowSize"] = "1",
                ["MaxSignups"] = "0",
                ["DeadlineMinutes"] = "15",
                ["DurationMinutes"] = "30",
                ["TroopTierMax"] = "10",
                ["TruegoldMax"] = "10",
                ["WaitlistMax"] = "20",
            }
        );
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Contains("data-admin-errors=\"Teams\"", await bad.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Owner_saves_event_settings()
    {
        using var env = new EventsEnv();
        var owner = await AdminSession.SignedInAsync(env.Site);
        var save = await owner.PostFormAsync(
            "/admin/events",
            "/admin/events/settings",
            new()
            {
                ["whoMay"] = "Anyone",
                ["allianceTags"] = "ABC, def",
                ["createAheadHours"] = "48",
                ["reminderMinutes"] = "15",
                ["calendarDays"] = "5",
                ["dailyReset"] = "02:00",
                ["recaptcha"] = "true",
                ["reliabilityMinEvents"] = "2",
            }
        );
        Assert.Equal("/admin/events?done=saved", save.Headers.Location!.OriginalString);
        var s = await env.Get<Kingshot_Utils.Settings.ISiteSettingsService>().GetAsync();
        Assert.Equal(Kingshot_Utils.Settings.GiftRedeemAudience.Anyone, s.EventSignupWhoMay);
        Assert.Equal(["ABC", "def"], s.EventAllianceTags);
        Assert.Equal("02:00", s.GameDailyResetUtc);

        var bad = await owner.PostFormAsync(
            "/admin/events",
            "/admin/events/settings",
            new()
            {
                ["whoMay"] = "Anyone",
                ["createAheadHours"] = "48",
                ["reminderMinutes"] = "15",
                ["calendarDays"] = "5",
                ["dailyReset"] = "25:00",
                ["reliabilityMinEvents"] = "2",
            }
        );
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Contains("data-admin-errors=\"Reset\"", await bad.Content.ReadAsStringAsync());
    }
}

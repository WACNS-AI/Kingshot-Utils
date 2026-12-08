using System.Globalization;
using System.Net;
using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Admin;
using static Kingshot_Utils.Tests.Admin.RenderedForm;

namespace Kingshot_Utils.Tests.Events;

/// <summary>
/// The owner's event pages post what they render. Each test reads a form off the page (<see cref="RenderedForm"/>), changes
/// values the way an owner would and posts every field the page offered, so a field that lost its name in the markup saves
/// nothing here. The saved values are read back from the stores.
/// </summary>
public class EventFormsTests
{
    private const string Gid = "123456789";

    private static List<string> Sorted(params string[] names) => [.. names.Order(StringComparer.Ordinal)];

    [Fact]
    public async Task The_events_page_forms_create_an_event_and_save_the_settings()
    {
        using var env = new EventsEnv();
        var owner = await AdminSession.SignedInAsync(env.Site);
        var type = await env.TypeAsync();
        var html = await (await owner.GetAsync("/admin/events")).Content.ReadAsStringAsync();

        var create = One(html, "/admin/events");
        Assert.Equal(Sorted("typeId", "starts", "note"), create.Offered);
        var created = await create.SubmitAsync(
            owner,
            "/admin/events",
            Changes(("typeId", type.Id.ToString(CultureInfo.InvariantCulture)), ("starts", "2026-12-20T18:30"), ("note", "Bring shields"))
        );
        Assert.Equal(HttpStatusCode.Redirect, created.StatusCode);
        var ev = (await env.Events.RecentAsync(env.Now.AddDays(-1), 5)).Single();
        Assert.Equal((type.Id, new DateTime(2026, 12, 20, 18, 30, 0), "Bring shields"), (ev.TypeId, ev.StartsUtc, ev.Note));

        var form = One(html, "/admin/events/settings");
        Assert.Equal(
            Sorted(
                "whoMay",
                "allianceTags",
                "createAheadHours",
                "reminderMinutes",
                "calendarDays",
                "dailyReset",
                "recaptcha",
                "intro",
                "reliabilityMinEvents"
            ),
            form.Offered
        );
        var saved = await form.SubmitAsync(
            owner,
            "/admin/events",
            Changes(
                ("whoMay", "Anyone"),
                ("allianceTags", "ABC, def"),
                ("createAheadHours", "36"),
                ("reminderMinutes", "20"),
                ("calendarDays", "9"),
                ("dailyReset", "03:30"),
                ("recaptcha", "true"),
                ("intro", "Sign up early"),
                ("reliabilityMinEvents", "4")
            )
        );
        Assert.Equal("/admin/events?done=saved", saved.Headers.Location!.OriginalString);
        var s = await env.Get<ISiteSettingsService>().GetAsync();
        Assert.Equal(
            (GiftRedeemAudience.Anyone, 36, 20, 9, "03:30", true, "Sign up early", 4),
            (
                s.EventSignupWhoMay,
                s.EventCreateAheadHours,
                s.EventReminderMinutes,
                s.EventCalendarDays,
                s.GameDailyResetUtc,
                s.EventSignupRecaptcha,
                s.EventSignupsIntro,
                s.EventReliabilityMinEvents
            )
        );
        Assert.Equal(["ABC", "def"], s.EventAllianceTags);

        // An unticked box sends nothing, and the page then saves it as off.
        var again = await (await owner.GetAsync("/admin/events")).Content.ReadAsStringAsync();
        var off = await One(again, "/admin/events/settings").SubmitAsync(owner, "/admin/events", Changes(("recaptcha", null)));
        Assert.Equal("/admin/events?done=saved", off.Headers.Location!.OriginalString);
        Assert.False((await env.Get<ISiteSettingsService>().GetAsync()).EventSignupRecaptcha);
    }

    [Fact]
    public async Task The_event_page_forms_change_state_note_entries_and_lineup()
    {
        using var env = new EventsEnv();
        env.KnowPlayer(Gid, name: "Ann", power: 55_000_000);
        var owner = await AdminSession.SignedInAsync(env.Site);
        var ev = await env.EventAsync();
        var type = await env.TypeAsync();
        await env.Signups.AddByOwnerAsync(ev, type, new SignupInput(Gid, null, null, null, null, null));
        var url = $"/admin/events/{ev.Id}";

        async Task<string> Page() => await (await owner.GetAsync(url)).Content.ReadAsStringAsync();
        var html = await Page();
        Assert.Equal(HttpStatusCode.Redirect, (await One(html, url + "/state/close").SubmitAsync(owner, url)).StatusCode);
        Assert.True((await env.Events.GetAsync(ev.Id))!.Closed);
        await One(await Page(), url + "/state/reopen").SubmitAsync(owner, url);
        Assert.False((await env.Events.GetAsync(ev.Id))!.Closed);
        await One(await Page(), url + "/state/cancel").SubmitAsync(owner, url);
        Assert.True((await env.Events.GetAsync(ev.Id))!.Cancelled);
        await One(await Page(), url + "/state/uncancel").SubmitAsync(owner, url);
        Assert.False((await env.Events.GetAsync(ev.Id))!.Cancelled);

        html = await Page();
        var note = One(html, url + "/note");
        Assert.Equal(Sorted("note"), note.Offered);
        await note.SubmitAsync(owner, url, Changes(("note", "Rally at the gate")));
        Assert.Equal("Rally at the gate", (await env.Events.GetAsync(ev.Id))!.Note);

        var signup = (await env.Signups.ListAsync(ev.Id)).Single();
        var attendance = One(html, $"{url}/signups/{signup.Id}/attendance");
        await attendance.SubmitAsync(owner, url, pressed: [new("attendance", "joined")]);
        Assert.Equal("joined", (await env.Signups.GetAsync(signup.Id))!.Attendance);
        await attendance.SubmitAsync(owner, url, pressed: [new("attendance", "no_show")]);
        Assert.Equal("no_show", (await env.Signups.GetAsync(signup.Id))!.Attendance);
        await attendance.SubmitAsync(owner, url, pressed: [new("attendance", "")]);
        Assert.Null((await env.Signups.GetAsync(signup.Id))!.Attendance);

        var add = One(html, url + "/signups");
        Assert.Equal(Sorted("governorId"), add.Offered);
        env.KnowPlayer("987654321", name: "Bo");
        await add.SubmitAsync(owner, url, Changes(("governorId", "987654321")));
        Assert.Equal(2, (await env.Signups.ListAsync(ev.Id)).Count);

        // The lineup tools: suggest builds the places, a move form puts a player somewhere else, publish and hide.
        await One(await Page(), url + "/lineup/suggest").SubmitAsync(owner, url);
        html = await Page();
        var move = With(html, url + "/lineup/move")[0];
        Assert.Equal(Sorted("governorId", "place"), move.Offered);
        var moved = await move.SubmitAsync(owner, url, Changes(("place", "bench")));
        Assert.Equal(HttpStatusCode.Redirect, moved.StatusCode);
        var slots = await env.Get<LineupService>().GetAsync(ev.Id);
        Assert.Contains(slots, s => s.GovernorId == move.ValueOf("governorId") && s.Team == 0);

        await One(await Page(), url + "/lineup/publish").SubmitAsync(owner, url);
        Assert.NotNull((await env.Events.GetAsync(ev.Id))!.LineupPublishedUtc);
        await One(await Page(), url + "/lineup/unpublish").SubmitAsync(owner, url);
        Assert.Null((await env.Events.GetAsync(ev.Id))!.LineupPublishedUtc);
    }

    [Fact]
    public async Task The_sign_up_edit_form_saves_every_answer_the_type_asks_and_the_remove_form_removes()
    {
        using var env = new EventsEnv();
        env.KnowPlayer(Gid, name: "Ann", power: 55_000_000);
        var owner = await AdminSession.SignedInAsync(env.Site);
        // A type that asks every question, so every field must be on the page.
        var asking = (await env.TypeAsync()) with
        {
            AskAvailability = true,
            AskTroopType = true,
            AskTroopTier = true,
            AskTruegold = true,
            AskNote = true,
        };
        await env.Types.SaveAsync(asking);
        var ev = await env.EventAsync();
        await env.Signups.AddByOwnerAsync(ev, asking, new SignupInput(Gid, [18], null, null, null, null));
        var signup = (await env.Signups.ListAsync(ev.Id)).Single();
        var url = $"/admin/events/{ev.Id}/signups/{signup.Id}";
        var html = await (await owner.GetAsync(url)).Content.ReadAsStringAsync();

        var form = One(html, url);
        Assert.Equal(Sorted("hours", "troopType", "troopTier", "truegold", "note"), form.Offered);
        var saved = await form.SubmitAsync(
            owner,
            url,
            Changes(
                ("hours", null),
                ("troopType", EventSettings.TroopTypes.DefaultOf()[0]),
                ("troopTier", "5"),
                ("truegold", "3"),
                ("note", "Ready at 19")
            ),
            pressed: [new("hours", "19"), new("hours", "21")]
        );
        Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
        var after = (await env.Signups.GetAsync(signup.Id))!;
        Assert.Equal(
            ("19,21", EventSettings.TroopTypes.DefaultOf()[0], 5, 3, "Ready at 19"),
            (string.Join(",", after.Hours), after.TroopType, after.TroopTier, after.Truegold, after.Note)
        );

        var eventHtml = await (await owner.GetAsync($"/admin/events/{ev.Id}")).Content.ReadAsStringAsync();
        var remove = One(eventHtml, url + "/remove");
        Assert.True(remove.InsideConfirm);
        await remove.SubmitAsync(owner, $"/admin/events/{ev.Id}");
        Assert.Empty(await env.Signups.ListAsync(ev.Id));
    }

    [Fact]
    public async Task The_event_type_forms_save_every_field_and_the_remove_form_removes()
    {
        using var env = new EventsEnv();
        var owner = await AdminSession.SignedInAsync(env.Site);

        var newHtml = await (await owner.GetAsync("/admin/event-types/new")).Content.ReadAsStringAsync();
        var form = One(newHtml, "/admin/event-types/new");
        Assert.Equal(
            Sorted(
                "Name[en]",
                "Name[ar]",
                "Description[en]",
                "Description[ar]",
                "Slug",
                "SortOrder",
                "Enabled",
                "DeadlineMinutes",
                "DurationMinutes",
                "MaxSignups",
                "RepeatKind",
                "RepeatEvery",
                "RepeatDays",
                "RepeatDayOfMonth",
                "RepeatTime",
                "RepeatZone",
                "RepeatStart",
                "RepeatEnd",
                "HasTeams",
                "Teams",
                "RowsPerTeam",
                "RowSize",
                "AskAvailability",
                "AskTroopType",
                "AskTroopTier",
                "AskTruegold",
                "AskNote",
                "TroopTierMax",
                "TruegoldMax",
                "WaitlistEnabled",
                "WaitlistMax"
            ),
            form.Offered
        );
        var created = await form.SubmitAsync(
            owner,
            "/admin/event-types/new",
            Changes(
                ("Name[en]", "Trap run"),
                ("Name[ar]", "جولة الفخ"),
                ("Description[en]", "Weekly trap"),
                ("Description[ar]", "فخ أسبوعي"),
                ("Slug", "trap-run"),
                ("SortOrder", "7"),
                ("Enabled", "true"),
                ("DeadlineMinutes", "45"),
                ("DurationMinutes", "90"),
                ("MaxSignups", "40"),
                ("RepeatKind", "every_n_days"),
                ("RepeatEvery", "3"),
                ("RepeatTime", "19:00"),
                ("RepeatZone", "UTC"),
                ("RepeatStart", "2026-12-21"),
                ("HasTeams", "true"),
                ("Teams", "3"),
                ("RowsPerTeam", "2"),
                ("RowSize", "4"),
                ("AskAvailability", "true"),
                ("AskTroopType", "true"),
                ("AskTroopTier", "true"),
                ("AskTruegold", "true"),
                ("AskNote", "true"),
                ("TroopTierMax", "9"),
                ("TruegoldMax", "6")
            )
        );
        Assert.StartsWith("/admin/event-types?done=added", created.Headers.Location!.OriginalString);
        var type = (await env.Types.FindBySlugAsync("trap-run"))!;
        Assert.Equal(
            ("Trap run", "جولة الفخ", "Weekly trap", "فخ أسبوعي"),
            (type.Names["en"], type.Names["ar"], type.Descriptions["en"], type.Descriptions["ar"])
        );
        Assert.Equal((true, 7, 45, 90, 40), (type.Enabled, type.SortOrder, type.DeadlineMinutes, type.DurationMinutes, type.MaxSignups));
        Assert.Equal((true, 3, 2, 4), (type.HasTeams, type.Teams, type.RowsPerTeam, type.RowSize));
        Assert.Equal(
            (true, true, true, true, true, 9, 6),
            (
                type.AskAvailability,
                type.AskTroopType,
                type.AskTroopTier,
                type.AskTruegold,
                type.AskNote,
                type.TroopTierMax,
                type.TruegoldMax
            )
        );
        Assert.Equal(new RepeatRule(3, new DateTime(2026, 12, 21, 19, 0, 0, DateTimeKind.Utc)), type.Repeat);

        var editUrl = $"/admin/event-types/{type.Id}";
        var editHtml = await (await owner.GetAsync(editUrl)).Content.ReadAsStringAsync();
        var edit = One(editHtml, editUrl);
        Assert.Equal("جولة الفخ", edit.ValueOf("Name[ar]"));
        var changed = await edit.SubmitAsync(owner, editUrl, Changes(("Name[en]", "Trap run II"), ("AskNote", null), ("Teams", "4")));
        Assert.Equal("/admin/event-types?done=saved", changed.Headers.Location!.OriginalString);
        var after = (await env.Types.GetAsync(type.Id))!;
        Assert.Equal(("Trap run II", "جولة الفخ", false, 4), (after.Names["en"], after.Names["ar"], after.AskNote, after.Teams));

        var listHtml = await (await owner.GetAsync("/admin/event-types")).Content.ReadAsStringAsync();
        var remove = One(listHtml, editUrl + "/remove");
        Assert.True(remove.InsideConfirm);
        await remove.SubmitAsync(owner, "/admin/event-types");
        Assert.Null(await env.Types.GetAsync(type.Id));
    }
}

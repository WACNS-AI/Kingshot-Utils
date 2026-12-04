using System.Globalization;
using System.Net;
using Kingshot_Utils.Events;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Admin;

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

        var create = RenderedForm.Find(html, "/admin/events");
        Assert.Equal(Sorted("typeId", "starts", "note"), create.Offered);
        var created = await create
            .With("typeId", type.Id.ToString(CultureInfo.InvariantCulture))
            .With("starts", "2026-12-20T18:30")
            .With("note", "Bring shields")
            .PostAsync(owner, "/admin/events");
        Assert.Equal(HttpStatusCode.Redirect, created.StatusCode);
        var ev = (await env.Events.RecentAsync(env.Now.AddDays(-1), 5)).Single();
        Assert.Equal((type.Id, new DateTime(2026, 12, 20, 18, 30, 0), "Bring shields"), (ev.TypeId, ev.StartsUtc, ev.Note));

        var form = RenderedForm.Find(html, "/admin/events/settings");
        Assert.Equal(Sorted("whoMay",
                "allianceTags",
                "createAheadHours",
                "reminderMinutes",
                "calendarDays",
                "dailyReset",
                "recaptcha",
                "intro",
                "reliabilityMinEvents"), form.Offered);
        var saved = await form.With("whoMay", "Anyone")
            .With("allianceTags", "ABC, def")
            .With("createAheadHours", "36")
            .With("reminderMinutes", "20")
            .With("calendarDays", "9")
            .With("dailyReset", "03:30")
            .With("recaptcha", "true")
            .With("intro", "Sign up early")
            .With("reliabilityMinEvents", "4")
            .PostAsync(owner, "/admin/events");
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
        var off = await RenderedForm.Find(again, "/admin/events/settings").Without("recaptcha").PostAsync(owner, "/admin/events");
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

        var html = await (await owner.GetAsync(url)).Content.ReadAsStringAsync();
        var closed = await RenderedForm.Find(html, url + "/state/close").PostAsync(owner, url);
        Assert.Equal(HttpStatusCode.Redirect, closed.StatusCode);
        Assert.True((await env.Events.GetAsync(ev.Id))!.Closed);
        html = await (await owner.GetAsync(url)).Content.ReadAsStringAsync();
        await RenderedForm.Find(html, url + "/state/reopen").PostAsync(owner, url);
        Assert.False((await env.Events.GetAsync(ev.Id))!.Closed);
        await RenderedForm.Find(html, url + "/state/cancel").PostAsync(owner, url);
        Assert.True((await env.Events.GetAsync(ev.Id))!.Cancelled);
        html = await (await owner.GetAsync(url)).Content.ReadAsStringAsync();
        await RenderedForm.Find(html, url + "/state/uncancel").PostAsync(owner, url);
        Assert.False((await env.Events.GetAsync(ev.Id))!.Cancelled);

        var note = RenderedForm.Find(html, url + "/note");
        Assert.Equal(Sorted("note"), note.Offered);
        await note.With("note", "Rally at the gate").PostAsync(owner, url);
        Assert.Equal("Rally at the gate", (await env.Events.GetAsync(ev.Id))!.Note);

        var signup = (await env.Signups.ListAsync(ev.Id)).Single();
        var attendance = RenderedForm.Find(html, $"{url}/signups/{signup.Id}/attendance");
        await attendance.Pressing("attendance", "no_show").PostAsync(owner, url);
        Assert.Equal("no_show", (await env.Signups.GetAsync(signup.Id))!.Attendance);

        var add = RenderedForm.Find(html, url + "/signups");
        Assert.Equal(Sorted("governorId"), add.Offered);
        env.KnowPlayer("987654321", name: "Bo");
        await add.With("governorId", "987654321").PostAsync(owner, url);
        Assert.Equal(2, (await env.Signups.ListAsync(ev.Id)).Count);

        // The lineup tools: suggest builds the places, a move form puts a player somewhere else.
        await RenderedForm.Find(html, url + "/lineup/suggest").PostAsync(owner, url);
        html = await (await owner.GetAsync(url)).Content.ReadAsStringAsync();
        var move = RenderedForm.Find(html, url + "/lineup/move");
        Assert.Equal(Sorted("governorId", "place"), move.Offered);
        var moved = await move.With("place", "bench").PostAsync(owner, url);
        Assert.Equal(HttpStatusCode.Redirect, moved.StatusCode);
        var slots = await env.Get<LineupService>().GetAsync(ev.Id);
        Assert.Contains(slots, s => s.GovernorId == move.Value("governorId") && s.Team == 0);

        html = await (await owner.GetAsync(url)).Content.ReadAsStringAsync();
        var publish = await RenderedForm.Find(html, url + "/lineup/publish").PostAsync(owner, url);
        Assert.Equal(HttpStatusCode.Redirect, publish.StatusCode);
        Assert.NotNull((await env.Events.GetAsync(ev.Id))!.LineupPublishedUtc);
    }

    [Fact]
    public async Task The_sign_up_edit_form_saves_every_answer_and_the_remove_form_removes()
    {
        using var env = new EventsEnv();
        env.KnowPlayer(Gid, name: "Ann", power: 55_000_000);
        var owner = await AdminSession.SignedInAsync(env.Site);
        var ev = await env.EventAsync();
        var type = await env.TypeAsync();
        await env.Signups.AddByOwnerAsync(ev, type, new SignupInput(Gid, [18], null, null, null, null));
        var signup = (await env.Signups.ListAsync(ev.Id)).Single();
        var url = $"/admin/events/{ev.Id}/signups/{signup.Id}";
        var html = await (await owner.GetAsync(url)).Content.ReadAsStringAsync();

        var form = RenderedForm.Find(html, url);
        Assert.Contains("hours", form.Names);
        var edited = form.Without("hours").Pressing("hours", "19").Pressing("hours", "21");
        if (form.Names.Contains("troopType"))
            edited = edited.With("troopType", SignupService.TroopTypes[0]);
        if (form.Names.Contains("troopTier"))
            edited = edited.With("troopTier", "5");
        if (form.Names.Contains("truegold"))
            edited = edited.With("truegold", "3");
        if (form.Names.Contains("note"))
            edited = edited.With("note", "Ready at 19");
        var saved = await edited.PostAsync(owner, url);
        Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
        var after = (await env.Signups.GetAsync(signup.Id))!;
        Assert.Equal([19, 21], after.Hours);
        if (form.Names.Contains("troopType"))
            Assert.Equal(SignupService.TroopTypes[0], after.TroopType);
        if (form.Names.Contains("troopTier"))
            Assert.Equal(5, after.TroopTier);
        if (form.Names.Contains("truegold"))
            Assert.Equal(3, after.Truegold);
        if (form.Names.Contains("note"))
            Assert.Equal("Ready at 19", after.Note);

        var eventHtml = await (await owner.GetAsync($"/admin/events/{ev.Id}")).Content.ReadAsStringAsync();
        await RenderedForm.Find(eventHtml, url + "/remove").PostAsync(owner, $"/admin/events/{ev.Id}");
        Assert.Empty(await env.Signups.ListAsync(ev.Id));
    }

    [Fact]
    public async Task The_event_type_forms_save_every_field_and_the_remove_form_removes()
    {
        using var env = new EventsEnv();
        var owner = await AdminSession.SignedInAsync(env.Site);

        var listHtml = await (await owner.GetAsync("/admin/event-types")).Content.ReadAsStringAsync();
        var newHtml = await (await owner.GetAsync("/admin/event-types/new")).Content.ReadAsStringAsync();
        var form = RenderedForm.Find(newHtml, "/admin/event-types/new");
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
                "RepeatEveryDays",
                "RepeatFirst",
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
                "TruegoldMax"), form.Offered);
        var created = await form.With("Name[en]", "Trap run")
            .With("Name[ar]", "جولة الفخ")
            .With("Description[en]", "Weekly trap")
            .With("Description[ar]", "فخ أسبوعي")
            .With("Slug", "trap-run")
            .With("SortOrder", "7")
            .With("Enabled", "true")
            .With("DeadlineMinutes", "45")
            .With("DurationMinutes", "90")
            .With("MaxSignups", "40")
            .With("RepeatEveryDays", "3")
            .With("RepeatFirst", "2026-12-21T19:00")
            .With("HasTeams", "true")
            .With("Teams", "3")
            .With("RowsPerTeam", "2")
            .With("RowSize", "4")
            .With("AskAvailability", "true")
            .With("AskTroopType", "true")
            .With("AskTroopTier", "true")
            .With("AskTruegold", "true")
            .With("AskNote", "true")
            .With("TroopTierMax", "9")
            .With("TruegoldMax", "6")
            .PostAsync(owner, "/admin/event-types/new");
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

        // The edit page shows what was saved, and posting it back unchanged saves the same thing.
        var editUrl = $"/admin/event-types/{type.Id}";
        var editHtml = await (await owner.GetAsync(editUrl)).Content.ReadAsStringAsync();
        var edit = RenderedForm.Find(editHtml, editUrl);
        Assert.Equal("جولة الفخ", edit.Value("Name[ar]"));
        var changed = await edit.With("Name[en]", "Trap run II").Without("AskNote").With("Teams", "4").PostAsync(owner, editUrl);
        Assert.Equal("/admin/event-types?done=saved", changed.Headers.Location!.OriginalString);
        var after = (await env.Types.GetAsync(type.Id))!;
        Assert.Equal(("Trap run II", "جولة الفخ", false, 4), (after.Names["en"], after.Names["ar"], after.AskNote, after.Teams));

        listHtml = await (await owner.GetAsync("/admin/event-types")).Content.ReadAsStringAsync();
        await RenderedForm.Find(listHtml, editUrl + "/remove").PostAsync(owner, "/admin/event-types");
        Assert.Null(await env.Types.GetAsync(type.Id));
    }
}

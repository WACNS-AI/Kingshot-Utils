using System.Globalization;
using Kingshot_Utils.Features.Events;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Tests.Events;

public class EventServiceTests
{
    private const string Gid = "123456789";

    private static SignupInput Input(string? id = Gid, int[]? hours = null, string? troop = null, int? tier = null, int? tg = null) =>
        new(id, hours, troop, tier, tg, null);

    // ------------------------------------------------------------------ types --

    [Fact]
    public async Task Seeded_types_exist_with_both_languages()
    {
        using var env = new EventsEnv();
        var all = await env.Types.AllAsync();
        Assert.Equal(["bear-hunt", "swordland-showdown", "tri-alliance-clash", "vikings-vengeance"], all.Select(t => t.Slug));
        var sw = all[1];
        Assert.Equal("Swordland Showdown", sw.Name(CultureInfo.GetCultureInfo("en")));
        Assert.Equal("مواجهة أرض السيوف", sw.Name(CultureInfo.GetCultureInfo("ar")));
        Assert.True(sw.HasTeams);
        Assert.All(all, t => Assert.Null(t.Repeat));
    }

    [Fact]
    public void Name_falls_back_to_english()
    {
        var names = new Dictionary<string, string> { ["en"] = "Bear Hunt", ["ar"] = "  " };
        Assert.Equal("Bear Hunt", LocalizedText.Pick(names, CultureInfo.GetCultureInfo("ar")));
        Assert.Null(LocalizedText.Pick(new Dictionary<string, string>(), CultureInfo.GetCultureInfo("en")));
    }

    [Fact]
    public async Task Type_with_events_cannot_be_removed()
    {
        using var env = new EventsEnv();
        var ev = await env.EventAsync();
        Assert.False(await env.Types.RemoveAsync(ev.TypeId));
        var bear = await env.TypeAsync("bear-hunt");
        Assert.True(await env.Types.RemoveAsync(bear.Id));
    }

    // ------------------------------------------------------------------ events --

    [Fact]
    public async Task Create_sets_deadline_and_end_from_type_and_raises_scheduled()
    {
        using var env = new EventsEnv();
        var type = await env.TypeAsync();
        var start = env.Now.AddDays(2);
        var ev = (await env.Events.CreateAsync(type, start, "Bring shields", false))!;

        Assert.Equal(start.AddMinutes(-type.DeadlineMinutes), ev.DeadlineUtc);
        Assert.Equal(start.AddMinutes(type.DurationMinutes), ev.EndsUtc);
        Assert.Equal(EventStore.CodeLength, ev.Code.Length);
        Assert.Equal("Bring shields", ev.Note);
        Assert.Single(env.Raised.All.OfType<EventScheduled>(), e => e.EventId == ev.Id && e.TypeSlug == "swordland-showdown");
    }

    [Fact]
    public async Task Duplicate_start_returns_null()
    {
        using var env = new EventsEnv();
        var type = await env.TypeAsync();
        var start = env.Now.AddDays(2);
        Assert.NotNull(await env.Events.CreateAsync(type, start, null, false));
        Assert.Null(await env.Events.CreateAsync(type, start, null, true));
    }

    [Fact]
    public async Task Next_skips_cancelled_and_past()
    {
        using var env = new EventsEnv();
        var past = await env.EventAsync(inHours: -10);
        var cancelled = await env.EventAsync(inHours: 5);
        await env.Events.SetCancelledAsync(cancelled.Id, true);
        var next = await env.EventAsync(inHours: 30);
        await env.EventAsync(inHours: 60);

        Assert.Equal(next.Id, (await env.Events.NextForTypeAsync(past.TypeId, env.Now))!.Id);
    }

    // ------------------------------------------------------------------ repeat rule and job --

    [Fact]
    public void Every_two_days_from_first()
    {
        var rule = new RepeatRule(2, new DateTime(2026, 11, 15, 20, 0, 0, DateTimeKind.Utc));
        var from = new DateTime(2026, 11, 15, 10, 0, 0, DateTimeKind.Utc);
        Assert.Equal(
            [new DateTime(2026, 11, 15, 20, 0, 0), new DateTime(2026, 11, 17, 20, 0, 0), new DateTime(2026, 11, 19, 20, 0, 0)],
            rule.Occurrences(from, from.AddDays(5)).ToList()
        );
        // After the first: the next step on the grid, never a time between steps.
        Assert.Equal(
            new DateTime(2026, 11, 21, 20, 0, 0),
            rule.Occurrences(new DateTime(2026, 11, 19, 20, 0, 1, DateTimeKind.Utc), from.AddDays(30)).First()
        );
    }

    [Fact]
    public async Task Job_creates_each_occurrence_once()
    {
        using var env = new EventsEnv();
        var bear = await env.TypeAsync("bear-hunt");
        await env.Types.SaveAsync(bear with { Recurrence = new RepeatRule(2, env.Now.AddHours(3)).ToRecurrence() });
        await env.Configure(s => s with { EventCreateAheadHours = 72 });

        var job = env.NewJob();
        var first = await job.TickAsync(env.Now, CancellationToken.None);
        var second = await job.TickAsync(env.Now, CancellationToken.None);

        Assert.Equal(2, first.Created); // +3h and +51h fall inside 72 hours
        Assert.Equal(0, second.Created);
        Assert.Equal(2, await env.Db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM events WHERE from_rule = TRUE"));
    }

    [Fact]
    public async Task Starting_soon_raised_once()
    {
        using var env = new EventsEnv();
        await env.Configure(s => s with { EventReminderMinutes = 30 });
        var ev = await env.EventAsync(inHours: 0.25);
        await env.EventAsync(inHours: 5);

        var job = env.NewJob();
        Assert.Equal(1, (await job.TickAsync(env.Now, CancellationToken.None)).Reminded);
        Assert.Equal(0, (await job.TickAsync(env.Now, CancellationToken.None)).Reminded);
        Assert.Single(env.Raised.All.OfType<EventStartingSoon>(), e => e.EventId == ev.Id);
    }

    // ------------------------------------------------------------------ sign-ups --

    [Fact]
    public async Task Signup_saves_power_and_gives_a_token()
    {
        using var env = new EventsEnv();
        await env.Home();
        env.KnowPlayer(Gid, power: 42_000_000);
        var ev = await env.EventAsync();
        var type = await env.TypeAsync();

        var outcome = await env.Signups.SubmitAsync(ev, type, Input(hours: [20, 21], troop: "cavalry", tier: 9, tg: 3), null);

        Assert.Equal(SignupResult.Saved, outcome.Result);
        Assert.True(outcome.Verified);
        var mine = (await env.Signups.FindByTokenAsync(ev.Id, outcome.Token))!;
        Assert.Equal(42_000_000, mine.Power);
        Assert.Equal([20, 21], mine.Hours);
        Assert.Equal("cavalry", mine.TroopType);
        Assert.Equal(9, mine.TroopTier);
        Assert.Equal(3, mine.Truegold);
        Assert.NotEqual(outcome.Token, await env.Db.ExecuteScalarAsync<string>("SELECT edit_token_hash FROM event_signups"));
    }

    [Fact]
    public async Task Second_signup_without_token_is_refused()
    {
        using var env = new EventsEnv();
        env.KnowPlayer(Gid);
        var ev = await env.EventAsync();
        var type = await env.TypeAsync();
        await env.Signups.SubmitAsync(ev, type, Input(), null);

        Assert.Equal(SignupResult.AlreadySignedUp, (await env.Signups.SubmitAsync(ev, type, Input(), null)).Result);
        Assert.Equal(1, await env.Signups.CountAsync(ev.Id));
    }

    [Fact]
    public async Task Token_changes_answers_and_withdraws()
    {
        using var env = new EventsEnv();
        env.KnowPlayer(Gid);
        var ev = await env.EventAsync();
        var type = await env.TypeAsync();
        var token = (await env.Signups.SubmitAsync(ev, type, Input(tier: 5), null)).Token;

        Assert.Equal(SignupResult.Updated, (await env.Signups.SubmitAsync(ev, type, Input(null, tier: 7), token)).Result);
        Assert.Equal(7, (await env.Signups.FindByTokenAsync(ev.Id, token))!.TroopTier);
        Assert.Equal(SignupResult.Updated, await env.Signups.WithdrawAsync(ev, token));
        Assert.Equal(0, await env.Signups.CountAsync(ev.Id));
        Assert.Equal(SignupResult.NotFoundEntry, await env.Signups.WithdrawAsync(ev, token));
    }

    [Fact]
    public async Task Signup_after_deadline_is_refused()
    {
        using var env = new EventsEnv();
        env.KnowPlayer(Gid);
        var type = await env.TypeAsync(); // deadline 720 minutes before start
        var ev = (await env.Events.CreateAsync(type, env.Now.AddHours(6), null, false))!;
        Assert.Equal(SignupResult.Closed, (await env.Signups.SubmitAsync(ev, type, Input(), null)).Result);

        var later = await env.EventAsync(inHours: 48);
        await env.Events.SetClosedAsync(later.Id, true);
        Assert.Equal(
            SignupResult.Closed,
            (await env.Signups.SubmitAsync((await env.Events.GetAsync(later.Id))!, type, Input(), null)).Result
        );
        Assert.Equal(0, await env.Signups.CountAsync(later.Id));
    }

    [Fact]
    public async Task Switched_off_type_takes_no_signups()
    {
        using var env = new EventsEnv();
        env.KnowPlayer(Gid);
        var ev = await env.EventAsync();
        var type = await env.TypeAsync();
        await env.Types.SaveAsync(type with { Enabled = false });

        Assert.Equal(SignupResult.Closed, (await env.Signups.SubmitAsync(ev, (await env.TypeAsync())!, Input(), null)).Result);
    }

    [Fact]
    public async Task Signup_is_kept_when_MightPulse_is_down()
    {
        using var env = new EventsEnv();
        await env.Home();
        env.MightPulse.Player.Returns(MightPulseStatus.Unavailable);
        var ev = await env.EventAsync();

        var outcome = await env.Signups.SubmitAsync(ev, await env.TypeAsync(), Input(), null);

        Assert.Equal(SignupResult.Saved, outcome.Result);
        Assert.False(outcome.Verified);
        var row = Assert.Single(await env.Signups.ListAsync(ev.Id));
        Assert.Null(row.Power);
        Assert.False(row.Verified);
    }

    [Fact]
    public async Task Other_alliance_is_refused_by_default()
    {
        using var env = new EventsEnv();
        await env.Home();
        env.KnowPlayer(Gid, tag: "XYZ");
        env.KnowPlayer("987654321", kid: 99);
        var ev = await env.EventAsync();
        var type = await env.TypeAsync();

        Assert.Equal(SignupResult.NotAllowed, (await env.Signups.SubmitAsync(ev, type, Input(), null)).Result);
        Assert.Equal(SignupResult.NotAllowed, (await env.Signups.SubmitAsync(ev, type, Input("987654321"), null)).Result);

        await env.Configure(s => s with { EventAllianceTags = ["XYZ"] });
        Assert.Equal(SignupResult.Saved, (await env.Signups.SubmitAsync(ev, type, Input(), null)).Result);
        await env.Configure(s => s with { EventSignupWhoMay = GiftRedeemAudience.Anyone });
        Assert.Equal(SignupResult.Saved, (await env.Signups.SubmitAsync(ev, type, Input("987654321"), null)).Result);
    }

    [Fact]
    public async Task Full_event_and_bad_answers_are_refused()
    {
        using var env = new EventsEnv();
        env.KnowPlayer(Gid);
        env.KnowPlayer("987654321");
        var type = await env.TypeAsync();
        await env.Types.SaveAsync(type with { MaxSignups = 1, WaitlistEnabled = false });
        type = await env.TypeAsync();
        var ev = await env.EventAsync();

        Assert.Equal(SignupResult.InvalidAnswer, (await env.Signups.SubmitAsync(ev, type, Input(tier: 99), null)).Result);
        Assert.Equal(SignupResult.InvalidAnswer, (await env.Signups.SubmitAsync(ev, type, Input(hours: [24]), null)).Result);
        Assert.Equal(SignupResult.InvalidAnswer, (await env.Signups.SubmitAsync(ev, type, Input(troop: "dragons"), null)).Result);
        Assert.Equal(SignupResult.InvalidId, (await env.Signups.SubmitAsync(ev, type, Input("12ab"), null)).Result);
        Assert.Equal(SignupResult.Saved, (await env.Signups.SubmitAsync(ev, type, Input(), null)).Result);
        Assert.Equal(SignupResult.Full, (await env.Signups.SubmitAsync(ev, type, Input("987654321"), null)).Result);
    }

    [Fact]
    public async Task ConcurrentSignupsCannotExceedOneAvailableSlot()
    {
        using var env = new EventsEnv();
        env.KnowPlayer(Gid);
        env.KnowPlayer("987654321");
        var ev = await env.EventAsync();
        var type = (await env.TypeAsync()) with { MaxSignups = 1, WaitlistEnabled = false };
        var outcomes = await Task.WhenAll(
            env.Signups.SubmitAsync(ev, type, Input(), null),
            env.Signups.SubmitAsync(ev, type, Input("987654321"), null));
        Assert.Single(outcomes, result => result.Result == SignupResult.Saved);
        Assert.Single(outcomes, result => result.Result == SignupResult.Full);
        Assert.Single(await env.Signups.ListAsync(ev.Id));
    }

    [Fact]
    public async Task Unasked_answers_are_dropped()
    {
        using var env = new EventsEnv();
        env.KnowPlayer(Gid);
        var bear = await env.TypeAsync("bear-hunt"); // asks troop type and tier, not availability or Truegold
        var ev = await env.EventAsync("bear-hunt");
        await env.Signups.SubmitAsync(ev, bear, Input(hours: [1], tg: 4, tier: 8), null);

        var row = Assert.Single(await env.Signups.ListAsync(ev.Id));
        Assert.Null(row.Availability);
        Assert.Null(row.Truegold);
        Assert.Equal(8, row.TroopTier);
    }

    [Fact]
    public async Task Attendance_marks_and_reliability_counts()
    {
        using var env = new EventsEnv();
        env.KnowPlayer(Gid);
        var type = await env.TypeAsync();
        var a = await env.EventAsync(inHours: 24);
        var b = await env.EventAsync(inHours: 48);
        await env.Signups.SubmitAsync(a, type, Input(), null);
        await env.Signups.SubmitAsync(b, type, Input(), null);
        var rows = (await env.Signups.ListAsync(a.Id)).Concat(await env.Signups.ListAsync(b.Id)).ToList();

        Assert.True(await env.Signups.SetAttendanceAsync(rows[0].Id, SignupService.Joined));
        Assert.True(await env.Signups.SetAttendanceAsync(rows[1].Id, SignupService.NoShow));
        Assert.False(await env.Signups.SetAttendanceAsync(rows[1].Id, "maybe"));

        var r = (await env.Signups.ReliabilityAsync([Gid]))[Gid];
        Assert.Equal((1, 1), (r.Joined, r.NoShow));
    }

    // ------------------------------------------------------------------ reports --

    private static Signup Row(string id, string? name, long? power, uint? hours, string? troop = null, int? tier = null) =>
        new(1, 1, id, name, 1241, "NAM", power, true, hours, troop, tier, null, null, "self", null, DateTime.UtcNow, DateTime.UtcNow);

    [Fact]
    public void Heatmap_counts_each_hour()
    {
        var map = SignupReports.Heatmap([Row("1", "A", 1, 0b11), Row("2", "B", 1, 0b10), Row("3", "C", 1, null)]);
        Assert.Equal(1, map[0]);
        Assert.Equal(2, map[1]);
        Assert.Equal(0, map[2]);
    }

    [Fact]
    public void Tier_grid_counts_type_and_tier()
    {
        var grid = SignupReports.TierGrid(
            [Row("1", "A", 1, null, "cavalry", 9), Row("2", "B", 1, null, "cavalry", 9), Row("3", "C", 1, null, null, 10)],
            10
        );
        Assert.Equal(2, grid.Single(g => g.TroopType == "cavalry").ByTier[9]);
        Assert.Equal(1, grid.Single(g => g.TroopType == "").ByTier[10]);
    }

    [Fact]
    public void Tier_grid_keeps_a_type_removed_from_the_setting()
    {
        var grid = SignupReports.TierGrid(
            [Row("1", "A", 1, null, "siege", 3), Row("2", "B", 1, null, "archer", 3), Row("3", "C", 1, null, null, 3)],
            10,
            ["infantry", "archer"]
        );
        Assert.Equal(["archer", "siege", ""], grid.Select(g => g.TroopType));
    }

    [Fact]
    public void Csv_escapes_and_has_header()
    {
        var csv = SignupReports.Csv([Row("1", "=cmd,\"x\"", 5, 0b1)], ["id", "name"]);
        var lines = csv.Split("\r\n");
        Assert.Equal("id,name", lines[0]);
        Assert.StartsWith("1,\"'=cmd,\"\"x\"\"\",NAM,1241,5,yes,00,", lines[1]);
    }

    [Fact]
    public void Chat_summary_lists_names_and_count()
    {
        var text = SignupReports.ChatSummary(
            "Swordland Showdown",
            new DateTime(2026, 11, 20, 18, 0, 0, DateTimeKind.Utc),
            "2 signed up",
            [Row("1", "Ann", 12_300_000, null, "cavalry", 9), Row("2", null, null, null)],
            "(no name)",
            "https://x/sign-ups/abc"
        );
        Assert.Equal(
            "Swordland Showdown · 2026-11-20 18:00 UTC\n2 signed up\n1. Ann · 12.3M · cavalry T9\n2. (no name)\nhttps://x/sign-ups/abc",
            text
        );
    }

    // ------------------------------------------------------------------ calendar --

    [Fact]
    public void Next_reset_is_today_or_tomorrow()
    {
        var now = new DateTime(2026, 11, 15, 23, 59, 0, DateTimeKind.Utc);
        Assert.Equal(new DateTime(2026, 11, 16, 0, 0, 0), GameCalendarService.NextReset(now, "00:00"));
        Assert.Equal(new DateTime(2026, 11, 16, 0, 0, 0), GameCalendarService.NextReset(now, "not a time"));
        Assert.Equal(new DateTime(2026, 11, 16, 2, 30, 0), GameCalendarService.NextReset(now.AddMinutes(1), "02:30"));
        Assert.Null(GameCalendarService.ParseTimeOfDay("24:00"));
    }

    [Fact]
    public async Task Calendar_is_capped_in_sql()
    {
        using var env = new EventsEnv();
        for (var i = 0; i < 40; i++)
            await env.EventAsync(inHours: 1 + i); // all inside the 7-day window

        var cal = await env.Get<GameCalendarService>().GetAsync(CultureInfo.GetCultureInfo("en"));

        Assert.Equal(Kingshot_Utils.Features.Schedule.ScheduleSettings.MaxItems.DefaultOf(), cal.Items.Count);
    }

    [Fact]
    public async Task Projected_occurrences_fill_the_window()
    {
        using var env = new EventsEnv();
        await env.Configure(s => s with { EventCalendarDays = 7 });
        var bear = await env.TypeAsync("bear-hunt");
        await env.Types.SaveAsync(bear with { Recurrence = new RepeatRule(2, env.Now.AddHours(1)).ToRecurrence() });
        await env.EventAsync("bear-hunt", inHours: 1); // the first one exists already
        await env.EventAsync(inHours: 30);

        var cal = await env.Get<GameCalendarService>().GetAsync(CultureInfo.GetCultureInfo("en"));

        var bears = cal.Items.Where(i => i.TypeSlug == "bear-hunt").ToList();
        Assert.Equal(4, bears.Count); // +1h, +49h, +97h, +145h
        Assert.NotNull(bears[0].Code);
        Assert.All(bears.Skip(1), b => Assert.Null(b.Code));
        Assert.Contains(cal.Items, i => i.TypeSlug == "swordland-showdown" && i.Code is not null);
        Assert.Equal(new DateTime(2026, 11, 16, 0, 0, 0), cal.NextResetUtc);
    }
}

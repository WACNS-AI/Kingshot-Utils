using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Features.Schedule;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Tests.Schedule;

/// <summary>The pure rules of the schedule page (S7-a): windows, day edges, chips, the sign-up button table, grouping and the fetch decision. No database.</summary>
public class SchedulePageLogicTests
{
    private static readonly DateTime Now = new(2026, 12, 9, 15, 30, 0, DateTimeKind.Utc);

    private static SchedulePageLogic.WindowRules Rules(string mode = "game_day", string? reset = "02:00", int week = 7, int horizon = 24, int max = 60) =>
        new(mode, week, horizon, max, reset);

    private static ScheduleItem Item(
        ScheduleKind kind = ScheduleKind.OwnerEvent,
        DateTime? start = null,
        ScheduleState state = ScheduleState.Upcoming,
        long? eventId = 5,
        string? code = "abc",
        long? aid = null,
        long? huntId = null,
        IReadOnlyList<ScheduleKind>? also = null,
        DateTime? end = null
    ) =>
        new("k", kind, also ?? [], "T", null, null, start ?? Now.AddHours(1), end, state, ScheduleConfidence.Confirmed, null, aid, eventId, code, true, huntId, null);

    private static SignupSummary Summary(int inCount = 3, int? cap = 10, bool open = true, bool waitlist = false, SignupState? mine = null, int? pos = null) =>
        new(5, inCount, 0, cap, open, waitlist, mine, pos);

    [Theory]
    [InlineData("now", ScheduleView.Now)]
    [InlineData("TODAY", ScheduleView.Today)]
    [InlineData(" week ", ScheduleView.Week)]
    public void A_named_view_is_read_whatever_its_case(string value, ScheduleView expected) =>
        Assert.Equal(expected, SchedulePageLogic.ParseView(value, "now"));

    [Fact]
    public void An_unknown_view_uses_the_setting_and_an_unknown_setting_means_now()
    {
        Assert.Equal(ScheduleView.Week, SchedulePageLogic.ParseView("bogus", "week"));
        Assert.Equal(ScheduleView.Now, SchedulePageLogic.ParseView(null, "bogus"));
    }

    [Fact]
    public void The_now_window_looks_ahead_by_the_horizon_setting()
    {
        var w = SchedulePageLogic.Window(ScheduleView.Now, Now, TimeZoneInfo.Utc, Rules(horizon: 6));
        Assert.Equal(Now, w.FromUtc);
        Assert.Equal(Now.AddHours(6), w.ToUtc);
    }

    [Fact]
    public void The_today_window_is_the_game_day_from_reset_to_reset()
    {
        var w = SchedulePageLogic.Window(ScheduleView.Today, Now, TimeZoneInfo.Utc, Rules(reset: "02:00"));
        Assert.Equal(new DateTime(2026, 12, 9, 2, 0, 0, DateTimeKind.Utc), w.FromUtc);
        Assert.Equal(new DateTime(2026, 12, 10, 2, 0, 0, DateTimeKind.Utc), w.ToUtc);
        Assert.Equal(w.FromUtc, w.LastResetUtc);
        Assert.Equal(w.ToUtc, w.NextResetUtc);
    }

    [Fact]
    public void Before_the_reset_the_game_day_started_yesterday()
    {
        var early = new DateTime(2026, 12, 9, 1, 0, 0, DateTimeKind.Utc);
        var w = SchedulePageLogic.Window(ScheduleView.Today, early, TimeZoneInfo.Utc, Rules(reset: "02:00"));
        Assert.Equal(new DateTime(2026, 12, 8, 2, 0, 0, DateTimeKind.Utc), w.FromUtc);
    }

    [Fact]
    public void Local_day_mode_covers_the_viewers_own_calendar_day()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Asia/Dubai"); // UTC+4, no DST
        var w = SchedulePageLogic.Window(ScheduleView.Today, Now, zone, Rules(mode: "local_day"));
        Assert.Equal(new DateTime(2026, 12, 8, 20, 0, 0, DateTimeKind.Utc), w.FromUtc);
        Assert.Equal(new DateTime(2026, 12, 9, 20, 0, 0, DateTimeKind.Utc), w.ToUtc);
    }

    [Fact]
    public void The_week_window_is_the_setting_in_days_from_local_midnight_and_never_wider_than_the_schedule_allows()
    {
        var utc = SchedulePageLogic.Window(ScheduleView.Week, Now, TimeZoneInfo.Utc, Rules(week: 7));
        Assert.Equal(new DateTime(2026, 12, 9, 0, 0, 0, DateTimeKind.Utc), utc.FromUtc);
        Assert.Equal(new DateTime(2026, 12, 16, 0, 0, 0, DateTimeKind.Utc), utc.ToUtc);

        var capped = SchedulePageLogic.Window(ScheduleView.Week, Now, TimeZoneInfo.Utc, Rules(week: 14, max: 3));
        Assert.Equal(capped.FromUtc.AddDays(3), capped.ToUtc);
    }

    [Fact]
    public void A_day_edge_follows_daylight_saving_in_the_viewers_zone()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/London");
        // 2026-03-29 is the spring-forward day: local midnight is still GMT, and the next midnight is BST (one hour earlier in UTC).
        Assert.Equal(new DateTime(2026, 3, 29, 0, 0, 0, DateTimeKind.Utc), SchedulePageLogic.DayStartUtc(new DateOnly(2026, 3, 29), zone));
        Assert.Equal(new DateTime(2026, 3, 29, 23, 0, 0, DateTimeKind.Utc), SchedulePageLogic.DayStartUtc(new DateOnly(2026, 3, 30), zone));
    }

    [Fact]
    public void An_unknown_zone_falls_back_to_utc_and_says_so()
    {
        Assert.Same(TimeZoneInfo.Utc, SchedulePageLogic.Zone("Mars/Olympus", out var fell));
        Assert.True(fell);
        Assert.Same(TimeZoneInfo.Utc, SchedulePageLogic.Zone("UTC", out var fell2));
        Assert.False(fell2);
    }

    [Fact]
    public void The_mine_chip_is_for_signed_in_visitors_only_and_unknown_or_repeated_tokens_are_dropped()
    {
        Assert.Equal(["all", "kvk", "mine"], SchedulePageLogic.VisibleChips(["all", "kvk", "kvk", "nope", "mine"], true));
        Assert.Equal(["all", "kvk"], SchedulePageLogic.VisibleChips(["all", "kvk", "mine"], false));
        Assert.Equal(["all"], SchedulePageLogic.VisibleChips(["nope"], false));
    }

    [Fact]
    public void Chips_in_the_address_are_limited_to_the_visible_ones_and_all_means_no_filter()
    {
        var visible = new[] { "all", "kvk", "bear" };
        Assert.Empty(SchedulePageLogic.SelectedChips(null, visible));
        Assert.Empty(SchedulePageLogic.SelectedChips("all", visible));
        Assert.Empty(SchedulePageLogic.SelectedChips("mine,alliance", visible));
        Assert.Equal(new HashSet<string> { "kvk", "bear" }, SchedulePageLogic.SelectedChips("KVK, bear ,mine", visible));
    }

    [Fact]
    public void Chips_ask_the_schedule_for_their_kinds_and_mine_asks_for_everything()
    {
        Assert.Null(SchedulePageLogic.QueryKinds(new HashSet<string>()));
        Assert.Null(SchedulePageLogic.QueryKinds(new HashSet<string> { "kvk", "mine" }));
        Assert.Equal(
            new HashSet<ScheduleKind> { ScheduleKind.BearHunt, ScheduleKind.OwnerEvent, ScheduleKind.ApiEvent },
            SchedulePageLogic.QueryKinds(new HashSet<string> { "bear", "kingdom" })
        );
        Assert.Equal(
            new HashSet<ScheduleKind> { ScheduleKind.ApiEvent, ScheduleKind.OwnerEvent },
            SchedulePageLogic.QueryKinds(new HashSet<string> { "kingdom" })
        );
    }

    [Fact]
    public void Each_chip_matches_its_rows()
    {
        var none = new HashSet<long>();
        IReadOnlySet<string> Chip(string c) => new HashSet<string> { c };
        Assert.True(SchedulePageLogic.Matches(Item(ScheduleKind.KvkDay), Chip("kvk"), none, null));
        Assert.False(SchedulePageLogic.Matches(Item(ScheduleKind.BearHunt), Chip("kvk"), none, null));
        Assert.True(SchedulePageLogic.Matches(Item(ScheduleKind.BearHunt), Chip("bear"), none, null));
        Assert.True(SchedulePageLogic.Matches(Item(ScheduleKind.OwnerEvent, huntId: 9), Chip("bear"), none, null));
        Assert.False(SchedulePageLogic.Matches(Item(ScheduleKind.OwnerEvent, huntId: 9), Chip("alliance"), none, null));
        Assert.True(SchedulePageLogic.Matches(Item(ScheduleKind.OwnerEvent), Chip("alliance"), none, null));
        Assert.True(SchedulePageLogic.Matches(Item(ScheduleKind.ApiEvent), Chip("kingdom"), none, null));
        Assert.True(SchedulePageLogic.Matches(Item(ScheduleKind.OwnerEvent, also: [ScheduleKind.ApiEvent]), Chip("kingdom"), none, null));
    }

    [Fact]
    public void Mine_is_my_signups_and_my_alliances_items_and_several_chips_are_a_union()
    {
        var mine = new HashSet<string> { "mine" };
        Assert.True(SchedulePageLogic.Matches(Item(eventId: 5), mine, new HashSet<long> { 5 }, null));
        Assert.False(SchedulePageLogic.Matches(Item(eventId: 6), mine, new HashSet<long> { 5 }, null));
        Assert.True(SchedulePageLogic.Matches(Item(eventId: 6, aid: 77), mine, new HashSet<long>(), 77));
        Assert.False(SchedulePageLogic.Matches(Item(eventId: 6, aid: 77), mine, new HashSet<long>(), 78));
        Assert.True(SchedulePageLogic.Matches(Item(ScheduleKind.KvkDay), new HashSet<string> { "mine", "kvk" }, new HashSet<long>(), null));
        Assert.True(SchedulePageLogic.Matches(Item(), new HashSet<string>(), new HashSet<long>(), null));
    }

    [Fact]
    public void The_signup_button_follows_the_state_table()
    {
        Assert.Equal(SignupButtonKind.Open, SchedulePageLogic.Button(Item(), Summary()).Kind);
        Assert.Equal(SignupButtonKind.Joined, SchedulePageLogic.Button(Item(), Summary(mine: SignupState.In)).Kind);
        var wait = SchedulePageLogic.Button(Item(), Summary(inCount: 10, mine: SignupState.Waitlist, pos: 3));
        Assert.Equal((SignupButtonKind.Waitlist, 3), (wait.Kind, wait.Position));
        Assert.Equal(SignupButtonKind.JoinWaitlist, SchedulePageLogic.Button(Item(), Summary(inCount: 10, waitlist: true)).Kind);
        var full = SchedulePageLogic.Button(Item(), Summary(inCount: 10));
        Assert.Equal(SignupButtonKind.Full, full.Kind);
        Assert.True(full.Disabled);
        var closed = SchedulePageLogic.Button(Item(), Summary(open: false));
        Assert.Equal(SignupButtonKind.Closed, closed.Kind);
        Assert.True(closed.Disabled);
    }

    [Fact]
    public void An_uncapped_event_is_never_full_and_a_joined_member_sees_it_even_when_it_is_closed()
    {
        Assert.Equal(SignupButtonKind.Open, SchedulePageLogic.Button(Item(), Summary(inCount: 500, cap: null)).Kind);
        Assert.Equal(SignupButtonKind.Joined, SchedulePageLogic.Button(Item(), Summary(open: false, mine: SignupState.In)).Kind);
    }

    [Fact]
    public void An_item_with_no_signup_a_cancelled_one_or_a_missing_summary_has_no_button()
    {
        Assert.False(SchedulePageLogic.Button(Item(code: null), Summary()).Visible);
        Assert.False(SchedulePageLogic.Button(Item(eventId: null), Summary()).Visible);
        Assert.False(SchedulePageLogic.Button(Item(), null).Visible);
        Assert.False(SchedulePageLogic.Button(Item(state: ScheduleState.Cancelled), Summary()).Visible);
    }

    [Fact]
    public void The_signup_link_escapes_the_code()
    {
        Assert.Equal("/sign-ups/a%2Fb", SchedulePageLogic.Button(Item(code: "a/b"), Summary()).Href);
    }

    [Fact]
    public void An_item_has_ended_by_state_or_by_its_end_time_but_a_live_one_has_not()
    {
        Assert.True(SchedulePageLogic.IsEnded(Item(state: ScheduleState.Ended), Now));
        Assert.True(SchedulePageLogic.IsEnded(Item(end: Now.AddMinutes(-1)), Now));
        Assert.False(SchedulePageLogic.IsEnded(Item(state: ScheduleState.Live, end: Now.AddMinutes(-1)), Now));
        Assert.False(SchedulePageLogic.IsEnded(Item(end: Now.AddMinutes(5)), Now));
    }

    private static ScheduleRowVm Row(DateTime start) =>
        new(Item(start: start), SignupButtonVm.NoButton, 0, 0, null, null, false);

    [Fact]
    public void Rows_group_under_their_local_day_in_order_and_a_started_item_sits_under_the_first_day()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Asia/Dubai"); // UTC+4
        var first = new DateOnly(2026, 12, 9);
        var days = SchedulePageLogic.GroupByDay(
            [Row(new DateTime(2026, 12, 10, 21, 0, 0, DateTimeKind.Utc)), Row(new DateTime(2026, 12, 9, 10, 0, 0, DateTimeKind.Utc)), Row(new DateTime(2026, 12, 8, 23, 0, 0, DateTimeKind.Utc)), Row(new DateTime(2026, 12, 9, 9, 0, 0, DateTimeKind.Utc))],
            zone,
            first
        );
        Assert.Equal([new DateOnly(2026, 12, 9), new DateOnly(2026, 12, 11)], days.Select(d => d.Day));
        Assert.True(days[0].IsToday);
        Assert.False(days[1].IsToday);
        // 23:00 UTC on the 8th is 03:00 on the 9th in Dubai; the 21:00 UTC row of the 10th is 01:00 on the 11th.
        Assert.Equal(3, days[0].Rows.Count);
        Assert.Equal(new DateTime(2026, 12, 8, 20, 0, 0, DateTimeKind.Utc), days[0].DayStartUtc);
        Assert.True(days[0].Rows[0].Item.StartsUtc <= days[0].Rows[1].Item.StartsUtc);
    }

    [Fact]
    public void The_page_address_keeps_the_kingdom_the_view_and_the_chips()
    {
        Assert.Equal("/schedule?kingdom=1241&view=week&kinds=kvk%2Cbear", SchedulePageLogic.Url(1241, ScheduleView.Week, "kvk,bear"));
        Assert.Equal("/schedule?view=now", SchedulePageLogic.Url(null, ScheduleView.Now, null));
        Assert.Equal("/schedule/fragment?view=today", SchedulePageLogic.Url(null, ScheduleView.Today, " ", "/schedule/fragment"));
    }

    [Fact]
    public void Closing_soon_is_a_deadline_still_ahead_and_inside_the_window()
    {
        Assert.True(SchedulePageLogic.ClosesWithin(Now.AddMinutes(90), Now, 120));
        Assert.False(SchedulePageLogic.ClosesWithin(Now.AddMinutes(121), Now, 120));
        Assert.False(SchedulePageLogic.ClosesWithin(Now.AddMinutes(-1), Now, 120));
        Assert.False(SchedulePageLogic.ClosesWithin(null, Now, 120));
    }

    [Fact]
    public void The_fetch_rules_apply_in_order_switch_kingdom_age_then_the_daily_cap()
    {
        Assert.Equal(ScheduleFetchOutcome.Disabled, ScheduleFetchService.Decide(false, true, null, 60, 0, 300));
        Assert.Equal(ScheduleFetchOutcome.InvalidKingdom, ScheduleFetchService.Decide(true, false, null, 60, 0, 300));
        Assert.Equal(ScheduleFetchOutcome.TooFresh, ScheduleFetchService.Decide(true, true, 10, 60, 999, 300));
        Assert.Equal(ScheduleFetchOutcome.CapReached, ScheduleFetchService.Decide(true, true, 90, 60, 300, 300));
        Assert.Equal(ScheduleFetchOutcome.CapReached, ScheduleFetchService.Decide(true, true, null, 60, 0, 0));
        Assert.Null(ScheduleFetchService.Decide(true, true, null, 60, 299, 300));
        Assert.Null(ScheduleFetchService.Decide(true, true, 60, 60, 0, 300));
        Assert.Equal(ScheduleFetchOutcome.CapReached, ScheduleFetchService.Decide(true, true, null, 60, 5, 300, 10, 10));
        Assert.Null(ScheduleFetchService.Decide(true, true, null, 60, 5, 300, 9, 10));
    }

    [Fact]
    public void Every_page_setting_has_a_lower_case_dotted_key_a_default_inside_its_own_limits_and_a_label_and_help()
    {
        var defs = SchedulePageSettings.Definitions.ToList();
        Assert.Equal(17, defs.Count);
        foreach (var d in defs)
        {
            Assert.Matches("^[a-z_]+(\\.[a-z_]+)+$", d.Key);
            Assert.False(string.IsNullOrWhiteSpace(d.LabelKey));
            Assert.False(string.IsNullOrWhiteSpace(d.HelpKey));
            if (d.Type == SettingType.Int)
            {
                var value = Convert.ToDouble(d.Default, System.Globalization.CultureInfo.InvariantCulture);
                Assert.InRange(value, d.Min ?? double.MinValue, d.Max ?? double.MaxValue);
            }
        }
    }

    [Fact]
    public void The_chip_list_setting_rejects_unknown_repeated_and_empty_lists()
    {
        var def = SchedulePageSettings.Definitions.Single(d => d.Key == "schedule.page.kind_chips");
        Assert.Null(def.Validate!(new List<string> { "all", "kvk" }));
        Assert.NotNull(def.Validate!(new List<string> { "all", "all" }));
        Assert.NotNull(def.Validate!(new List<string> { "everything" }));
        Assert.NotNull(def.Validate!(new List<string>()));
    }
}

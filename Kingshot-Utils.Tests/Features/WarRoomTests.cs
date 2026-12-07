using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Features.Home;
using Kingshot_Utils.Features.Kvk;
using Kingshot_Utils.Features.Schedule;

namespace Kingshot_Utils.Tests.Features;

public sealed class WarRoomTests
{
    private static readonly DateTime Now = new(2026, 11, 12, 12, 0, 0, DateTimeKind.Utc);

    private static GameCalendarVm Calendar(DateTime? reset = null, params CalendarItem[] items) =>
        new(Now, reset ?? new DateTime(2026, 11, 13, 0, 0, 0, DateTimeKind.Utc), items);

    private static CalendarItem Item(string name, DateTime starts) => new(1, "slug", name, starts, starts.AddHours(1), null, false);

    private static EventItemVm Api(string name, string beginIso) => new(name, null, beginIso, null);

    /// <summary>The builder takes the merged schedule; these tests describe it as a calendar plus the game's own list, as the card shows them.</summary>
    private static WarRoomVm Build(int kid, KvkVm? kvk, GameCalendarVm calendar, IReadOnlyList<EventItemVm> apiEvents, DateTime now)
    {
        var owner = calendar.Items.Select(i => Entry(i.Name, i.StartsUtc, ScheduleKind.OwnerEvent));
        var api = apiEvents.Select(e => Entry(e.Name, DateTime.Parse(e.BeginIso, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal), ScheduleKind.ApiEvent));
        var merged = owner.Concat(api).OrderBy(i => i.StartsUtc).ThenBy(i => i.Title, StringComparer.Ordinal).ToList();
        return WarRoomBuilder.Build(kid, kvk, merged, calendar.NextResetUtc, now);
    }

    private static ScheduleItem Entry(string name, DateTime starts, ScheduleKind kind) =>
        new(name + starts.Ticks, kind, [], name, null, null, starts, null, ScheduleState.Upcoming, ScheduleConfidence.Confirmed, null, null, null, null, false, null, null);

    private static KvkDayVm Day(int day, KvkDayStatus status, KvkDayOutcome outcome = KvkDayOutcome.None, string? begin = null) =>
        new(day, RomanNumeral.Of(day), status, null, null, null, outcome, begin, null);

    private static KvkVm Kvk(params KvkDayVm[] days) =>
        new()
        {
            Kid = 1241,
            OpponentKid = 1300,
            Days = days,
        };

    [Fact]
    public void In_progress_prep_day_sets_KvkPrep_with_day_and_count()
    {
        var kvk = Kvk(
            Day(1, KvkDayStatus.Ended, KvkDayOutcome.Win),
            Day(2, KvkDayStatus.Ended, KvkDayOutcome.Loss),
            Day(3, KvkDayStatus.InProgress),
            Day(4, KvkDayStatus.Soon),
            Day(5, KvkDayStatus.Soon)
        );

        var vm = Build(1241, kvk, Calendar(), [], Now);

        Assert.Equal(WarRoomMode.KvkPrep, vm.Mode);
        Assert.Equal(3, vm.Day);
        Assert.Equal(5, vm.DayCount);
    }

    [Fact]
    public void Without_a_running_day_the_next_event_sets_NextEvent_and_its_name()
    {
        var kvk = Kvk(Day(1, KvkDayStatus.Soon));
        var calendar = Calendar(null, Item("Foo", new DateTime(2026, 11, 13, 10, 0, 0, DateTimeKind.Utc)));

        var vm = Build(1241, kvk, calendar, [], Now);

        Assert.Equal(WarRoomMode.NextEvent, vm.Mode);
        Assert.Equal("Foo", vm.NextName);
        Assert.Null(vm.Day);
    }

    [Fact]
    public void Nothing_scheduled_is_Quiet_and_tiles_two_and_three_have_null_until()
    {
        var vm = Build(1241, null, Calendar(), [], Now);

        Assert.Equal(WarRoomMode.Quiet, vm.Mode);
        Assert.Null(vm.NextName);
        Assert.Equal(3, vm.Tiles.Count);
        Assert.Null(vm.Tiles[1].UntilUtc);
        Assert.Null(vm.Tiles[2].UntilUtc);
    }

    [Fact]
    public void Tile_one_is_always_the_daily_reset_and_flagged()
    {
        var reset = new DateTime(2026, 11, 13, 0, 0, 0, DateTimeKind.Utc);

        var vm = Build(1241, null, Calendar(reset), [], Now);

        var tile = vm.Tiles[0];
        Assert.Equal("HomeKc.Tile.Reset", tile.LabelKey);
        Assert.Equal(reset, tile.UntilUtc);
        Assert.True(tile.IsDailyReset);
        Assert.Null(tile.LabelArg);
        Assert.Null(tile.Name);
    }

    [Fact]
    public void Tile_three_is_the_next_soon_kvk_day_with_numeral()
    {
        var kvk = Kvk(
            Day(1, KvkDayStatus.Ended, KvkDayOutcome.Win, "2026-11-10T00:00:00Z"),
            Day(4, KvkDayStatus.Soon, begin: "2026-11-14T00:00:00Z")
        );

        var vm = Build(1241, kvk, Calendar(), [], Now);

        var tile = vm.Tiles[2];
        Assert.Equal("HomeKc.Tile.KvkDay", tile.LabelKey);
        Assert.Equal("IV", tile.LabelArg);
        Assert.Equal(new DateTime(2026, 11, 14, 0, 0, 0, DateTimeKind.Utc), tile.UntilUtc);
        Assert.False(tile.IsDailyReset);
    }

    [Fact]
    public void Tile_three_never_repeats_tile_two_s_event()
    {
        var at13 = new DateTime(2026, 11, 13, 10, 0, 0, DateTimeKind.Utc);
        var calendar = Calendar(null, Item("Same", at13));
        var apiEvents = new[] { Api("Same", "2026-11-13T10:00:00Z"), Api("Other", "2026-11-13T18:00:00Z") };

        var vm = Build(1241, null, calendar, apiEvents, Now);

        Assert.Equal("Same", vm.Tiles[1].Name);
        Assert.Equal(at13, vm.Tiles[1].UntilUtc);
        Assert.Equal("HomeKc.Tile.Then", vm.Tiles[2].LabelKey);
        Assert.Equal("Other", vm.Tiles[2].Name);
        Assert.Equal(new DateTime(2026, 11, 13, 18, 0, 0, DateTimeKind.Utc), vm.Tiles[2].UntilUtc);
    }

    [Fact]
    public void Lead_leading_when_wins_exceed_losses()
    {
        var kvk = Kvk(
            Day(1, KvkDayStatus.Ended, KvkDayOutcome.Win),
            Day(2, KvkDayStatus.Ended, KvkDayOutcome.Win),
            Day(3, KvkDayStatus.Ended, KvkDayOutcome.Loss)
        );

        var vm = Build(1241, kvk, Calendar(), [], Now);

        Assert.Equal("HomeKc.Sub.Leading", vm.LeadKey);
        Assert.Equal("2,1", string.Join(",", vm.LeadArgs));
    }

    [Fact]
    public void Lead_behind_when_losses_exceed_wins()
    {
        var kvk = Kvk(
            Day(1, KvkDayStatus.Ended, KvkDayOutcome.Win),
            Day(2, KvkDayStatus.Ended, KvkDayOutcome.Loss),
            Day(3, KvkDayStatus.Ended, KvkDayOutcome.Loss)
        );

        var vm = Build(1241, kvk, Calendar(), [], Now);

        Assert.Equal("HomeKc.Sub.Behind", vm.LeadKey);
        Assert.Equal("1,2", string.Join(",", vm.LeadArgs));
    }

    [Fact]
    public void Lead_level_when_wins_equal_losses()
    {
        var kvk = Kvk(Day(1, KvkDayStatus.Ended, KvkDayOutcome.Win), Day(2, KvkDayStatus.Ended, KvkDayOutcome.Loss));

        var vm = Build(1241, kvk, Calendar(), [], Now);

        Assert.Equal("HomeKc.Sub.Level", vm.LeadKey);
        Assert.Equal("1", string.Join(",", vm.LeadArgs));
    }

    [Fact]
    public void Lead_is_null_without_ended_days()
    {
        var kvk = Kvk(Day(1, KvkDayStatus.InProgress), Day(2, KvkDayStatus.Soon));

        var vm = Build(1241, kvk, Calendar(), [], Now);

        Assert.Null(vm.LeadKey);
        Assert.Empty(vm.LeadArgs);
    }

    [Fact]
    public void Lead_is_null_when_ended_days_have_no_outcome()
    {
        var kvk = Kvk(Day(1, KvkDayStatus.Ended), Day(2, KvkDayStatus.Soon));

        var vm = Build(1241, kvk, Calendar(), [], Now);

        Assert.Null(vm.LeadKey);
        Assert.Empty(vm.LeadArgs);
    }

    [Fact]
    public void Tile_two_is_the_soonest_event_across_calendar_and_api()
    {
        var calendar = Calendar(null, Item("Later", new DateTime(2026, 11, 13, 10, 0, 0, DateTimeKind.Utc)));
        var apiEvents = new[] { Api("Early", "2026-11-13T08:00:00Z") };

        var vm = Build(1241, null, calendar, apiEvents, Now);

        Assert.Equal("Early", vm.NextName);
        Assert.Equal("Early", vm.Tiles[1].Name);
        Assert.Equal(new DateTime(2026, 11, 13, 8, 0, 0, DateTimeKind.Utc), vm.Tiles[1].UntilUtc);
        Assert.Equal("HomeKc.Tile.Then", vm.Tiles[2].LabelKey);
        Assert.Equal("Later", vm.Tiles[2].Name);
        Assert.Equal(new DateTime(2026, 11, 13, 10, 0, 0, DateTimeKind.Utc), vm.Tiles[2].UntilUtc);
    }

    [Fact]
    public void Matchup_subtitle_names_both_kingdoms()
    {
        var vm = Build(1241, Kvk(Day(1, KvkDayStatus.Soon)), Calendar(), [], Now);

        Assert.Equal("HomeKc.Sub.Matchup", vm.SubKey);
        Assert.Equal("1241,1300", string.Join(",", vm.SubArgs));
    }

    [Fact]
    public void Bye_and_no_kvk_subtitles()
    {
        var bye = new KvkVm { Kid = 1241, Bye = true };

        var byeVm = Build(1241, bye, Calendar(), [], Now);
        var noKvk = Build(1241, null, Calendar(), [], Now);

        Assert.Equal("HomeKc.Sub.Bye", byeVm.SubKey);
        Assert.Equal("1241", string.Join(",", byeVm.SubArgs));
        Assert.Equal("HomeKc.Sub.Kingdom", noKvk.SubKey);
        Assert.Equal("1241", string.Join(",", noKvk.SubArgs));
    }

    [Fact]
    public void Past_events_are_ignored()
    {
        var calendar = Calendar(null, Item("Old", new DateTime(2026, 11, 11, 10, 0, 0, DateTimeKind.Utc)));
        var apiEvents = new[] { Api("Older", "2026-11-10T10:00:00Z") };

        var vm = Build(1241, null, calendar, apiEvents, Now);

        Assert.Equal(WarRoomMode.Quiet, vm.Mode);
        Assert.Null(vm.NextName);
        Assert.Null(vm.Tiles[1].Name);
        Assert.Null(vm.Tiles[1].UntilUtc);
        Assert.Null(vm.Tiles[2].UntilUtc);
    }
}

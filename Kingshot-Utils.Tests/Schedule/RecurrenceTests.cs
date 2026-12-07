using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Features.Schedule;

namespace Kingshot_Utils.Tests.Schedule;

public class RecurrenceTests
{
    private static DateTime Utc(int y, int m, int d, int h = 0, int min = 0) => new(y, m, d, h, min, 0, DateTimeKind.Utc);

    private static Recurrence Daily(string zone, TimeOnly time, DateOnly start) =>
        new(RecurrenceKind.EveryNDays, 1, 0, null, time, zone, start, null);

    [Fact]
    public void The_legacy_adapter_makes_the_same_starts_as_the_old_rule()
    {
        var old = new RepeatRule(2, Utc(2026, 11, 15, 20));
        var now = Utc(2026, 11, 15, 10);
        foreach (var from in new[] { now, Utc(2026, 11, 19, 20), Utc(2026, 11, 19, 20).AddSeconds(1), Utc(2026, 12, 31, 3), Utc(2026, 11, 1) })
            Assert.Equal(old.Occurrences(from, from.AddDays(40)).ToList(), old.ToRecurrence().Occurrences(from, from.AddDays(40)).ToList());
    }

    [Fact]
    public void Every_n_days_counts_from_the_start_date_in_the_zone()
    {
        var r = new Recurrence(RecurrenceKind.EveryNDays, 3, 0, null, new TimeOnly(20, 0), "Asia/Riyadh", new DateOnly(2026, 12, 1), null);
        Assert.Equal([Utc(2026, 12, 1, 17), Utc(2026, 12, 4, 17), Utc(2026, 12, 7, 17)], r.Occurrences(Utc(2026, 11, 20), Utc(2026, 12, 8)).ToList());
    }

    [Fact]
    public void Weekly_on_saturday_at_eight_in_riyadh_stays_at_eight_there()
    {
        var r = new Recurrence(RecurrenceKind.Weekly, 1, Recurrence.Bit(DayOfWeek.Saturday), null, new TimeOnly(20, 0), "Asia/Riyadh", new DateOnly(2026, 12, 1), null);
        Assert.Equal([Utc(2026, 12, 5, 17), Utc(2026, 12, 12, 17), Utc(2026, 12, 19, 17)], r.Occurrences(Utc(2026, 12, 1), Utc(2026, 12, 20)).ToList());
        Assert.Equal([DayOfWeek.Saturday], r.Weekdays.ToList());
    }

    [Fact]
    public void Weekly_every_second_week_counts_weeks_from_the_week_of_the_start_date()
    {
        // 2026-12-02 is a Wednesday; weeks start on Monday, so the first week is 12-01..12-07.
        var mask = (byte)(Recurrence.Bit(DayOfWeek.Monday) | Recurrence.Bit(DayOfWeek.Thursday));
        var r = new Recurrence(RecurrenceKind.Weekly, 2, mask, null, new TimeOnly(9, 30), "UTC", new DateOnly(2026, 12, 2), null);
        Assert.Equal(
            [Utc(2026, 12, 3, 9, 30), Utc(2026, 12, 14, 9, 30), Utc(2026, 12, 17, 9, 30), Utc(2026, 12, 28, 9, 30)],
            r.Occurrences(Utc(2026, 12, 1), Utc(2026, 12, 31)).ToList()
        );
    }

    [Fact]
    public void A_weekly_rule_with_no_weekday_makes_nothing()
    {
        var r = new Recurrence(RecurrenceKind.Weekly, 1, 0, null, new TimeOnly(9, 0), "UTC", new DateOnly(2026, 12, 1), null);
        Assert.Empty(r.Occurrences(Utc(2026, 12, 1), Utc(2027, 3, 1)));
    }

    [Fact]
    public void Monthly_on_a_day_and_on_the_last_day_including_leap_february()
    {
        var onDay = new Recurrence(RecurrenceKind.Monthly, 2, 0, 15, new TimeOnly(12, 0), "UTC", new DateOnly(2026, 12, 1), null);
        Assert.Equal([Utc(2026, 12, 15, 12), Utc(2027, 2, 15, 12), Utc(2027, 4, 15, 12)], onDay.Occurrences(Utc(2026, 12, 1), Utc(2027, 5, 1)).ToList());

        var last = new Recurrence(RecurrenceKind.Monthly, 1, 0, 0, new TimeOnly(23, 0), "UTC", new DateOnly(2027, 1, 1), null);
        Assert.Equal([Utc(2027, 1, 31, 23), Utc(2027, 2, 28, 23), Utc(2027, 3, 31, 23)], last.Occurrences(Utc(2027, 1, 1), Utc(2027, 4, 1)).ToList());
        Assert.Equal(Utc(2028, 2, 29, 23), last.Occurrences(Utc(2028, 2, 1), Utc(2028, 3, 1)).Single());
    }

    [Fact]
    public void The_start_and_end_dates_bound_the_rule()
    {
        var r = Daily("UTC", new TimeOnly(8, 0), new DateOnly(2026, 12, 3)) with { EndDate = new DateOnly(2026, 12, 5) };
        Assert.Equal([Utc(2026, 12, 3, 8), Utc(2026, 12, 4, 8), Utc(2026, 12, 5, 8)], r.Occurrences(Utc(2026, 11, 1), Utc(2027, 1, 1)).ToList());
    }

    [Fact]
    public void The_window_is_half_open()
    {
        var r = Daily("UTC", new TimeOnly(8, 0), new DateOnly(2026, 12, 1));
        Assert.Equal([Utc(2026, 12, 2, 8)], r.Occurrences(Utc(2026, 12, 2, 8), Utc(2026, 12, 3, 8)).ToList());
        Assert.Empty(r.Occurrences(Utc(2026, 12, 2, 8, 1), Utc(2026, 12, 3, 8)));
    }

    [Theory]
    [InlineData("Europe/London", 2027, 3, 28, 1, 30, 2027, 3, 28, 1, 0)] // 01:30 does not exist: moves to 02:00 BST = 01:00 UTC
    [InlineData("Europe/London", 2027, 10, 31, 1, 30, 2027, 10, 31, 0, 30)] // 01:30 happens twice: the first (BST) = 00:30 UTC
    [InlineData("America/New_York", 2027, 3, 14, 2, 30, 2027, 3, 14, 7, 0)] // 03:00 EDT
    [InlineData("America/New_York", 2027, 11, 7, 1, 30, 2027, 11, 7, 5, 30)] // first 01:30 is EDT
    [InlineData("Asia/Riyadh", 2027, 3, 28, 1, 30, 2027, 3, 27, 22, 30)] // no DST: always +03:00
    public void Daylight_saving_gaps_and_overlaps(string zone, int y, int m, int d, int h, int min, int uy, int um, int ud, int uh, int umin)
    {
        var r = Daily(zone, new TimeOnly(h, min), new DateOnly(y, m, d));
        var start = Utc(y, m, d).AddDays(-1);
        Assert.Equal(Utc(uy, um, ud, uh, umin), r.Occurrences(start, start.AddDays(3)).First(o => o >= Utc(y, m, d).AddDays(-1).AddHours(12)));
    }

    [Fact]
    public void London_keeps_wall_clock_time_across_the_change_and_never_skips_a_day()
    {
        var r = Daily("Europe/London", new TimeOnly(1, 30), new DateOnly(2027, 3, 26));
        var all = r.Occurrences(Utc(2027, 3, 26), Utc(2027, 3, 31)).ToList();
        Assert.Equal(
            [Utc(2027, 3, 26, 1, 30), Utc(2027, 3, 27, 1, 30), Utc(2027, 3, 28, 1, 0), Utc(2027, 3, 29, 0, 30), Utc(2027, 3, 30, 0, 30)],
            all
        );
    }

    [Fact]
    public void Lord_Howe_shifts_by_thirty_minutes()
    {
        // Spring forward 2026-10-04 02:00 -> 02:30 (+10:30 -> +11:00): 02:15 does not exist and moves to 02:30 (+11) = 15:30 UTC the day before.
        var gap = Daily("Australia/Lord_Howe", new TimeOnly(2, 15), new DateOnly(2026, 10, 3));
        Assert.Contains(Utc(2026, 10, 3, 15, 30), gap.Occurrences(Utc(2026, 10, 2), Utc(2026, 10, 6)));

        // Fall back 2027-04-04 02:00 -> 01:30 (+11:00 -> +10:30): 01:45 happens twice; the first is +11:00 = 14:45 UTC the day before.
        var overlap = Daily("Australia/Lord_Howe", new TimeOnly(1, 45), new DateOnly(2027, 4, 3));
        Assert.Contains(Utc(2027, 4, 3, 14, 45), overlap.Occurrences(Utc(2027, 4, 2), Utc(2027, 4, 6)));
    }

    [Fact]
    public void An_unknown_zone_falls_back_to_utc_and_never_throws()
    {
        var r = Daily("Mars/Olympus_Mons", new TimeOnly(8, 0), new DateOnly(2026, 12, 1));
        Assert.Equal([Utc(2026, 12, 2, 8)], r.Occurrences(Utc(2026, 12, 2), Utc(2026, 12, 3)).ToList());
    }

    [Fact]
    public void The_zone_list_has_utc_and_iana_ids_and_validates_them()
    {
        Assert.Contains("UTC", ScheduleZones.Ids);
        Assert.Contains("Asia/Riyadh", ScheduleZones.Ids);
        Assert.True(ScheduleZones.IsKnown("Asia/Riyadh"));
        Assert.True(ScheduleZones.IsKnown("UTC"));
        Assert.False(ScheduleZones.IsKnown("Mars/Olympus_Mons"));
        Assert.False(ScheduleZones.IsKnown("Arab Standard Time"));
        Assert.False(ScheduleZones.IsKnown(""));
    }

    [Fact]
    public void Legacy_shape_is_only_every_n_days_in_utc_without_an_end()
    {
        Assert.True(Recurrence.EveryDaysUtc(2, Utc(2026, 11, 15, 20)).IsLegacyShape);
        Assert.False(Daily("Asia/Riyadh", new TimeOnly(8, 0), new DateOnly(2026, 12, 1)).IsLegacyShape);
        Assert.False((Daily("UTC", new TimeOnly(8, 0), new DateOnly(2026, 12, 1)) with { EndDate = new DateOnly(2027, 1, 1) }).IsLegacyShape);
    }
}

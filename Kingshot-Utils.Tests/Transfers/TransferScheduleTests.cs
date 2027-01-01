using System.Globalization;
using Kingshot_Utils.Features.Transfers;

namespace Kingshot_Utils.Tests.Transfers;

/// <summary>When a group is read, and which answers the job gives the pages. No database.</summary>
public class TransferScheduleTests
{
    private static readonly DateTime Start = At("11-11 00:00");
    private static readonly DateTime End = At("11-15 00:00");
    private static readonly TransferOptions Options = new(true, TransferSettings.GroupsAll, 6, 60, 3, 3, 12);

    private static DateTime At(string text, int year = 2026) =>
        DateTime.SpecifyKind(DateTime.ParseExact($"{year}-{text}", "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture), DateTimeKind.Utc);

    private static TransferGroupRow Group(int number, DateTime? read = null, int first = 1427, int last = 1689) =>
        new(number, first, last, read);

    private static TransferWindow November(params TransferGroupRow[] groups) => new("2026-11", "November", Start, End, false, groups);

    private static TransferWindow Ended(string month, DateTime? read = null)
    {
        var start = DateTime.SpecifyKind(DateTime.ParseExact(month, "yyyy-MM", CultureInfo.InvariantCulture), DateTimeKind.Utc);
        return new TransferWindow(month, month, start, start.AddDays(4), false, [Group(6, read)]);
    }

    [Theory]
    // Live: live_minutes after the read; never read: now.
    [InlineData("11-12 10:00", "11-12 10:30", "11-12 11:00")]
    [InlineData(null, "11-12 10:30", "11-12 10:30")]
    [InlineData("11-12 08:00", "11-12 10:30", "11-12 10:30")]
    // The transfer ends before the live read is old enough: a day after the read.
    [InlineData("11-14 23:30", "11-14 23:45", "11-15 23:30")]
    // Settling: a day after the read, or the final read at the end plus the settle days, whichever is first.
    [InlineData("11-15 01:00", "11-15 02:00", "11-16 01:00")]
    [InlineData("11-17 23:00", "11-17 23:30", "11-18 00:00")]
    // Not started: when it starts.
    [InlineData(null, "11-10 22:00", "11-11 00:00")]
    // Final: only the list of transfers is left.
    [InlineData("11-18 00:00", "11-19 00:00", "11-26 00:00")]
    public void The_next_read_is_the_first_moment_something_is_due(string? read, string now, string next)
    {
        var options = Options with { IndexHours = 168 };
        TransferWindow[] windows = [November(Group(6, read is null ? null : At(read)))];
        var seen = At(now);

        var due = TransferSchedule.NextDue(windows, seen, At(now), options, null);

        Assert.Equal(At(next), due);
        bool SomethingDue(DateTime t) => t - seen >= TimeSpan.FromHours(168) || TransferSchedule.Due(windows, t, options, null).Count > 0;
        Assert.True(SomethingDue(due));
        if (due > At(now))
            Assert.False(SomethingDue(due.AddMinutes(-1)));
    }

    [Fact]
    public void The_list_of_transfers_sets_the_next_read_when_it_comes_first_or_was_never_read()
    {
        var now = At("11-12 10:30");
        TransferWindow[] windows = [November(Group(6, At("11-12 10:00")))];

        Assert.Equal(now, TransferSchedule.NextDue([], null, now, Options, null));
        Assert.Equal(At("11-12 10:45"), TransferSchedule.NextDue(windows, At("11-12 04:45"), now, Options, null));
        Assert.Equal(now, TransferSchedule.NextDue(windows, At("11-12 01:00"), now, Options, null));
        // A group the job does not read does not count.
        Assert.Equal(At("11-12 14:00"), TransferSchedule.NextDue(windows, At("11-12 08:00"), now, Options, new HashSet<int> { 5 }));
    }

    [Theory]
    // Live: once live_minutes have passed.
    [InlineData("11-12 10:00", "11-12 10:59", false)]
    [InlineData("11-12 10:00", "11-12 11:00", true)]
    // Ended, inside the settle days: a day after the last read.
    [InlineData("11-15 01:00", "11-16 00:59", false)]
    [InlineData("11-15 01:00", "11-16 01:00", true)]
    // The settle days are over: the final read at once, and never again.
    [InlineData("11-17 23:00", "11-17 23:59", false)]
    [InlineData("11-17 23:00", "11-18 00:00", true)]
    [InlineData("11-18 00:00", "11-19 00:00", false)]
    [InlineData("11-18 00:00", "12-30 00:00", false)]
    // Never read while it is live or settling.
    [InlineData(null, "11-12 10:00", true)]
    [InlineData(null, "11-16 00:00", true)]
    // Not started.
    [InlineData(null, "11-10 23:59", false)]
    public void A_group_is_due_by_the_rules_of_its_phase(string? read, string now, bool due)
    {
        var window = November(Group(6, read is null ? null : At(read)));

        Assert.Equal(due ? 1 : 0, TransferSchedule.Due([window], At(now), Options, null).Count);
    }

    [Fact]
    public void Only_the_newest_ended_transfers_with_groups_are_read_late()
    {
        TransferWindow[] windows =
        [
            new("2026-12", "no groups", At("12-01 00:00"), At("12-02 00:00"), false, []),
            Ended("2026-11"),
            Ended("2026-09"),
            Ended("2026-07"),
            Ended("2026-05"),
        ];

        var due = TransferSchedule.Due(windows, At("01-01 00:00", 2027), Options, null);

        Assert.Equal(["2026-11", "2026-09", "2026-07"], due.Select(d => d.Month));
        Assert.Empty(TransferSchedule.Due(windows, At("01-01 00:00", 2027), Options with { BackfillMonths = 0 }, null));
    }

    [Fact]
    public void Live_groups_come_first_then_the_newest_month_and_the_lowest_number()
    {
        TransferWindow[] windows =
        [
            Ended("2026-09"),
            November(Group(7, first: 1690, last: 1800), Group(6)),
            new("2026-08", "live", At("08-01 00:00"), At("12-31 00:00"), false, [Group(2)]),
        ];

        var due = TransferSchedule.Due(windows, At("12-01 00:00"), Options, null);

        Assert.Equal([("2026-08", 2), ("2026-11", 6), ("2026-11", 7), ("2026-09", 6)], due.Select(d => (d.Month, d.Group.Group)));
    }

    [Fact]
    public void Only_the_groups_of_the_selected_kingdoms_are_read()
    {
        var window = November(Group(6), Group(7, first: 1690, last: 1800));
        var now = At("11-12 10:00");

        Assert.Equal([7], TransferSchedule.Due([window], now, Options, new HashSet<int> { 1, 1800 }).Select(d => d.Group.Group));
        Assert.Empty(TransferSchedule.Due([window], now, Options, new HashSet<int>()));
    }

    [Theory]
    // The stored flag counts only without both times: it can be hours old.
    [InlineData(true, true, true, "11-15 12:00", "11-16 00:00", false)]
    [InlineData(false, false, true, "11-11 00:00", "11-12 10:00", true)]
    [InlineData(true, false, true, "11-11 00:00", "11-12 10:00", true)]
    [InlineData(true, false, false, "11-11 00:00", "11-12 10:00", false)]
    // A start still ahead wins over the flag.
    [InlineData(true, false, true, "11-09 00:00", "11-10 00:00", false)]
    public void The_live_flag_is_used_only_when_the_window_has_no_times(bool start, bool end, bool live, string read, string now, bool due)
    {
        var window = new TransferWindow("2026-11", null, start ? Start : null, end ? End : null, live, [Group(6, At(read))]);

        Assert.Equal(due ? 1 : 0, TransferSchedule.Due([window], At(now), Options, null).Count);
    }

    [Fact]
    public void A_read_is_final_from_the_end_plus_the_settle_days()
    {
        var window = November();

        Assert.False(TransferSchedule.IsFinal(window, At("11-17 23:59"), 3));
        Assert.True(TransferSchedule.IsFinal(window, At("11-18 00:00"), 3));
        Assert.False(TransferSchedule.IsFinal(window with { EndsUtc = null }, At("12-30 00:00"), 3));
    }

    [Theory]
    // kid, when it was read, now, the selected kingdom (0: all), backfill_months, covered
    [InlineData(1500, null, "11-12 10:00", 0, 3, true)] // live
    [InlineData(1500, null, "11-16 00:00", 0, 3, true)] // inside the settle days
    [InlineData(1500, "11-12 10:00", "12-01 00:00", 0, 0, true)] // read before: its final read still comes
    [InlineData(1500, null, "12-01 00:00", 0, 3, true)] // among the newest ended transfers
    [InlineData(1500, null, "12-01 00:00", 0, 0, false)] // never read and too old
    [InlineData(1500, "11-18 00:00", "12-01 00:00", 1750, 0, true)] // final, whatever transfers.groups says now
    [InlineData(1500, "11-12 10:00", "11-12 10:00", 1750, 3, false)] // a group left out
    [InlineData(1500, null, "11-12 10:00", 1600, 3, true)] // selected through another kingdom of the group
    [InlineData(1500, null, "11-10 00:00", 0, 3, false)] // not started
    [InlineData(1900, null, "11-12 10:00", 0, 3, false)] // no group
    public void A_kingdom_is_covered_when_the_job_has_or_will_read_its_group(
        int kid,
        string? read,
        string now,
        int selected,
        int backfill,
        bool covered
    )
    {
        var window = November(Group(6, read is null ? null : At(read)), Group(7, first: 1690, last: 1800));
        IReadOnlySet<int>? kingdoms = selected == 0 ? null : new HashSet<int> { selected };

        Assert.Equal(
            covered,
            TransferSchedule.Covers([window], "2026-11", kid, At(now), Options with { BackfillMonths = backfill }, kingdoms)
        );
    }

    [Fact]
    public void A_month_that_is_not_listed_or_has_no_end_and_no_flag_is_not_covered()
    {
        var window = November(Group(6, At("11-12 10:00")));

        Assert.False(TransferSchedule.Covers([window], "2026-09", 1500, At("11-12 10:00"), Options, null));
        // No end and the flag gone: the job reads it no more.
        Assert.False(TransferSchedule.Covers([window with { EndsUtc = null }], "2026-11", 1500, At("11-20 00:00"), Options, null));
    }

    [Theory]
    [InlineData(12, "2026-01")]
    [InlineData(1, "2026-12")]
    [InlineData(0, null)]
    public void Months_before_the_kept_ones_are_purged(int keepMonths, string? before) =>
        Assert.Equal(before, TransferSchedule.PurgeBefore(At("01-15 12:00", 2027), keepMonths));
}

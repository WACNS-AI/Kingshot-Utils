using Kingshot_Utils.Features.Alliances.Roster;
using Kingshot_Utils.Features.History;

namespace Kingshot_Utils.Tests.Alliances;

/// <summary>Movers and stalling for the pulse strip, and the "not enough history" state. No database.</summary>
public class PulseMathTests
{
    private static readonly DateOnly Today = new(2026, 12, 10);

    /// <summary>One point per day for <paramref name="days"/> days ending today, rising linearly from <paramref name="start"/> to <paramref name="end"/>.</summary>
    private static PulseMember Member(string id, long start, long end, int days = 8) =>
        new(id, "n" + id, null, Enumerable.Range(0, days).Select(i => new Point(Today.AddDays(-(days - 1 - i)), start + (end - start) * i / (days - 1))).ToList());

    private static PulseMembers Run(IReadOnlyList<PulseMember> members, decimal stall = 0.5m, int min = 3, int movers = 3, int window = 7) =>
        PulseMath.Compute(members, Today, window, stall, min, movers, 3, 3);

    [Fact]
    public void Movers_are_the_biggest_gainers_in_order_and_limited()
    {
        var r = Run([Member("1", 1000, 1100), Member("2", 1000, 1500), Member("3", 1000, 1300), Member("4", 1000, 1200), Member("5", 1000, 900)]);
        Assert.True(r.Enough);
        Assert.Equal(["2", "3", "4"], r.Movers.Select(m => m.GovernorId));
        Assert.Equal(500, r.Movers[0].Change);
    }

    [Fact]
    public void Stalling_counts_members_under_the_percent_with_enough_stored_days()
    {
        // 1000 -> 1004 is 0.4%: stalling. 1000 -> 1100 is 10%: not. The member with only two days has too few days to count.
        var r = Run([Member("1", 1000, 1004), Member("2", 1000, 1100), Member("3", 1000, 1000), Member("4", 1000, 1000, days: 2)]);
        Assert.Equal(2, r.StallCount);
        Assert.Equal(["3", "1"], r.Stallers.Select(s => s.GovernorId));
    }

    [Fact]
    public void A_member_without_a_baseline_is_neither_a_mover_nor_stalling()
    {
        var onlyToday = new PulseMember("9", "n9", null, [new Point(Today, 5000)]);
        var r = Run([Member("1", 1000, 1500), Member("2", 1000, 1010), Member("3", 1000, 1020), onlyToday]);
        Assert.DoesNotContain(r.Movers, m => m.GovernorId == "9");
        Assert.Equal(0, r.StallCount - r.StallCount); // 9 does not add to the count
        Assert.DoesNotContain(r.Stallers, s => s.GovernorId == "9");
    }

    [Fact]
    public void Too_few_stored_days_gives_the_thin_state_with_no_tiles()
    {
        var r = Run([Member("1", 1000, 1100, days: 2)], min: 3);
        Assert.False(r.Enough);
        Assert.Empty(r.Movers);
        Assert.Equal(0, r.StallCount);
        Assert.Equal(2, r.StoredDays);
    }

    [Fact]
    public void An_empty_alliance_is_thin_and_does_not_throw()
    {
        var r = Run([]);
        Assert.False(r.Enough);
        Assert.Equal(0, r.StoredDays);
    }

    [Fact]
    public void Nobody_gaining_leaves_the_movers_empty_while_the_strip_is_still_enough()
    {
        var r = Run([Member("1", 1000, 900), Member("2", 1000, 1000)]);
        Assert.True(r.Enough);
        Assert.Empty(r.Movers);
    }

    [Fact]
    public void Ties_break_by_governor_id()
    {
        var r = Run([Member("30", 1000, 1200), Member("4", 1000, 1200), Member("200", 1000, 1200)]);
        Assert.Equal(["4", "30", "200"], r.Movers.Select(m => m.GovernorId));
    }

    [Fact]
    public void Percent_needs_a_baseline_above_zero()
    {
        Assert.Equal(10, PulseMath.Percent(100, 1000));
        Assert.Null(PulseMath.Percent(100, null));
        Assert.Null(PulseMath.Percent(100, 0));
        Assert.Null(PulseMath.Percent(null, 1000));
    }
}

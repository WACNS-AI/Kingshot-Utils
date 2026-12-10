using Kingshot_Utils.Features.Alliances;
using Kingshot_Utils.Features.Alliances.Roster;

namespace Kingshot_Utils.Tests.Alliances;

/// <summary>The roster tool: query parsing, filters, sorts (including 7-day change and tier), the median and the bars. No database.</summary>
public class RosterToolTests
{
    private static readonly AllianceOptions Opts = AllianceOptions.From(null);

    private static AllianceMemberVm M(
        string id,
        string? name = null,
        long? power = null,
        int? tc = null,
        int? rank = null,
        long? delta = null,
        int? tier = null,
        bool joined = false,
        bool isNew = false,
        bool quiet = false
    ) => new(id, name, power, tc, 0, rank, rank is null ? null : "R" + rank, null, delta, null, tier, joined, isNew, quiet);

    private static RosterQuery Q(params (string Key, string Value)[] pairs)
    {
        var d = pairs.ToDictionary(p => p.Key, p => p.Value);
        return RosterQuery.Parse(k => d.GetValueOrDefault(k), Opts);
    }

    private static string[] Ids(RosterView v) => v.Sorted.Select(m => m.GovernorId).ToArray();

    [Fact]
    public void An_empty_query_is_the_default_order_and_not_filtered()
    {
        var q = Q();
        Assert.False(q.IsFiltered);
        Assert.Equal(RosterSort.Power, q.Sort);
        Assert.True(q.Descending);
        Assert.Equal("", q.Text);
    }

    [Fact]
    public void The_query_reads_every_filter_and_clamps_what_is_out_of_range()
    {
        var q = Q(("q", "  Ali  "), ("r", "5,4,4,9,0,x"), ("tcMin", "30"), ("tcMax", "999"), ("tier", "50"), ("only", "QUIET"), ("sort", "delta7"), ("dir", "asc"));
        Assert.Equal("Ali", q.Text);
        Assert.Equal([4, 5], q.Ranks);
        Assert.Equal(30, q.TcMin);
        Assert.Equal(Opts.TcLevelMax, q.TcMax);
        Assert.Equal(Opts.TierMax, q.Tier);
        Assert.Equal(RosterOnly.Quiet, q.Only);
        Assert.Equal(RosterSort.Delta7, q.Sort);
        Assert.False(q.Descending);
        Assert.Equal(5, q.FilterCount);
    }

    [Fact]
    public void A_swapped_town_centre_range_is_put_right_and_text_is_cut_to_the_setting()
    {
        var q = Q(("tcMin", "30"), ("tcMax", "20"), ("q", new string('a', 500)));
        Assert.Equal(20, q.TcMin);
        Assert.Equal(30, q.TcMax);
        Assert.Equal(Opts.FilterTextMax, q.Text.Length);
    }

    [Fact]
    public void Gating_drops_the_tier_filter_and_tier_sort_and_the_quiet_flag_for_a_visitor_without_them()
    {
        var q = Q(("tier", "10"), ("sort", "tier"), ("only", "quiet")).Gated(tiersAllowed: false, quietAllowed: false);
        Assert.Null(q.Tier);
        Assert.Equal(RosterSort.Power, q.Sort);
        Assert.Equal(RosterOnly.None, q.Only);
        var kept = Q(("only", "joined")).Gated(false, false);
        Assert.Equal(RosterOnly.Joined, kept.Only);
    }

    [Fact]
    public void Name_filter_ignores_case_and_accents()
    {
        var roster = new[] { M("1", "Élodie", 5), M("2", "Bob", 9), M("3", "ELO", 7), M("4", null, 3) };
        Assert.Equal(["3", "1"], Ids(RosterTool.Run(roster, Q(("q", "elo")))));
        Assert.Equal(["1"], Ids(RosterTool.Run(roster, Q(("q", "ÉLODIE")))));
    }

    [Fact]
    public void Rank_town_centre_and_tier_filters_leave_out_members_without_the_value()
    {
        var roster = new[]
        {
            M("1", "A", 5, tc: 25, rank: 5, tier: 11),
            M("2", "B", 9, tc: 30, rank: 4, tier: 9),
            M("3", "C", 7, tc: null, rank: null, tier: null),
        };
        Assert.Equal(["1"], Ids(RosterTool.Run(roster, Q(("r", "5")))));
        Assert.Equal(["2", "1"], Ids(RosterTool.Run(roster, Q(("r", "4,5")))));
        Assert.Equal(["2"], Ids(RosterTool.Run(roster, Q(("tcMin", "26")))));
        Assert.Equal(["1"], Ids(RosterTool.Run(roster, Q(("tcMax", "26")))));
        Assert.Equal(["1"], Ids(RosterTool.Run(roster, Q(("tier", "10")))));
        Assert.Equal(["2", "1"], Ids(RosterTool.Run(roster, Q(("tier", "9")))));
    }

    [Fact]
    public void The_only_flags_pick_quiet_joined_and_new_members()
    {
        var roster = new[] { M("1", "A", 5, quiet: true), M("2", "B", 9, joined: true), M("3", "C", 7, joined: true, isNew: true) };
        Assert.Equal(["1"], Ids(RosterTool.Run(roster, Q(("only", "quiet")))));
        Assert.Equal(["2", "3"], Ids(RosterTool.Run(roster, Q(("only", "joined")))));
        Assert.Equal(["3"], Ids(RosterTool.Run(roster, Q(("only", "new")))));
    }

    [Fact]
    public void Seven_day_change_and_tier_sort_put_members_without_a_value_last_in_both_directions()
    {
        var roster = new[] { M("1", "A", 5, delta: 100, tier: 9), M("2", "B", 9, delta: null, tier: null), M("3", "C", 7, delta: -50, tier: 11) };
        Assert.Equal(["1", "3", "2"], Ids(RosterTool.Run(roster, Q(("sort", "delta7")))));
        Assert.Equal(["3", "1", "2"], Ids(RosterTool.Run(roster, Q(("sort", "delta7"), ("dir", "asc")))));
        Assert.Equal(["3", "1", "2"], Ids(RosterTool.Run(roster, Q(("sort", "tier")))));
        Assert.Equal(["1", "3", "2"], Ids(RosterTool.Run(roster, Q(("sort", "tier"), ("dir", "asc")))));
    }

    [Fact]
    public void Ties_break_by_governor_id_numerically()
    {
        var roster = new[] { M("10", "A", 5), M("9", "B", 5), M("100", "C", 5) };
        Assert.Equal(["9", "10", "100"], Ids(RosterTool.Run(roster, Q())));
    }

    [Fact]
    public void The_median_and_the_top_power_come_from_the_filtered_set_only()
    {
        var roster = new[] { M("1", "A", 100, rank: 5), M("2", "B", 300, rank: 5), M("3", "C", 200, rank: 4), M("4", "D", 1000, rank: 4), M("5", "E", null, rank: 5) };
        var all = RosterTool.Run(roster, Q());
        Assert.Equal(1000, all.TopPower);
        Assert.Equal(250, all.MedianPower); // 100, 200, 300, 1000
        var r5 = RosterTool.Run(roster, Q(("r", "5")));
        Assert.Equal(300, r5.TopPower);
        Assert.Equal(200, r5.MedianPower); // 100, 300
    }

    [Fact]
    public void An_empty_roster_has_no_median_and_a_bar_needs_a_power_and_a_top()
    {
        var empty = RosterTool.Run([], Q());
        Assert.Null(empty.TopPower);
        Assert.Null(empty.MedianPower);
        Assert.Equal(100, RosterTool.BarPercent(500, 500));
        Assert.Equal(50, RosterTool.BarPercent(250, 500));
        Assert.Null(RosterTool.BarPercent(null, 500));
        Assert.Null(RosterTool.BarPercent(10, null));
    }

    [Fact]
    public void Links_carry_the_filters_and_the_sort_spelled_out()
    {
        var q = Q(("q", "a b"), ("r", "4,5"), ("sort", "kills"), ("dir", "asc"));
        Assert.Equal("?q=a%20b&r=4%2C5&sort=kills&dir=asc", q.QueryString(true));
        Assert.Equal("?q=a%20b&r=4%2C5", q.QueryString(false));
        Assert.Equal("?sort=power&dir=desc", Q().QueryString(true));
        Assert.Equal("", Q().QueryString(false));
        Assert.Equal("?page=2&q=a%20b&r=4%2C5", q.QueryString(false, ("page", "2")));
    }

    [Fact]
    public void The_new_sort_keys_round_trip()
    {
        Assert.Equal(RosterSort.Delta7, RosterPaging.ParseSort("delta7"));
        Assert.Equal(RosterSort.Tier, RosterPaging.ParseSort("tier"));
        Assert.Equal("delta7", RosterPaging.SortKey(RosterSort.Delta7));
        Assert.Equal("tier", RosterPaging.SortKey(RosterSort.Tier));
        Assert.True(RosterPaging.DefaultDescending(RosterSort.Delta7));
    }
}

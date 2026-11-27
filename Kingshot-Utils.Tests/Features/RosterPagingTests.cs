using Kingshot_Utils.Features.Alliances;
using Kingshot_Utils.Paging;

namespace Kingshot_Utils.Tests.Features;

public class RosterPagingTests
{
    private static AllianceMemberVm Member(
        string id,
        long? power = null,
        long? kills = null,
        int? tc = null,
        int? rank = null,
        string? name = null
    ) => new(id, name, power, tc, kills, rank, rank is null ? null : $"R{rank}", null);

    private static IReadOnlyList<string> Ids(IEnumerable<AllianceMemberVm> rows) => rows.Select(r => r.GovernorId).ToList();

    private static readonly PageRequest All = new(1, 100);

    [Fact]
    public void Default_sort_is_power_descending_with_nulls_last()
    {
        var roster = new[] { Member("1", power: 5), Member("2"), Member("3", power: 9) };

        var page = RosterPaging.Page(roster, RosterSort.Power, RosterPaging.ParseDescending(null, RosterSort.Power), All);

        Assert.Equal(["3", "1", "2"], Ids(page.Items));
    }

    [Fact]
    public void Ascending_puts_nulls_last_too()
    {
        var roster = new[] { Member("1", power: 5), Member("2"), Member("3", power: 9) };

        var page = RosterPaging.Page(roster, RosterSort.Power, descending: false, All);

        Assert.Equal(["1", "3", "2"], Ids(page.Items));
    }

    [Fact]
    public void Kills_tc_rank_and_name_sorts()
    {
        var kills = new[] { Member("1", kills: 2), Member("2", kills: 7), Member("3") };
        var tc = new[] { Member("1", tc: 30), Member("2", tc: 70), Member("3") };
        var rank = new[] { Member("1", rank: 4), Member("2", rank: 1), Member("3") };
        var name = new[] { Member("1", name: "Mao"), Member("2", name: "alpha"), Member("3") };

        Assert.Equal(
            ["2", "1", "3"],
            Ids(RosterPaging.Page(kills, RosterSort.Kills, RosterPaging.ParseDescending(null, RosterSort.Kills), All).Items)
        );
        Assert.Equal(
            ["2", "1", "3"],
            Ids(RosterPaging.Page(tc, RosterSort.TownCenter, RosterPaging.ParseDescending(null, RosterSort.TownCenter), All).Items)
        );
        Assert.Equal(
            ["2", "1", "3"],
            Ids(RosterPaging.Page(rank, RosterSort.Rank, RosterPaging.ParseDescending(null, RosterSort.Rank), All).Items)
        );
        Assert.Equal(
            ["2", "1", "3"],
            Ids(RosterPaging.Page(name, RosterSort.Name, RosterPaging.ParseDescending(null, RosterSort.Name), All).Items)
        );
    }

    [Fact]
    public void Ties_break_by_governor_id()
    {
        var roster = new[] { Member("10", power: 5), Member("9", power: 5), Member("100", power: 5) };

        Assert.Equal(["9", "10", "100"], Ids(RosterPaging.Page(roster, RosterSort.Power, descending: true, All).Items));
        Assert.Equal(["9", "10", "100"], Ids(RosterPaging.Page(roster, RosterSort.Power, descending: false, All).Items));
    }

    [Fact]
    public void Page_slices_to_size_and_reports_total()
    {
        var roster = Enumerable.Range(1, 100).Select(i => Member(i.ToString(), power: i)).ToList();

        var page = RosterPaging.Page(roster, RosterSort.Power, descending: true, new PageRequest(2, 25));

        Assert.Equal(25, page.Items.Count);
        Assert.Equal(100, page.Total);
        Assert.Equal(4, page.Pages);
    }

    [Fact]
    public void ParseSort_unknown_is_power()
    {
        Assert.Equal(RosterSort.Power, RosterPaging.ParseSort("nonsense"));
        Assert.Equal(RosterSort.Power, RosterPaging.ParseSort(null));
        Assert.Equal(RosterSort.Kills, RosterPaging.ParseSort("kills"));
        Assert.Equal(RosterSort.TownCenter, RosterPaging.ParseSort("tc"));
        Assert.Equal(RosterSort.Rank, RosterPaging.ParseSort("rank"));
        Assert.Equal(RosterSort.Name, RosterPaging.ParseSort("name"));
    }

    [Fact]
    public void ParseDescending_honours_asc_and_desc_and_defaults_by_sort()
    {
        Assert.False(RosterPaging.ParseDescending("asc", RosterSort.Power));
        Assert.True(RosterPaging.ParseDescending("desc", RosterSort.Name));
        Assert.False(RosterPaging.ParseDescending(null, RosterSort.Rank));
        Assert.False(RosterPaging.ParseDescending("bogus", RosterSort.Name));
        Assert.True(RosterPaging.ParseDescending(null, RosterSort.Kills));
    }
}

using Kingshot_Utils.Features.Kingdoms;

namespace Kingshot_Utils.Tests.Features;

/// <summary>The stored kingdoms list: query reading, filters, sort order and the growth basis. Pure logic, no database.</summary>
public class KingdomListFilterTests
{
    private static KingdomStoredRow Row(
        int kid,
        string? name = null,
        long? power = null,
        long? players = null,
        long? age = null,
        long? active30 = null,
        double? growth = null,
        int? rank = null,
        int? paired = null
    ) => new(kid, name, new DateTime(2026, 12, 9), power, players, 10, age, active30, null, rank, growth, paired);

    private static KingdomListFilter Parse(
        string? q = null,
        string? sort = null,
        string? dir = null,
        string? powerMin = null,
        string? powerMax = null,
        string? playersMin = null,
        string? playersMax = null,
        string? ageMin = null,
        string? ageMax = null,
        string? activeMin = null
    ) => KingdomListFilter.Parse(q, sort, dir, powerMin, powerMax, playersMin, playersMax, ageMin, ageMax, activeMin);

    [Fact]
    public void The_default_is_power_highest_first()
    {
        var f = Parse();

        Assert.Equal("power", f.Sort);
        Assert.True(f.Descending);
        Assert.False(f.HasRangeFilters);
    }

    [Fact]
    public void The_rank_sort_defaults_to_best_rank_first_and_an_explicit_direction_wins()
    {
        Assert.False(Parse(sort: "rank").Descending);
        Assert.True(Parse(sort: "rank", dir: "desc").Descending);
        Assert.False(Parse(sort: "players", dir: "asc").Descending);
    }

    [Fact]
    public void An_unknown_sort_key_falls_back_to_power()
    {
        Assert.Equal("power", Parse(sort: "bogus").Sort);
    }

    [Theory]
    [InlineData("1.5B", 1_500_000_000L)]
    [InlineData("800M", 800_000_000L)]
    [InlineData("12k", 12_000L)]
    [InlineData("2T", 2_000_000_000_000L)]
    [InlineData("42", 42L)]
    [InlineData(" 7.25 ", 7L)]
    public void Compact_numbers_read_their_suffix(string text, long expected) => Assert.Equal(expected, KingdomListFilter.ParseCompact(text));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("-5")]
    [InlineData("1.5X")]
    public void Compact_numbers_that_do_not_read_are_not_set(string? text) => Assert.Null(KingdomListFilter.ParseCompact(text));

    [Theory]
    [InlineData("40", 40d)]
    [InlineData("0", 0d)]
    [InlineData("100", 100d)]
    [InlineData("101", null)]
    [InlineData("x", null)]
    public void Active_percent_is_between_0_and_100(string text, double? expected) => Assert.Equal(expected, KingdomListFilter.ParsePercent(text));

    [Fact]
    public void A_number_prefix_searches_kingdom_numbers_and_text_searches_names()
    {
        var rows = new[] { Row(24, "Ember"), Row(240, "Frost"), Row(2400, "Ember Hold"), Row(7, "Northwind") };

        var byNumber = Parse(q: "24").Apply(rows).Select(r => r.Kid).ToList();
        var byName = Parse(q: "ember").Apply(rows).Select(r => r.Kid).ToList();

        Assert.Equal(new[] { 24, 240, 2400 }, byNumber);
        Assert.Equal(new[] { 24, 2400 }, byName);
    }

    [Fact]
    public void Range_filters_keep_only_kingdoms_inside_every_range()
    {
        var rows = new[]
        {
            Row(1, power: 900_000_000, players: 100, age: 300),
            Row(2, power: 1_600_000_000, players: 200, age: 500),
            Row(3, power: 2_500_000_000, players: 50, age: 100),
            Row(4, power: null, players: 150, age: 400),
        };

        var kept = Parse(powerMin: "1.5B", powerMax: "2B").Apply(rows).Select(r => r.Kid);
        var aged = Parse(ageMin: "200", ageMax: "400").Apply(rows).Select(r => r.Kid).Order();

        Assert.Equal(new[] { 2 }, kept);
        Assert.Equal(new[] { 1, 4 }, aged);
    }

    [Fact]
    public void A_missing_value_fails_a_range_that_is_set()
    {
        var rows = new[] { Row(1, players: null), Row(2, players: 10) };

        Assert.Equal(new[] { 2 }, Parse(playersMin: "5").Apply(rows).Select(r => r.Kid));
    }

    [Fact]
    public void Active_minimum_compares_the_active_percent_of_players()
    {
        var rows = new[]
        {
            Row(1, players: 100, active30: 40),
            Row(2, players: 100, active30: 39),
            Row(3, players: 0, active30: 5),
            Row(4, players: null, active30: 5),
        };

        Assert.Equal(new[] { 1 }, Parse(activeMin: "40").Apply(rows).Select(r => r.Kid));
    }

    [Fact]
    public void Sort_puts_missing_values_last_and_breaks_ties_by_kingdom_number()
    {
        var rows = new[] { Row(9, power: 100), Row(3, power: 300), Row(5, power: null), Row(1, power: 300) };

        var order = Parse().Apply(rows).Select(r => r.Kid).ToList();

        Assert.Equal(new[] { 1, 3, 9, 5 }, order);
    }

    [Fact]
    public void Sort_by_rank_ascending_puts_rank_one_first_and_unranked_last()
    {
        var rows = new[] { Row(1, rank: 3), Row(2, rank: 1), Row(3, rank: null), Row(4, rank: 2) };

        var order = Parse(sort: "rank").Apply(rows).Select(r => r.Kid).ToList();

        Assert.Equal(new[] { 2, 4, 1, 3 }, order);
    }

    [Fact]
    public void Sort_by_growth_uses_the_growth_value_and_active_uses_the_percent()
    {
        var rows = new[]
        {
            Row(1, players: 100, active30: 10, growth: 2.5),
            Row(2, players: 100, active30: 90, growth: -1),
            Row(3, players: 100, active30: 50, growth: 9),
        };

        Assert.Equal(new[] { 3, 1, 2 }, Parse(sort: "growth").Apply(rows).Select(r => r.Kid));
        Assert.Equal(new[] { 2, 3, 1 }, Parse(sort: "active").Apply(rows).Select(r => r.Kid));
        Assert.Equal(new[] { 2, 1, 3 }, Parse(sort: "growth", dir: "asc").Apply(rows).Select(r => r.Kid));
    }

    [Fact]
    public void Growth_from_snapshots_compares_with_the_base_copy()
    {
        var latest = new KingdomListStore.LatestRow { Kid = 1, Power = 1100, PowerGain7d = 999 };

        var g = KingdomListStore.GrowthOf(latest, 1000, "snapshots");

        Assert.Equal(10d, g!.Value, 10);
    }

    [Fact]
    public void Growth_from_the_api_uses_its_own_seven_day_gain()
    {
        var latest = new KingdomListStore.LatestRow { Kid = 1, Power = 1100, PowerGain7d = 100 };

        Assert.Equal(10d, KingdomListStore.GrowthOf(latest, 5000, "api")!.Value, 10);
    }

    [Fact]
    public void The_other_basis_is_the_fallback_when_the_chosen_one_has_no_figure()
    {
        var latest = new KingdomListStore.LatestRow { Kid = 1, Power = 1100, PowerGain7d = 100 };

        Assert.Equal(10d, KingdomListStore.GrowthOf(latest, null, "snapshots")!.Value, 10);
    }

    [Fact]
    public void The_api_basis_falls_back_to_the_snapshot_baseline_when_the_api_has_no_gain()
    {
        var latest = new KingdomListStore.LatestRow { Kid = 1, Power = 1100, PowerGain7d = null };

        Assert.Equal(10d, KingdomListStore.GrowthOf(latest, 1000, "api")!.Value, 10);
    }

    [Fact]
    public void Stored_row_active_percent_is_null_without_players()
    {
        Assert.Null(Row(1, players: 0, active30: 5).ActivePct);
        Assert.Equal(50d, Row(1, players: 200, active30: 100).ActivePct);
    }
}

using Kingshot_Utils.Features.Alliances;
using Kingshot_Utils.Features.Alliances.Roster;

namespace Kingshot_Utils.Tests.Alliances;

/// <summary>The roster CSV: the columns, the order given, formula-injection guards, quoting and the file name. No database.</summary>
public class RosterCsvTests
{
    private static AllianceMemberVm M(string id, string? name, long? power = null, int? tier = null, long? delta = null) =>
        new(id, name, power, 25, 7, 4, "R4", null, delta, null, tier);

    [Fact]
    public void The_header_and_rows_hold_the_spec_columns_in_the_order_given()
    {
        var csv = RosterCsv.Build([M("200", "Bee", 20, 9, -5), M("100", "Ann", 10, 11, 7)], includeTier: true).TrimStart('\uFEFF');
        var lines = csv.TrimEnd().Split("\r\n");
        Assert.Equal("governor_id,name,rank,power,kills,tc_level,best_troop_tier,power_change_7d", lines[0]);
        Assert.Equal("200,Bee,R4,20,7,25,9,-5", lines[1]);
        Assert.Equal("100,Ann,R4,10,7,25,11,7", lines[2]);
    }

    [Fact]
    public void Without_the_tier_permission_the_column_is_not_there_at_all()
    {
        var lines = RosterCsv.Build([M("1", "A", 10, 11, 2)], includeTier: false).TrimStart('\uFEFF').TrimEnd().Split("\r\n");
        Assert.Equal("governor_id,name,rank,power,kills,tc_level,power_change_7d", lines[0]);
        Assert.Equal("1,A,R4,10,7,25,2", lines[1]);
    }

    [Fact]
    public void Missing_values_are_empty_cells_not_zero()
    {
        var line = RosterCsv.Build([M("1", "A")], includeTier: true).TrimStart('\uFEFF').TrimEnd().Split("\r\n")[1];
        Assert.Equal("1,A,R4,,7,25,,", line);
    }

    [Theory]
    [InlineData("=SUM(A1)", "'=SUM(A1)")]
    [InlineData("+1", "'+1")]
    [InlineData("-cmd", "'-cmd")]
    [InlineData("@x", "'@x")]
    [InlineData("plain", "plain")]
    [InlineData("a,b", "\"a,b\"")]
    [InlineData("say \"hi\"", "\"say \"\"hi\"\"\"")]
    [InlineData("two\nlines", "\"two\nlines\"")]
    [InlineData("=a,b", "\"'=a,b\"")]
    public void Text_cells_are_guarded_against_formulas_and_quoted(string input, string expected)
    {
        Assert.Equal(expected, RosterCsv.Cell(input));
    }

    [Fact]
    public void The_file_starts_with_a_byte_order_mark_for_spreadsheets_and_the_name_is_safe()
    {
        Assert.StartsWith("\uFEFF", RosterCsv.Build([], true));
        Assert.Equal("alliance-1241-N_M-roster.csv", RosterCsv.FileName(1241, "N:M"));
        Assert.DoesNotContain("\"", RosterCsv.FileName(1, "a\"b\r\nc"));
    }
}

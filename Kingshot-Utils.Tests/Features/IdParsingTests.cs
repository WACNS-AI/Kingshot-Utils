using Kingshot_Utils.Features.Input;

namespace Kingshot_Utils.Tests.Features;

public class IdParsingTests
{
    [Theory]
    [InlineData(" 12 345 678 ", "12345678")]
    [InlineData("١٢٣٤٥٦٧٨", "12345678")]
    [InlineData("۱۲۳۴۵۶۷۸", "12345678")]
    [InlineData("12345", "12345")]
    [InlineData("123456789012", "123456789012")]
    [InlineData("\t183828662\n", "183828662")]
    public void Governor_id_is_normalized(string input, string expected)
    {
        Assert.True(IdParsing.TryParseGovernorId(input, out var id));
        Assert.Equal(expected, id);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("#123")]
    [InlineData("12a45678")]
    [InlineData("1234")]
    [InlineData("1234567890123")]
    [InlineData("-12345678")]
    [InlineData("12345678.0")]
    [InlineData("١٢٣٤")]
    [InlineData(null)]
    public void Invalid_governor_ids_rejected(string? input)
    {
        Assert.False(IdParsing.TryParseGovernorId(input, out var id));
        Assert.Equal(string.Empty, id);
    }

    [Theory]
    [InlineData("1241", 1241)]
    [InlineData(" ١٢٤١ ", 1241)]
    [InlineData("۹۹", 99)]
    [InlineData("999999", 999999)]
    public void Kingdom_id_is_normalized(string input, int expected)
    {
        Assert.True(IdParsing.TryParseKingdomId(input, out var kid));
        Assert.Equal(expected, kid);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("000")]
    [InlineData("1234567")]
    [InlineData("12a")]
    [InlineData("#12")]
    [InlineData("")]
    [InlineData(null)]
    public void Invalid_kingdom_ids_rejected(string? input)
    {
        Assert.False(IdParsing.TryParseKingdomId(input, out var kid));
        Assert.Equal(0, kid);
    }

    [Theory]
    [InlineData(" ULU ", "ULU")]
    [InlineData("TuR", "TuR")]
    [InlineData("A", "A")]
    [InlineData("ABCDEFGHIJ", "ABCDEFGHIJ")]
    [InlineData("ع ب", "ع ب")]
    public void Alliance_tag_is_trimmed_and_keeps_case(string input, string expected)
    {
        Assert.True(IdParsing.TryParseAllianceTag(input, out var tag));
        Assert.Equal(expected, tag);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("ABCDEFGHIJK")]
    [InlineData(null)]
    public void Invalid_alliance_tags_rejected(string? input)
    {
        Assert.False(IdParsing.TryParseAllianceTag(input, out var tag));
        Assert.Equal(string.Empty, tag);
    }

    [Fact]
    public void Id_list_splits_on_commas_whitespace_and_newlines_and_drops_invalid()
    {
        var ids = IdParsing.ParseGovernorIdList("134423818, 182042648\n177028650\r\n#nope 1234\t١٢٣٤٥٦٧٨,,");

        Assert.Equal(["134423818", "182042648", "177028650", "12345678"], ids);
    }

    [Fact]
    public void Id_list_dedupes_and_caps_at_50()
    {
        var distinct = Enumerable.Range(0, 60).Select(i => (10_000_000 + i).ToString()).ToList();
        var input = string.Join(",", distinct.Take(3)) + "," + string.Join(" ", distinct);

        var ids = IdParsing.ParseGovernorIdList(input);

        Assert.Equal(50, ids.Count);
        Assert.Equal(distinct.Take(50), ids);
        Assert.Equal(ids.Count, ids.Distinct().Count());
    }

    [Fact]
    public void Id_list_respects_a_smaller_max_and_handles_null()
    {
        Assert.Equal(["12345", "23456"], IdParsing.ParseGovernorIdList("12345 23456 34567", max: 2));
        Assert.Empty(IdParsing.ParseGovernorIdList(null));
        Assert.Empty(IdParsing.ParseGovernorIdList("  \n "));
    }
}

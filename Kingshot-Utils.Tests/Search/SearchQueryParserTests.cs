using Kingshot_Utils.Features.Search;

namespace Kingshot_Utils.Tests.Search;

/// <summary>S3-c: the query parsing rules of S3 §5.4 (pure, no database).</summary>
public class SearchQueryParserTests
{
    [Theory]
    [InlineData("183828662")]
    [InlineData("  183 828 662 ")]
    [InlineData("١٨٣٨٢٨٦٦٢")] // Arabic-Indic digits
    public void A_governor_id_is_tried_first(string q)
    {
        var parsed = SearchQueryParser.Parse(q);
        Assert.Equal(QueryShape.GovernorId, parsed.Shape);
        Assert.Equal("183828662", parsed.GovernorId);
    }

    [Theory]
    [InlineData("240 NAM", 240, "NAM")]
    [InlineData("K240/NAM", 240, "NAM")]
    [InlineData("k240 NAM", 240, "NAM")]
    [InlineData("240 [NAM]", 240, "NAM")]
    [InlineData("240/[NAM]", 240, "NAM")]
    [InlineData("NAM 240", 240, "NAM")]
    [InlineData("[NAM] K240", 240, "NAM")]
    [InlineData("NAM/240", 240, "NAM")]
    [InlineData("٢٤٠ NAM", 240, "NAM")]
    public void An_alliance_by_its_exact_form(string q, int kid, string tag)
    {
        var parsed = SearchQueryParser.Parse(q);
        Assert.Equal(QueryShape.AllianceExact, parsed.Shape);
        Assert.Equal(kid, parsed.Kid);
        Assert.Equal(tag, parsed.Tag);
    }

    [Theory]
    [InlineData("240", 240)]
    [InlineData("9", 9)]
    [InlineData("k240", 240)]
    [InlineData("K9", 9)]
    [InlineData("#240", 240)]
    [InlineData("12345", 12345)]
    public void A_kingdom_number_has_one_to_five_digits_and_beats_the_minimum_length(string q, int kid)
    {
        var parsed = SearchQueryParser.Parse(q);
        // Five digits are also the shortest governor id; the id rule is tried first.
        Assert.Equal(q == "12345" ? QueryShape.GovernorId : QueryShape.KingdomNumber, parsed.Shape);
        if (parsed.Shape == QueryShape.KingdomNumber)
            Assert.Equal(kid, parsed.Kid);
    }

    [Theory]
    [InlineData("ungfu")]
    [InlineData("Man Of")]
    [InlineData("k")]
    [InlineData("0")]
    [InlineData("k0")]
    [InlineData("99999999999999")] // too long for an id, not a kingdom
    [InlineData("a/b/c")]
    public void Anything_else_is_text(string q) => Assert.Equal(QueryShape.Text, SearchQueryParser.Parse(q).Shape);

    [Fact]
    public void Nothing_is_empty()
    {
        Assert.Equal(QueryShape.Empty, SearchQueryParser.Parse(null).Shape);
        Assert.Equal(QueryShape.Empty, SearchQueryParser.Parse("   ").Shape);
        Assert.Equal(QueryShape.Empty, SearchQueryParser.Parse("\u0001\u0002").Shape);
    }

    [Fact]
    public void Text_is_capped_at_100_characters_and_control_characters_are_dropped()
    {
        Assert.Equal(100, SearchQueryParser.Clean(new string('a', 300)).Length);
        Assert.Equal("ab", SearchQueryParser.Clean("a\u0000b\n"));
    }

    [Theory]
    [InlineData("50M", 50_000_000L)]
    [InlineData("1.2b", 1_200_000_000L)]
    [InlineData("750k", 750_000L)]
    [InlineData("1,500,000", 1_500_000L)]
    [InlineData("٥٠م", null)] // an Arabic suffix is not a unit
    [InlineData("١٢٣", 123L)]
    [InlineData("-5", null)]
    [InlineData("abc", null)]
    [InlineData("", null)]
    public void A_power_amount_takes_k_m_b_suffixes_and_arabic_digits(string input, long? expected) => Assert.Equal(expected, SearchQueryParser.ParseAmount(input));
}

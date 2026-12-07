using System.Globalization;
using Kingshot_Utils.Localization;

namespace Kingshot_Utils.Tests.Localization;

public class PluralTests
{
    [Theory]
    [InlineData("en", 1, "One")]
    [InlineData("en", 2, "Other")]
    [InlineData("en", 0, "Other")]
    [InlineData("ar", 1, "One")]
    [InlineData("ar", 2, "Two")]
    [InlineData("ar", 3, "Few")]
    [InlineData("ar", 10, "Few")]
    [InlineData("ar", 11, "Many")]
    [InlineData("ar", 99, "Many")]
    [InlineData("ar", 100, "Other")]
    [InlineData("ar", 0, "Other")]
    [InlineData("ar-SA", 5, "Few")]
    [InlineData("fr", 5, "Other")]
    [InlineData("fr", 1, "One")]
    public void Category_follows_the_language_rule_table_and_defaults_to_one_and_other(string culture, int n, string expected) =>
        Assert.Equal(expected, Plural.Category(n, CultureInfo.GetCultureInfo(culture)));
}

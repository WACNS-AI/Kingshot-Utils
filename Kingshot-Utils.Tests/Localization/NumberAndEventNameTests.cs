using System.Globalization;
using System.Text.Json;
using Kingshot_Utils.Localization;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Kingshot_Utils.Tests.Localization;

[Collection(NumberStylesCollection.Name)]
public class NumberAndEventNameTests
{
    public NumberAndEventNameTests() => NumberStylesCollection.RestoreDefault();

    private static T InCulture<T>(string name, Func<T> act)
    {
        var (culture, ui) = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
        var c = SiteCultures.TryParse(name)!;
        CultureInfo.CurrentCulture = c;
        CultureInfo.CurrentUICulture = c;
        try
        {
            return act();
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
            CultureInfo.CurrentUICulture = ui;
        }
    }

    private static string Scale(string key, string number) => number + " " + key;

    [Theory]
    [InlineData("ar")]
    [InlineData("en")]
    public void Exact_numbers_group_with_commas_and_latin_digits(string culture)
    {
        Assert.Equal("2,245", InCulture(culture, () => NumberHtmlExtensions.Exact(2245)));
        Assert.Equal("1,032,701,402", InCulture(culture, () => NumberHtmlExtensions.Exact(1_032_701_402)));
        Assert.Equal("-12,500", InCulture(culture, () => NumberHtmlExtensions.Exact(-12_500)));
    }

    [Theory]
    [InlineData("ar")]
    [InlineData("en")]
    public void Compact_numbers_use_a_point_for_decimals(string culture)
    {
        Assert.Equal("4.47 Num.Billion", InCulture(culture, () => NumberHtmlExtensions.CompactText(4_470_000_000, Scale)));
        Assert.Equal("94.8 Num.Million", InCulture(culture, () => NumberHtmlExtensions.CompactText(94_800_000, Scale)));
        Assert.Null(InCulture(culture, () => NumberHtmlExtensions.CompactText(9_999, Scale)));
    }

    [Fact]
    public void Arabic_display_format_keeps_decimal_and_group_separators_apart()
    {
        var f = InCulture("ar", NumberHtmlExtensions.DisplayFormat);

        Assert.Equal(".", f.NumberDecimalSeparator);
        Assert.Equal(",", f.NumberGroupSeparator);
        Assert.Equal("12.5", InCulture("ar", () => 12.5.ToString("0.#", NumberHtmlExtensions.DisplayFormat())));
    }

    [Theory]
    [InlineData("Champion's Way", "champions-way")]
    [InlineData("Swordland Summit League", "swordland-summit-league")]
    [InlineData("  Call of the Sovereign ", "call-of-the-sovereign")]
    [InlineData("Bear Hunt (Trap 2)", "bear-hunt-trap-2")]
    public void Slugs_are_stable(string name, string slug) => Assert.Equal(slug, EventNames.Slug(name));

    private static IStringLocalizer Resources() =>
        new ResourceManagerStringLocalizerFactory(
            Options.Create(new LocalizationOptions { ResourcesPath = "Resources" }),
            NullLoggerFactory.Instance
        ).Create(typeof(SharedResource));

    private static IEnumerable<string> FixtureNames()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "events.json")));
        foreach (var c in doc.RootElement.GetProperty("categories").EnumerateArray())
        {
            yield return c.GetProperty("name").GetString()!;
            foreach (var e in c.GetProperty("events").EnumerateArray())
            {
                yield return e.GetProperty("name").GetString()!;
            }
        }
    }

    [Fact]
    public void Every_known_event_name_has_an_arabic_name_and_keeps_its_english_one()
    {
        var l = Resources();
        foreach (var name in FixtureNames().Distinct())
        {
            Assert.Equal(name, InCulture("en", () => EventNames.Display(l, name)));
            var ar = InCulture("ar", () => EventNames.Display(l, name));
            Assert.NotEqual(name, ar);
            Assert.Matches("\\p{IsArabic}", ar);
        }
    }

    [Fact]
    public void Unknown_event_names_fall_back_to_the_api_name()
    {
        var l = Resources();

        Assert.Equal("Bear Hunt", InCulture("ar", () => EventNames.Display(l, "Bear Hunt")));
        Assert.Equal("", EventNames.Display(l, null));
    }
}

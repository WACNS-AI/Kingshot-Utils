using System.Text.RegularExpressions;

namespace Kingshot_Utils.Tests.V2;

/// <summary>The v2 KvK pages: the page stylesheet keeps the score sides and the bars left-to-right in both languages.</summary>
public class KvkPageTests
{
    private static string PageCss =>
        File.ReadAllText(Path.Combine(Features.SiteCssTests.RepoRoot(), "Kingshot-Utils", "wwwroot", "css", "v2", "app", "60-kvk.css")).Replace("\r\n", "\n");

    [Theory]
    [InlineData(".k-kvk-sides")]
    [InlineData(".k-kvk-split")]
    [InlineData(".k-h2h__names")]
    [InlineData(".k-h2h__row")]
    public void Sides_and_bars_are_a_left_to_right_island(string selector)
    {
        // Home sits at the start of every bar, and the scores keep their order, in Arabic too.
        var rule = Regex.Match(PageCss, Regex.Escape(selector) + @" \{([^}]*)\}").Groups[1].Value;
        Assert.Contains("direction: ltr;", rule);
    }
}

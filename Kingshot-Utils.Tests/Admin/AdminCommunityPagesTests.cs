using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using Kingshot_Utils.Tests.Infrastructure;

namespace Kingshot_Utils.Tests.Admin;

/// <summary>
/// What the community and gift-code admin pages keep when they move onto the components: every destructive action asks first
/// (the real action sits inside an open-on-demand confirm), every list is a kc-table whose cells name their column, the page
/// has one h1, and the Arabic page shows no resource key.
/// </summary>
public class AdminCommunityPagesTests(SeededSiteFixture fixture) : IClassFixture<SeededSiteFixture>
{
    private SeededSite Site => fixture.Site;

    private static string Id(long id) => id.ToString(CultureInfo.InvariantCulture);

    /// <summary>True when the form that posts to <paramref name="action"/> sits inside a <c>details.kc-confirm</c>.</summary>
    private static bool AsksFirst(string html, string action)
    {
        var form = html.IndexOf($"action=\"{action}\"", StringComparison.Ordinal);
        Assert.True(form > 0, $"No form posts to {action}.");
        var details = html.LastIndexOf("<details", form, StringComparison.Ordinal);
        if (details < 0)
            return false;
        var tag = html[details..html.IndexOf('>', details)];
        return tag.Contains("kc-confirm", StringComparison.Ordinal)
            && !html[details..form].Contains("</details>", StringComparison.Ordinal);
    }

    private async Task<string> PageAsync(string url, string culture = "en")
    {
        var owner = await Site.OwnerAsync();
        if (culture == "ar")
            owner.SetCookie(".AspNetCore.Culture", "c%3Dar%7Cuic%3Dar");
        var res = await owner.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return await res.Content.ReadAsStringAsync();
    }

    [Fact]
    public async Task Removals_and_endings_on_the_event_pages_ask_first()
    {
        var eventUrl = $"/admin/events/{Site.EventId}";
        var html = await PageAsync(eventUrl);
        Assert.True(AsksFirst(html, $"{eventUrl}/state/cancel"));
        Assert.True(AsksFirst(html, $"{eventUrl}/signups/{Site.SignupId}/remove"));
        // Closing and reopening are reversible: they stay one press.
        Assert.False(AsksFirst(html, $"{eventUrl}/state/close"));

        var types = await PageAsync("/admin/event-types");
        Assert.True(AsksFirst(types, "/admin/event-types/1/remove"));
    }

    [Fact]
    public async Task Removals_on_the_hunt_pages_ask_first()
    {
        var url = $"/admin/bear-hunt/{Site.HuntId}";
        var html = await PageAsync(url);
        Assert.True(AsksFirst(html, url + "/delete"));
        var entry = Regex.Match(html, Regex.Escape(url) + @"/entries/(\d+)/remove").Groups[1].Value;
        Assert.NotEmpty(entry);
        Assert.True(AsksFirst(html, $"{url}/entries/{entry}/remove"));
    }

    [Fact]
    public async Task Ending_a_code_and_removing_a_source_ask_first()
    {
        var html = await PageAsync("/admin/gift-codes");
        Assert.True(AsksFirst(html, $"/admin/gift-codes/codes/{Site.GiftCodeId}/end"));
        var source = Regex.Match(html, @"/admin/gift-codes/sources/(\d+)/remove").Groups[1].Value;
        Assert.NotEmpty(source);
        Assert.True(AsksFirst(html, $"/admin/gift-codes/sources/{source}/remove"));
    }

    [Theory]
    [InlineData("en")]
    [InlineData("ar")]
    public async Task Every_page_has_one_h1_and_tables_that_name_their_columns(string culture)
    {
        string[] pages =
        [
            "/admin/events",
            $"/admin/events/{Site.EventId}",
            $"/admin/events/{Site.EventId}/signups/{Site.SignupId}",
            "/admin/event-types",
            "/admin/event-types/new",
            "/admin/event-types/1",
            "/admin/bear-hunt",
            $"/admin/bear-hunt/{Site.HuntId}",
            $"/admin/bear-hunt/{Site.HuntId}/import",
            "/admin/gift-codes",
            "/admin/gift-redeem",
            $"/admin/gift-redeem/code/{Site.GiftCodeId}/claims?status=success",
        ];
        foreach (var page in pages)
        {
            var html = await PageAsync(page, culture);
            Assert.True(Regex.Matches(html, "<h1[ >]").Count == 1, $"{page} should have one h1.");
            // A resource that is missing shows its key in the text.
            Assert.DoesNotMatch(@">\s*(Admin|Signups|Lineup|BearHunt|GiftCodes)\.[A-Za-z]+(\.[A-Za-z]+)*\s*<", html);
            Assert.DoesNotContain("table-responsive", html);
            Assert.DoesNotContain("data-table log-table", html);
            // Every table body cell names its column for the phone cards, or is the row's actions.
            foreach (Match table in Regex.Matches(html, "<table class=\"kc-table\"[^>]*>.*?</table>", RegexOptions.Singleline))
            {
                var body = Regex.Match(table.Value, "<tbody>.*?</tbody>", RegexOptions.Singleline).Value;
                foreach (Match cell in Regex.Matches(body, "<(td|th)\\b([^>]*)>(.*?)</\\1>", RegexOptions.Singleline))
                {
                    var attrs = cell.Groups[2].Value;
                    var hasForm =
                        cell.Groups[3].Value.Contains("<form", StringComparison.Ordinal)
                        || cell.Groups[3].Value.Contains("kc-confirm", StringComparison.Ordinal)
                        || cell.Groups[3].Value.Contains("kc-row-actions", StringComparison.Ordinal)
                        || cell.Groups[3].Value.Contains("class=\"kc-check", StringComparison.Ordinal);
                    Assert.True(
                        attrs.Contains("data-label", StringComparison.Ordinal) || hasForm,
                        $"{page}: a cell has no data-label: {cell.Value[..Math.Min(cell.Value.Length, 120)]}"
                    );
                }
            }
        }
    }
}

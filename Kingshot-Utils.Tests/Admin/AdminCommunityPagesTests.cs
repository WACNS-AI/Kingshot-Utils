using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using Kingshot_Utils.Tests.Infrastructure;

namespace Kingshot_Utils.Tests.Admin;

/// <summary>
/// What the community and gift-code admin pages keep when they move onto the components: every destructive action asks first
/// (the real action sits inside an open-on-demand confirm), every list is a k-table whose cells name their column, the page
/// has one h1, and the Arabic page shows no resource key.
/// </summary>
public class AdminCommunityPagesTests(SeededSiteFixture fixture) : IClassFixture<SeededSiteFixture>
{
    private SeededSite Site => fixture.Site;

    private static string Id(long id) => id.ToString(CultureInfo.InvariantCulture);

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
        Assert.True(RenderedForm.One(html, $"{eventUrl}/state/cancel").InsideConfirm);
        Assert.True(RenderedForm.One(html, $"{eventUrl}/signups/{Site.SignupId}/remove").InsideConfirm);
        // Closing and reopening are reversible: they stay one press.
        Assert.False(RenderedForm.One(html, $"{eventUrl}/state/close").InsideConfirm);

        var types = await PageAsync("/admin/event-types");
        Assert.True(RenderedForm.One(types, "/admin/event-types/1/remove").InsideConfirm);
    }

    [Fact]
    public async Task Removals_on_the_hunt_pages_ask_first()
    {
        var url = $"/admin/bear-hunt/{Site.HuntId}";
        var html = await PageAsync(url);
        Assert.True(RenderedForm.One(html, url + "/delete").InsideConfirm);
        var entry = Regex.Match(html, Regex.Escape(url) + @"/entries/(\d+)/remove").Groups[1].Value;
        Assert.NotEmpty(entry);
        Assert.True(RenderedForm.One(html, $"{url}/entries/{entry}/remove").InsideConfirm);
    }

    [Fact]
    public async Task Hunt_source_radios_are_a_named_group_and_the_expected_label_is_screen_reader_only()
    {
        var index = await PageAsync("/admin/bear-hunt");
        var group = Regex.Match(
            index,
            "<fieldset class=\"k-bh-choices\">\\s*<legend>.+?</legend>.*?role=\"radiogroup\".*?</fieldset>",
            RegexOptions.Singleline
        );
        Assert.True(group.Success, "the source radios sit in a fieldset with a legend and a k-segmented radiogroup");
        Assert.Equal(4, Regex.Matches(group.Value, "name=\"source\"").Count);

        var hunt = await PageAsync($"/admin/bear-hunt/{Site.HuntId}");
        Assert.Matches("<label class=\"k-check-label\" for=\"[^\"]+-expected\"><span class=\"k-sr\">[^<]+</span></label>", hunt);
        Assert.Contains("role=\"group\"", hunt);
    }

    [Fact]
    public async Task Ending_a_code_and_removing_a_source_ask_first()
    {
        var html = await PageAsync("/admin/gift-codes");
        Assert.True(RenderedForm.One(html, $"/admin/gift-codes/codes/{Site.GiftCodeId}/end").InsideConfirm);
        var source = Regex.Match(html, @"/admin/gift-codes/sources/(\d+)/remove").Groups[1].Value;
        Assert.NotEmpty(source);
        Assert.True(RenderedForm.One(html, $"/admin/gift-codes/sources/{source}/remove").InsideConfirm);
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
            "/admin/gift-redeem/proxies",
            "/admin/gift-redeem/exits",
            "/admin/gift-redeem/limits",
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
            foreach (Match table in Regex.Matches(html, "<table class=\"(?:kc|k)-table[ \"][^>]*>.*?</table>", RegexOptions.Singleline))
            {
                var body = Regex.Match(table.Value, "<tbody>.*?</tbody>", RegexOptions.Singleline).Value;
                foreach (Match cell in Regex.Matches(body, "<(td|th)\\b([^>]*)>(.*?)</\\1>", RegexOptions.Singleline))
                {
                    var attrs = cell.Groups[2].Value;
                    var hasForm =
                        cell.Groups[3].Value.Contains("<form", StringComparison.Ordinal)
                        || cell.Groups[3].Value.Contains("k-confirm", StringComparison.Ordinal)
                        || cell.Groups[3].Value.Contains("k-mem-actions", StringComparison.Ordinal)
                        || cell.Groups[3].Value.Contains("class=\"k-check", StringComparison.Ordinal);
                    Assert.True(
                        attrs.Contains("data-label", StringComparison.Ordinal) || hasForm || cell.Groups[1].Value == "th" && attrs.Contains("scope=\"row\"", StringComparison.Ordinal), // a row header names the row itself
                        $"{page}: a cell has no data-label: {cell.Value[..Math.Min(cell.Value.Length, 120)]}"
                    );
                }
            }
        }
    }
}

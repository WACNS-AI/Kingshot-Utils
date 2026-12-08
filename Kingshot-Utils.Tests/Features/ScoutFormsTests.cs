using System.Net;
using System.Text.RegularExpressions;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;

namespace Kingshot_Utils.Tests.Features;

/// <summary>
/// The public compare and search-field forms (and the kingdom forms the event hub and the kingdoms index keep) after they moved onto the field and button components: each is read
/// from the page as rendered and submitted the way a browser submits it (GET, every control it sends), so a renamed or dropped
/// control fails here instead of silently searching for nothing. The pages that hold them keep no old markup, and every table
/// cell names its column for the phone cards.
/// </summary>
public class ScoutFormsTests(SeededSiteFixture fixture) : IClassFixture<SeededSiteFixture>
{
    private SeededSite Site => fixture.Site;

    private async Task<(HttpResponseMessage Response, string Html)> GetAsync(string url, string culture = "en")
    {
        using var guest = Site.Guest();
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Add("Cookie", $".AspNetCore.Culture=c%3D{culture}%7Cuic%3D{culture}");
        var response = await guest.SendAsync(request);
        return (response, await response.Content.ReadAsStringAsync());
    }

    private async Task<string> PageAsync(string url, string culture = "en")
    {
        var (response, html) = await GetAsync(url, culture);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return html;
    }

    /// <summary>Submits a GET form: the form's own action, every control it sends, then the changes on top.</summary>
    private Task<(HttpResponseMessage Response, string Html)> SubmitAsync(RenderedForm form, params (string Name, string Value)[] changes)
    {
        Assert.Equal("get", form.Method);
        var fields = form.Fields.ToList();
        foreach (var (name, value) in changes)
        {
            Assert.Contains(name, form.Offered);
            fields.RemoveAll(p => p.Key == name);
            fields.Add(new(name, value));
        }
        var query = string.Join("&", fields.Select(p => $"{Uri.EscapeDataString(p.Key)}={Uri.EscapeDataString(p.Value)}"));
        return GetAsync($"{form.Action}?{query}");
    }

    private static void AssertRedirect(HttpResponseMessage response, string to)
    {
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(to, response.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task The_compare_page_offers_the_player_compare_and_the_alliance_compare()
    {
        var players = await PageAsync("/intel/compare?type=players");
        var compare = RenderedForm.One(players, "/players/compare");
        Assert.Equal(new[] { "ids" }, compare.Offered);
        var (response, result) = await SubmitAsync(compare, ("ids", "134423818, 182042648\n177028650"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("data-stat=\"total-power\"", result);
        Assert.Contains("data-sortable", result);
        Assert.Equal(3, Regex.Matches(result, "<th[^>]*scope=\"row\"[^>]*data-value=").Count);

        var alliances = await PageAsync("/intel/compare?type=alliances&a=1241:NAM");
        var allianceCompare = RenderedForm.One(alliances, "/alliances/compare");
        Assert.Equal(new[] { "a", "b" }, allianceCompare.Offered);
        Assert.Equal("1241:NAM", allianceCompare.ValueOf("a"));
        var (compared, comparison) = await SubmitAsync(allianceCompare, ("a", "1241:NAM"), ("b", "1250:XyZ"));
        Assert.Equal(HttpStatusCode.OK, compared.StatusCode);
        Assert.Contains("data-section=\"tc-levels\"", comparison);
    }

    [Fact]
    public async Task The_search_fields_post_one_text_to_the_intel_page_and_a_kingdom_form_still_opens_the_kingdom()
    {
        // The kingdoms index and the event hub keep their kingdom forms until the picker replaces them (the events one until S7).
        var index = RenderedForm.All(await PageAsync("/kingdoms")).Single(f => f.Action == "/intel" && f.Offered.Contains("type"));
        Assert.Equal(new[] { "q", "type" }, index.Offered);
        Assert.Equal("kingdoms", index.ValueOf("type"));

        var events = RenderedForm.One(await PageAsync("/events"), "/events/go");
        Assert.Equal(new[] { "kid" }, events.Offered);
        var (opened, _) = await SubmitAsync(events, ("kid", "1241"));
        AssertRedirect(opened, "/events/1241");

        var (found, _) = await GetAsync("/kvk/go?kid=1241");
        AssertRedirect(found, "/kvk/1241");
    }

    [Fact]
    public async Task The_board_picker_opens_the_chosen_board()
    {
        var html = await PageAsync("/kingdoms/1241/boards/personal_power");

        var form = RenderedForm.One(html, "/kingdoms/1241/boards");
        Assert.Equal(new[] { "slug" }, form.Offered);
        Assert.Equal("personal_power", form.ValueOf("slug"));
        var other = Regex.Matches(html, "<option value=\"([^\"]+)\"").Select(m => m.Groups[1].Value).First(s => s != "personal_power");
        var (response, _) = await SubmitAsync(form, ("slug", other));
        AssertRedirect(response, $"/kingdoms/1241/boards/{other}");
    }

    [Fact]
    public async Task A_bad_compare_comes_back_to_the_compare_page_with_the_message_on_the_field_and_the_typed_text_kept()
    {
        var (badPlayers, _) = await GetAsync("/players/compare?ids=abc");
        AssertRedirect(badPlayers, "/intel/compare?type=players&bad=1&ids=abc#compare-ids");
        var player = await PageAsync("/intel/compare?type=players&bad=1&ids=abc");
        Assert.Contains("data-validation=\"CompareIds\"", player);
        Assert.Contains("class=\"k-field-error\"", player);
        Assert.Equal("abc", RenderedForm.One(player, "/players/compare").ValueOf("ids"));

        var (badAlliances, _) = await GetAsync("/alliances/compare?a=foo&b=1250:XyZ");
        AssertRedirect(badAlliances, "/intel/compare?type=alliances&bad=1&a=foo&b=1250%3AXyZ#compare-a");
        var compare = await PageAsync("/intel/compare?type=alliances&bad=1&a=foo&b=1250:XyZ");
        Assert.Contains("data-validation=\"AllianceCompare\"", compare);
        Assert.Contains("id=\"compare-error\"", compare);
        Assert.Equal("foo", RenderedForm.One(compare, "/alliances/compare").ValueOf("a"));
    }

    [Fact]
    public async Task A_player_id_or_alliance_the_pages_cannot_read_goes_to_the_search_page_with_the_text()
    {
        var (player, _) = await GetAsync("/players/abc");
        AssertRedirect(player, "/intel?type=players&q=abc");
    }

    public static TheoryData<string, string> Pages()
    {
        string[] urls =
        [
            "/intel/compare?type=players",
            "/intel/compare?type=alliances",
            "/players/183828662",
            "/players/compare?ids=134423818,182042648,177028650",
            "/alliances/1241/NAM",
            "/alliances/compare?a=1241:NAM&b=1250:XyZ",
            "/kingdoms",
            "/kingdoms/1241",
            "/kingdoms/1241/boards/personal_power",
        ];
        var data = new TheoryData<string, string>();
        foreach (var url in urls)
        foreach (var culture in new[] { "en", "ar" })
            data.Add(url, culture);
        return data;
    }

    [Theory]
    [MemberData(nameof(Pages))]
    public async Task The_page_carries_no_old_markup_and_every_table_cell_names_its_column(string url, string culture)
    {
        var html = await PageAsync(url, culture);
        if (culture == "ar")
            Assert.Contains("dir=\"rtl\"", html);

        string[] old =
        [
            "data-table",
            "stat-strip",
            "class=\"panel",
            "panel--",
            "id-form",
            "form-control",
            "form-label",
            "form-select",
            "class=\"btn",
            " btn-",
            "profile-sub",
            "section-head",
            "table-responsive",
            "fact-list",
            "class=\"meta",
            "rank-tag",
            "cell-num",
        ];
        foreach (var token in old)
            Assert.DoesNotContain(token, html);

        // An attribute the page leaves out must be left out, not written empty.
        foreach (var empty in new[] { "aria-invalid=\"\"", "aria-describedby=\"\"", "data-validation=\"\"" })
            Assert.DoesNotContain(empty, html);

        // Phones draw each row as a card: a body cell with no data-label would show a value with no name.
        foreach (Match table in Regex.Matches(html, "<table class=\"k?c?-?table[^>]*>.*?</table>", RegexOptions.Singleline))
        {
            var body = Regex.Match(table.Value, "<tbody.*?</tbody>", RegexOptions.Singleline).Value;
            foreach (Match cell in Regex.Matches(body, "<td\\b([^>]*)>"))
                Assert.Contains("data-label=\"", cell.Groups[1].Value);
        }
    }
}

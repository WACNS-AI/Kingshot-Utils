using System.Net;
using System.Text.RegularExpressions;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;

namespace Kingshot_Utils.Tests.Features;

/// <summary>
/// The public lookup, search, compare and kingdom-go forms after they moved onto the field and button components: each is read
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
    public async Task The_players_tab_looks_a_player_up_and_compares_players()
    {
        var html = await PageAsync("/scout?type=players&compare=1");

        var lookup = RenderedForm.One(html, "/players/lookup");
        Assert.Equal(new[] { "id" }, lookup.Offered);
        Assert.Contains("data-suggest-url=\"/players/suggest\"", html);
        var (found, _) = await SubmitAsync(lookup, ("id", SeededSite.PlayerId));
        AssertRedirect(found, $"/players/{SeededSite.PlayerId}");

        var compare = RenderedForm.One(html, "/players/compare");
        Assert.Equal(new[] { "ids" }, compare.Offered);
        var (response, result) = await SubmitAsync(compare, ("ids", "134423818, 182042648\n177028650"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("data-stat=\"total-power\"", result);
        Assert.Contains("data-sortable", result);
        Assert.Equal(3, Regex.Matches(result, "<th[^>]*scope=\"row\"[^>]*data-value=").Count);
    }

    [Fact]
    public async Task A_name_from_the_player_lookup_opens_the_search_results_and_the_search_page_form_searches_again()
    {
        var html = await PageAsync("/players/search?q=Man");

        var form = RenderedForm.One(html, "/players/lookup");
        Assert.Equal("Man", form.ValueOf("id"));
        var (response, _) = await SubmitAsync(form, ("id", SeededSite.PlayerName));
        AssertRedirect(response, $"/players/search?q={SeededSite.PlayerName}");

        var results = await PageAsync($"/players/search?q={SeededSite.PlayerName}");
        Assert.Contains($"data-search-player=\"{SeededSite.PlayerId}\"", results);
    }

    [Fact]
    public async Task The_alliances_tab_searches_looks_up_and_compares()
    {
        var html = await PageAsync("/scout?type=alliances&compare=1");

        var search = RenderedForm.One(html, "/alliances/search");
        Assert.Equal(new[] { "q" }, search.Offered);
        Assert.Contains("data-suggest-url=\"/alliances/suggest\"", html);
        var (searched, results) = await SubmitAsync(search, ("q", "NewAge"));
        Assert.Equal(HttpStatusCode.OK, searched.StatusCode);
        Assert.Contains($"data-search-alliance=\"{SeededSite.KingdomId}:{SeededSite.AllianceTag}\"", results);

        var lookup = RenderedForm.One(html, "/alliances/lookup");
        Assert.Equal(new[] { "kid", "tag" }, lookup.Offered);
        var (opened, _) = await SubmitAsync(lookup, ("kid", "1241"), ("tag", "NAM"));
        AssertRedirect(opened, "/alliances/1241/NAM");

        var compare = RenderedForm.One(html, "/alliances/compare");
        Assert.Equal(new[] { "a", "b" }, compare.Offered);
        var (compared, comparison) = await SubmitAsync(compare, ("a", "1241:NAM"), ("b", "1250:XyZ"));
        Assert.Equal(HttpStatusCode.OK, compared.StatusCode);
        Assert.Contains("data-section=\"tc-levels\"", comparison);
    }

    [Fact]
    public async Task The_alliance_search_page_form_searches_again()
    {
        var html = await PageAsync("/alliances/search?q=NAM");

        var form = RenderedForm.One(html, "/alliances/search");
        Assert.Equal("NAM", form.ValueOf("q"));
        var (response, results) = await SubmitAsync(form, ("q", "Monarchs"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("data-search-alliance=\"1241:NAM\"", results);
    }

    [Fact]
    public async Task Every_kingdom_go_form_opens_the_kingdom()
    {
        var scout = RenderedForm.One(await PageAsync("/scout?type=kingdoms"), "/kingdoms/go");
        var index = RenderedForm.One(await PageAsync("/kingdoms"), "/kingdoms/go");
        foreach (var form in new[] { scout, index })
        {
            Assert.Equal(new[] { "kid" }, form.Offered);
            var (response, _) = await SubmitAsync(form, ("kid", "1241"));
            AssertRedirect(response, "/kingdoms/1241");
        }

        // The events page shares the kingdom form partial and posts to its own address.
        var events = RenderedForm.One(await PageAsync("/events"), "/events/go");
        Assert.Equal(new[] { "kid" }, events.Offered);
        var (opened, _) = await SubmitAsync(events, ("kid", "1241"));
        AssertRedirect(opened, "/events/1241");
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
    public async Task A_bad_entry_comes_back_with_the_message_on_the_field_and_the_typed_text_kept()
    {
        var player = await PageAsync("/players/lookup?id=%2312");
        Assert.Contains("data-validation=\"GovernorId\"", player);
        Assert.Contains("aria-invalid=\"true\"", player);
        Assert.Contains("class=\"k-field-error\"", player);
        Assert.Equal("#12", RenderedForm.One(player, "/players/lookup").ValueOf("id"));

        var kingdom = await PageAsync("/kingdoms/go?kid=abc");
        Assert.Contains("data-validation=\"KingdomGo\"", kingdom);
        Assert.Equal("abc", RenderedForm.One(kingdom, "/kingdoms/go").ValueOf("kid"));

        // One message serves both alliance fields, and both fields point at it.
        var alliance = await PageAsync("/alliances/lookup?kid=abc&tag=");
        Assert.Contains("data-validation=\"AllianceLookup\"", alliance);
        Assert.Equal(1, Regex.Matches(alliance, "id=\"lookup-error\"").Count);
        Assert.Equal(2, Regex.Matches(alliance, "aria-describedby=\"lookup-error[ \"]").Count);
        Assert.Equal("abc", RenderedForm.One(alliance, "/alliances/lookup").ValueOf("kid"));

        var compare = await PageAsync("/alliances/compare?a=foo&b=1250:XyZ");
        Assert.Contains("data-validation=\"AllianceCompare\"", compare);
        Assert.Contains("id=\"compare-error\"", compare);
    }

    public static TheoryData<string, string> Pages()
    {
        string[] urls =
        [
            "/scout?type=players&compare=1",
            "/scout?type=alliances&compare=1",
            "/scout?type=kingdoms",
            "/players/search?q=Man",
            "/players/183828662",
            "/players/compare?ids=134423818,182042648,177028650",
            "/alliances/search?q=NAM",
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

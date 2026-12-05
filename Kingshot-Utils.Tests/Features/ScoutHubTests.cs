using System.Net;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Scout;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Features;

public class ScoutHubTests
{
    private static SiteFactory FactoryWith(FakeMightPulseClient fake) =>
        new SiteFactory().ConfigureTestServices(s => s.AddSingleton<IMightPulseClient>(fake));

    private static HttpClient Client(SiteFactory f) => f.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private static async Task<(HttpStatusCode Status, string Html)> GetAsync(SiteFactory f, string url, string? culture = null)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        if (culture is not null)
            req.Headers.Add("Cookie", $".AspNetCore.Culture=c%3D{culture}%7Cuic%3D{culture}");
        var res = await Client(f).SendAsync(req);
        return (res.StatusCode, await res.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Scout_without_type_shows_players_forms_and_makes_no_api_call()
    {
        var fake = new FakeMightPulseClient();
        using var f = FactoryWith(fake);

        var (status, html) = await GetAsync(f, "/scout");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("action=\"/players/lookup\"", html);
        Assert.Contains("class=\"k-tabs\"", html);
        Assert.Contains("aria-current=\"page\"", html);
        Assert.Equal(0, fake.TotalCalls);
    }

    [Fact]
    public async Task Scout_type_alliances_shows_search_lookup_and_compare()
    {
        using var f = FactoryWith(new FakeMightPulseClient());

        var (_, html) = await GetAsync(f, "/scout?type=alliances&a=1241:NAM");

        Assert.Contains("action=\"/alliances/search\"", html);
        Assert.Contains("action=\"/alliances/lookup\"", html);
        Assert.Contains("action=\"/alliances/compare\"", html);
        Assert.Contains("value=\"1241:NAM\"", html);
    }

    [Fact]
    public async Task Scout_type_kingdoms_shows_go_form()
    {
        using var f = FactoryWith(new FakeMightPulseClient());

        var (_, html) = await GetAsync(f, "/scout?type=kingdoms");

        Assert.Contains("action=\"/kingdoms/go\"", html);

        var (_, invalid) = await GetAsync(f, "/kingdoms/go?kid=abc");
        Assert.Contains("data-validation=\"KingdomGo\"", invalid);
        Assert.Contains("class=\"k-tabs\"", invalid);
    }

    [Fact]
    public async Task Unknown_type_falls_back_to_first_visible()
    {
        using var f = FactoryWith(new FakeMightPulseClient());

        var (_, html) = await GetAsync(f, "/scout?type=zzz");

        Assert.Contains("action=\"/players/lookup\"", html);
    }

    [Fact]
    public async Task Hidden_player_lookup_drops_the_players_switch()
    {
        using var f = FactoryWith(new FakeMightPulseClient());
        await f.Services.GetRequiredService<FeatureAccessStore>().SaveAsync("player.lookup", "off");

        var (status, html) = await GetAsync(f, "/scout");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.DoesNotContain("type=players", html);
        Assert.Contains("action=\"/alliances/search\"", html);
    }

    [Fact]
    public async Task Hidden_player_compare_drops_the_compare_fold_and_tile()
    {
        using var f = FactoryWith(new FakeMightPulseClient());
        await f.Services.GetRequiredService<FeatureAccessStore>().SaveAsync("player.compare", "off");

        var (status, players) = await GetAsync(f, "/scout?type=players");
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.DoesNotContain("action=\"/players/compare\"", players);
        Assert.DoesNotContain("id=\"compare-ids\"", players);

        var (_, hub) = await GetAsync(f, "/scout");
        Assert.DoesNotContain("#compare-ids", hub);
        Assert.Contains("action=\"/players/lookup\"", hub);
    }

    [Fact]
    public async Task Compare_tiles_and_folds_open_with_compare_1()
    {
        using var f = FactoryWith(new FakeMightPulseClient());

        var (_, hub) = await GetAsync(f, "/scout");
        Assert.Contains("href=\"/scout?type=players&amp;compare=1#compare-ids\"", hub);
        Assert.Contains("href=\"/scout?type=alliances&amp;compare=1#compare\"", hub);

        var (_, players) = await GetAsync(f, "/scout?type=players&compare=1");
        Assert.Matches("<details id=\"compare-players\" class=\"k-fold\" open=\"open\">", players);

        var (_, alliances) = await GetAsync(f, "/scout?type=alliances&compare=1");
        Assert.Matches("<details id=\"compare\" class=\"k-fold\" open=\"open\">", alliances);

        var (_, closed) = await GetAsync(f, "/scout?type=alliances");
        Assert.DoesNotContain("<details id=\"compare\" class=\"k-fold\" open", closed);
        Assert.Contains("<details id=\"compare\" class=\"k-fold\">", closed);
    }

    [Fact]
    public async Task Old_entry_pages_render_the_hub()
    {
        using var f = FactoryWith(new FakeMightPulseClient());

        var (_, players) = await GetAsync(f, "/players");
        Assert.Contains("action=\"/players/compare\"", players);
        Assert.Contains("class=\"k-tabs\"", players);

        var (_, alliances) = await GetAsync(f, "/alliances");
        Assert.Contains("action=\"/alliances/compare\"", alliances);
        Assert.Contains("class=\"k-tabs\"", alliances);

        var (_, invalid) = await GetAsync(f, "/players/lookup?id=%25%25");
        Assert.Contains("data-validation=\"GovernorId\"", invalid);
        Assert.Contains("class=\"k-tabs\"", invalid);
    }

    [Fact]
    public async Task Scout_renders_in_arabic_rtl()
    {
        using var f = FactoryWith(new FakeMightPulseClient());

        var (_, html) = await GetAsync(f, "/scout", culture: "ar");

        Assert.Contains("dir=\"rtl\"", html);
        Assert.Matches("<title>[^<]*قيادة المملكة</title>", html);
    }

    [Theory]
    [InlineData("alliances", new[] { "players", "alliances", "kingdoms" }, "alliances")]
    [InlineData("zzz", new[] { "players", "alliances", "kingdoms" }, "players")]
    [InlineData("kingdoms", new[] { "kingdoms" }, "kingdoms")]
    [InlineData("players", new[] { "alliances", "kingdoms" }, "alliances")]
    public void ResolveType_returns_the_request_when_visible_else_the_first_visible(string? requested, string[] visible, string expected) =>
        Assert.Equal(expected, ScoutHub.ResolveType(requested, visible));
}

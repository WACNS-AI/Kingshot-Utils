using System.Net;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Features;

public class KingdomsPagesTests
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

    private static FakeMightPulseClient WithKingdom()
    {
        var fake = new FakeMightPulseClient();
        fake.Kingdom.Returns(TestFixtures.Load<KingdomDetailDto>("kingdom_boards.json"));
        fake.Ranks.Returns(TestFixtures.Load<RanksDto>("ranks_personal_power.json"));
        return fake;
    }

    [Fact]
    public async Task Kingdom_list_paginates()
    {
        var fake = new FakeMightPulseClient();
        fake.Kingdoms.Returns(TestFixtures.Load<KingdomPage>("kingdoms_page.json"));
        using var f = FactoryWith(fake);

        var (status, html) = await GetAsync(f, "/kingdoms?page=2");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(2, Assert.Single(fake.KingdomsRequests).Page);
        // The shared pager drops the parameter for page 1, so the first page has the clean URL.
        Assert.Matches("href=\"/kingdoms\"", html);
        Assert.Matches("href=\"[^\"]*page=3\"", html);
        Assert.Contains("href=\"/kingdoms/1\"", html);
    }

    [Fact]
    public async Task Kingdom_list_rows_carry_their_view_transition_key()
    {
        var fake = new FakeMightPulseClient();
        fake.Kingdoms.Returns(TestFixtures.Load<KingdomPage>("kingdoms_page.json"));
        using var f = FactoryWith(fake);

        var (_, html) = await GetAsync(f, "/kingdoms");

        Assert.Contains("data-vt=\"kingdom-1\"", html);
        Assert.Contains("<h1", html);
        Assert.DoesNotContain("kc-feed", html);
        Assert.DoesNotContain("sc-row", html);
    }

    [Fact]
    public async Task Kingdom_page_shows_the_full_player_count_and_the_exact_value_of_a_compact_stat()
    {
        var dto = TestFixtures.Load<KingdomDetailDto>("kingdom_boards.json");
        var fake = new FakeMightPulseClient();
        fake.Kingdom.Returns(dto with { Kingdom = dto.Kingdom! with { PlayerCount = 18982, AllianceCount = 12345 } });
        fake.Ranks.Returns(TestFixtures.Load<RanksDto>("ranks_personal_power.json"));
        using var f = FactoryWith(fake);

        var (_, html) = await GetAsync(f, "/kingdoms/1241");

        Assert.Matches(@"data-stat=""players""[^>]*>\s*<div[\s\S]*?<span dir=""ltr"">18,982</span>", html);
        Assert.Contains("data-stat=\"alliances\" title=\"12,345\"", html);
    }

    [Fact]
    public async Task Kingdom_page_uses_the_v2_shell()
    {
        using var f = FactoryWith(WithKingdom());

        var (_, html) = await GetAsync(f, "/kingdoms/1241");

        Assert.Contains("class=\"k-card k-card--hero", html);
        Assert.DoesNotContain("kc-hero", html);
    }

    [Fact]
    public async Task Kingdom_list_falls_back_to_the_live_page_with_a_notice_when_few_kingdoms_are_stored()
    {
        var fake = new FakeMightPulseClient();
        fake.Kingdoms.Returns(TestFixtures.Load<KingdomPage>("kingdoms_page.json"));
        using var f = FactoryWith(fake);

        var (status, html) = await GetAsync(f, "/kingdoms?sort=players&q=x");

        Assert.Equal(HttpStatusCode.OK, status);
        // The test database stores no kingdoms, so the list is not ready and the API page shows with the notice.
        Assert.Contains("data-list-notice", html);
        Assert.Equal(1, Assert.Single(fake.KingdomsRequests).Page);
    }

    [Fact]
    public async Task Kingdom_go_redirects_valid_ids_and_rejects_bad_ones_without_a_call()
    {
        var fake = new FakeMightPulseClient();
        fake.Kingdoms.Returns(TestFixtures.Load<KingdomPage>("kingdoms_page.json"));
        using var f = FactoryWith(fake);

        var ok = await Client(f).GetAsync("/kingdoms/go?kid=%201241%20");
        Assert.Equal(HttpStatusCode.Redirect, ok.StatusCode);
        Assert.Equal("/kingdoms/1241", ok.Headers.Location!.OriginalString);

        // Text that is not a kingdom number is a search for it.
        var bad = await Client(f).GetAsync("/kingdoms/go?kid=abc");
        Assert.Equal(HttpStatusCode.Redirect, bad.StatusCode);
        Assert.Equal("/intel?type=kingdoms&q=abc", bad.Headers.Location!.OriginalString);
        Assert.Equal(0, fake.TotalCalls);
    }

    [Fact]
    public async Task Kingdom_page_links_all_26_boards()
    {
        var fake = WithKingdom();
        using var f = FactoryWith(fake);

        var (status, html) = await GetAsync(f, "/kingdoms/1241");

        Assert.Equal(HttpStatusCode.OK, status);
        var hrefs = Regex.Matches(html, "href=\"/kingdoms/1241/boards/([a-z_]+)\"").Select(m => m.Groups[1].Value).Distinct().ToList();
        Assert.Equal(26, hrefs.Count);
        Assert.Equal(LeaderboardCatalog.All.Select(b => b.Slug).Order(), hrefs.Order());
    }

    [Fact]
    public async Task Kingdom_page_shows_power_concentration_as_a_ring_and_chips()
    {
        using var f = FactoryWith(WithKingdom());

        var (_, html) = await GetAsync(f, "/kingdoms/1241");

        Assert.Contains("data-block=\"concentration\"", html);
        Assert.Contains("k-ring", html);
        // The ring holds the top 10 (kingdom.concentration_ring_top); the other cut-offs are chips.
        Assert.Contains("data-concentration=\"top1\"", html);
        Assert.Contains("data-concentration=\"top20\"", html);
        Assert.DoesNotContain("data-concentration=\"top10\"", html);
    }

    [Fact]
    public async Task Kingdom_page_header_has_the_age_and_health_chips_and_no_opponent_chip_without_a_pairing()
    {
        using var f = FactoryWith(WithKingdom());

        var (_, html) = await GetAsync(f, "/kingdoms/1241");

        Assert.Contains("data-chip=\"age\">Day 375</span>", html);
        Assert.Contains("data-chip=\"health\" dir=\"ltr\">F</span>", html);
        Assert.DoesNotContain("data-kvk-opponent", html);
    }

    [Fact]
    public async Task Kingdom_page_shows_top_lists_and_composition_as_blocks()
    {
        using var f = FactoryWith(WithKingdom());

        var (status, html) = await GetAsync(f, "/kingdoms/1241");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("data-top=\"alliances\"", html);
        Assert.Contains("data-top=\"players\"", html);
        Assert.Contains("data-block=\"composition\"", html);
        Assert.Contains("data-part=\"hero\"", html);
    }

    [Fact]
    public async Task Kingdom_page_hides_concentration_when_the_power_board_is_missing()
    {
        var dto = TestFixtures.Load<KingdomDetailDto>("kingdom_boards.json");
        var fake = new FakeMightPulseClient();
        fake.Kingdom.Returns(dto with { Boards = dto.Boards!.Where(b => b.Key != "personal_power").ToList() });
        using var f = FactoryWith(fake);

        var (status, html) = await GetAsync(f, "/kingdoms/1241");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.DoesNotContain("data-concentration", html);
        Assert.DoesNotContain("role=\"meter\"", html);
    }

    [Fact]
    public async Task Unknown_kingdom_is_404()
    {
        var fake = new FakeMightPulseClient();
        fake.Kingdom.Returns(MightPulseStatus.NotFound);
        using var f = FactoryWith(fake);

        var (status, _) = await GetAsync(f, "/kingdoms/9999");

        Assert.Equal(HttpStatusCode.NotFound, status);
    }

    [Fact]
    public async Task Unknown_board_slug_returns_validation_without_api_call()
    {
        var fake = new FakeMightPulseClient();
        using var f = FactoryWith(fake);

        var (status, html) = await GetAsync(f, "/kingdoms/1241/boards/nope");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("data-problem=\"InvalidRequest\"", html);
        Assert.Equal(0, fake.TotalCalls);
    }

    [Fact]
    public async Task Board_picker_redirects_to_the_chosen_board()
    {
        using var f = FactoryWith(new FakeMightPulseClient());

        var res = await Client(f).GetAsync("/kingdoms/1241/boards?slug=kills");

        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.Equal("/kingdoms/1241/boards/kills", res.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task Alliance_board_rows_link_to_alliance_pages_player_board_rows_to_players()
    {
        var fake = new FakeMightPulseClient();
        fake.Ranks.Returns(TestFixtures.Load<RanksDto>("ranks_alliance_power.json"));
        using var f = FactoryWith(fake);

        var (status, html) = await GetAsync(f, "/kingdoms/1241/boards/alliance_power");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("href=\"/alliances/1241/NAM\"", html);
        Assert.Contains("data-ally-swatch", html);
        Assert.DoesNotContain("href=\"/players/", html);
        Assert.All(LeaderboardCatalog.All, b => Assert.Contains($"<option value=\"{b.Slug}\"", html));

        var fake2 = new FakeMightPulseClient();
        fake2.Ranks.Returns(TestFixtures.Load<RanksDto>("ranks_personal_power.json"));
        using var f2 = FactoryWith(fake2);

        var (_, html2) = await GetAsync(f2, "/kingdoms/1241/boards/personal_power");

        Assert.Contains("href=\"/players/183828662\"", html2);
        Assert.Contains("dir=\"auto\"", html2);
    }

    [Fact]
    public async Task Alliance_tag_in_a_link_is_escaped()
    {
        var fake = new FakeMightPulseClient();
        var board = TestFixtures.Load<RanksDto>("ranks_alliance_power.json");
        var b = board.Boards![0];
        board = board with { Board = null };
        fake.Ranks.Returns(board with { Boards = [b with { Rows = [b.Rows![0] with { Abbr = "A&b/" }] }] });
        using var f = FactoryWith(fake);

        var (_, html) = await GetAsync(f, "/kingdoms/1241/boards/alliance_power");

        Assert.Contains("/alliances/1241/A%26b%2F", html);
    }

    [Fact]
    public async Task Leaderboard_renders_in_arabic()
    {
        var fake = new FakeMightPulseClient();
        fake.Ranks.Returns(TestFixtures.Load<RanksDto>("ranks_personal_power.json"));
        using var f = FactoryWith(fake);

        var (status, html) = await GetAsync(f, "/kingdoms/1241/boards/personal_power", "ar");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("dir=\"rtl\"", html);
    }

    [Fact]
    public void Every_board_has_en_and_ar_label()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Kingshot-Utils.slnx")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        var resources = Path.Combine(dir!.FullName, "Kingshot-Utils", "Resources");

        foreach (var file in new[] { "SharedResource.resx", "SharedResource.ar.resx" })
        {
            var map = XDocument
                .Load(Path.Combine(resources, file))
                .Root!.Elements("data")
                .ToDictionary(e => (string)e.Attribute("name")!, e => (string?)e.Element("value"));
            foreach (var info in LeaderboardCatalog.All)
            {
                Assert.True(
                    map.TryGetValue($"Board.{info.Slug}", out var v) && !string.IsNullOrWhiteSpace(v),
                    $"{file} lacks Board.{info.Slug}"
                );
            }
        }
    }
}

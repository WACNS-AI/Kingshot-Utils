using System.Net;
using System.Text.RegularExpressions;
using Kingshot_Utils.Features;
using Kingshot_Utils.Features.Kingdoms;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.Paging;
using Kingshot_Utils.Features.SitePages;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Features;

public class KingdomPagingTests
{
    private static SiteFactory FactoryWith(FakeMightPulseClient fake) =>
        new SiteFactory().ConfigureTestServices(s => s.AddSingleton<IMightPulseClient>(fake));

    private static HttpClient Client(SiteFactory f) => f.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private static async Task<(HttpStatusCode Status, string Html)> GetAsync(SiteFactory f, string url)
    {
        var res = await Client(f).GetAsync(url);
        return (res.StatusCode, await res.Content.ReadAsStringAsync());
    }

    private static FakeMightPulseClient WithKingdom()
    {
        var fake = new FakeMightPulseClient();
        fake.Kingdom.Returns(TestFixtures.Load<KingdomDetailDto>("kingdom_boards.json"));
        fake.Ranks.Returns(TestFixtures.Load<RanksDto>("ranks_personal_power.json"));
        return fake;
    }

    /// <summary>The recorded personal_power board, stretched to 60 rows (ranks 1 to 60, governor ids unique).</summary>
    private static RanksDto SixtyRows()
    {
        var dto = TestFixtures.Load<RanksDto>("ranks_personal_power.json");
        var board = dto.Boards![0];
        var rows = Enumerable.Range(0, 60).Select(i => board.Rows![0] with { Rank = i + 1, GovernorId = 2_000_000_000L + i }).ToList();
        return dto with { Board = null, Boards = [board with { Rows = rows }] };
    }

    [Fact]
    public void ListSlice_pages_and_totals()
    {
        var all = Enumerable.Range(1, 60).ToList();

        var page = ListSlice.Page(all, new PageRequest(3, 25));

        Assert.Equal(10, page.Items.Count);
        Assert.Equal(60, page.Total);
        Assert.Equal(3, page.Pages);
    }

    [Fact]
    public void BoardGroups_cover_every_board_once()
    {
        var slugs = BoardGroups.All.SelectMany(g => g.Slugs).ToList();

        Assert.Equal(LeaderboardCatalog.All.Select(b => b.Slug).Order(), slugs.Order());
        Assert.Equal(slugs.Count, slugs.Distinct().Count());
    }

    [Fact]
    public async Task Kingdom_list_asks_the_api_for_the_configured_size()
    {
        var fake = new FakeMightPulseClient();
        fake.Kingdoms.Returns(TestFixtures.Load<KingdomPage>("kingdoms_page.json"));
        using var f = FactoryWith(fake);
        await f.Services.GetRequiredService<ISiteSettingsService>().SaveAsync(new SiteSettings { ListPageSize = 10 });

        var (status, _) = await GetAsync(f, "/kingdoms?page=2");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal((2, 10), Assert.Single(fake.KingdomsRequests));
    }

    [Fact]
    public async Task Kingdom_list_uses_the_default_size_of_25()
    {
        var fake = new FakeMightPulseClient();
        fake.Kingdoms.Returns(TestFixtures.Load<KingdomPage>("kingdoms_page.json"));
        using var f = FactoryWith(fake);

        await GetAsync(f, "/kingdoms");

        Assert.Equal((1, 25), Assert.Single(fake.KingdomsRequests));
    }

    [Fact]
    public async Task Kingdom_list_past_the_last_page_goes_to_the_last_page()
    {
        var fake = new FakeMightPulseClient();
        fake.Kingdoms.Returns(new KingdomPage { Kingdoms = [], Count = 60 });
        using var f = FactoryWith(fake);
        await f.Services.GetRequiredService<ISiteSettingsService>().SaveAsync(new SiteSettings { ListPageSize = 25 });

        var past = await Client(f).GetAsync("/kingdoms?page=9");

        Assert.Equal(HttpStatusCode.Redirect, past.StatusCode);
        Assert.Equal("/kingdoms?page=3", past.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task Kingdom_page_groups_all_26_boards_in_folds()
    {
        using var f = FactoryWith(WithKingdom());

        var (status, html) = await GetAsync(f, "/kingdoms/1241");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(26, Regex.Matches(html, "class=\"sc-board-link\"").Count);
        Assert.Equal(4, Regex.Matches(html, "data-board-group=").Count);
        foreach (var id in new[] { "heroes", "trials" })
        {
            var tag = Regex.Match(html, $"<details[^>]*data-board-group=\"{id}\"[^>]*>").Value;
            Assert.NotEmpty(tag);
            Assert.DoesNotMatch("\\sopen[\\s>]", tag);
        }
    }

    [Fact]
    public async Task Leaderboard_renders_only_one_page_of_rows()
    {
        var fake = new FakeMightPulseClient();
        fake.Ranks.Returns(SixtyRows());
        using var f = FactoryWith(fake);
        await f.Services.GetRequiredService<ISiteSettingsService>().SaveAsync(new SiteSettings { ListPageSize = 25 });

        var (_, first) = await GetAsync(f, "/kingdoms/1241/boards/personal_power");
        Assert.Equal(25, Regex.Matches(first, "<li class=\"sc-row\"").Count);

        var (_, third) = await GetAsync(f, "/kingdoms/1241/boards/personal_power?page=3");
        Assert.Equal(10, Regex.Matches(third, "<li class=\"sc-row\"").Count);

        var past = await Client(f).GetAsync("/kingdoms/1241/boards/personal_power?page=9");
        Assert.Equal(HttpStatusCode.Redirect, past.StatusCode);
        Assert.Equal("/kingdoms/1241/boards/personal_power?page=3", past.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task Leaderboard_keeps_removed_player_rows()
    {
        using var f = FactoryWith(WithKingdom());
        var removals = f.Services.GetRequiredService<PlayerRemovals>();
        var id = await removals.RequestAsync("183828662", null, "please", null, CancellationToken.None);
        Assert.True(await removals.AcceptAsync(id, null, CancellationToken.None));

        var (status, html) = await GetAsync(f, "/kingdoms/1241/boards/personal_power");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("data-removed-player", html);
        Assert.DoesNotContain("href=\"/players/183828662\"", html);
        Assert.Contains("<li class=\"sc-row\"", html);
    }
}

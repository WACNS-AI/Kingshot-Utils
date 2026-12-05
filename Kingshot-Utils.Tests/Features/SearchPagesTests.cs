using System.Text.Json;
using System.Text.RegularExpressions;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Features;

public class SearchPagesTests
{
    private static string Fixture(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    private static Task Save(SiteFactory f, string key, string json) =>
        f
            .Services.GetRequiredService<StoredResourceStore>()
            .SaveAsync(new StoredCopy(key, json, MightPulseStatus.Ok, DateTimeOffset.UtcNow, 0, null, null));

    /// <summary>"Zedd 1" … "Zedd {count}" with governor ids 55555551 … and power equal to the number.</summary>
    private static async Task SeedZedd(SiteFactory f, int count)
    {
        for (var i = 1; i <= count; i++)
        {
            var gid = 55555550L + i;
            await Save(
                f,
                $"player:governor:{gid}",
                JsonSerializer.Serialize(
                    new PlayerDto
                    {
                        GovernorId = gid,
                        Player = new PlayerBaseDto
                        {
                            GovernorId = gid,
                            NickName = $"Zedd {i}",
                            Kid = 9,
                            Power = i,
                        },
                    },
                    MightPulseJson.Options
                )
            );
        }
    }

    private static async Task<string> GetAsync(SiteFactory f, string url, string? culture = null)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        if (culture is not null)
            req.Headers.Add("Cookie", $".AspNetCore.Culture=c%3D{culture}%7Cuic%3D{culture}");
        var res = await f.CreateClient().SendAsync(req);
        return await res.Content.ReadAsStringAsync();
    }

    [Fact]
    public async Task Results_are_rows_with_sibling_links()
    {
        using var f = new SiteFactory();
        await SeedZedd(f, 3);

        var html = await GetAsync(f, "/players/search?q=Zedd");

        Assert.Contains("class=\"k-row\"", html);
        Assert.Contains("data-vt=\"player-55555551\"", html);
        Assert.Contains("href=\"/players/55555551\"", html);
        Assert.False(Regex.IsMatch(html, "<a[^>]*>(?:(?!</a>).)*<a ", RegexOptions.Singleline), "links must not nest");
    }

    [Fact]
    public async Task Pager_shows_on_many_results_and_keeps_q()
    {
        using var f = new SiteFactory();
        await SeedZedd(f, 60);

        var html = await GetAsync(f, "/players/search?q=Zedd");

        Assert.Contains("k-pager", html);
        Assert.Matches("href=\"/players/search\\?q=Zedd(&amp;|&)page=2\"", html);
    }

    [Fact]
    public async Task Search_hit_keeps_the_copy_button_and_the_kingdom_and_alliance_links_outside_the_row_link()
    {
        using var f = new SiteFactory();
        await Save(f, "alliance:1241:NAM", Fixture("alliance_full.json"));

        var html = await GetAsync(f, "/players/search?q=Scorpio");

        var hit = html[html.IndexOf("data-search-player=\"182042648\"", StringComparison.Ordinal)..];
        hit = hit[..hit.IndexOf("</li>", StringComparison.Ordinal)];
        var row = hit[hit.IndexOf("<a class=\"k-row\"", StringComparison.Ordinal)..];
        row = row[..row.IndexOf("</a>", StringComparison.Ordinal)];
        Assert.DoesNotContain("<a ", row[3..]); // no link inside the row link
        Assert.Contains("data-copy=\"182042648\"", hit);
        Assert.Matches("<a [^>]*href=\"/kingdoms/\\d+\"", hit);
        Assert.Matches("<a [^>]*href=\"/alliances/\\d+/NAM\"", hit);
        Assert.Matches("k-row__trailing[^>]*><span class=\"k-sr\"[^>]*>Power ", hit);
    }

    [Fact]
    public async Task Pager_hidden_for_few_results()
    {
        using var f = new SiteFactory();
        await Save(f, "alliance:1241:NAM", Fixture("alliance_full.json"));

        var html = await GetAsync(f, "/players/search?q=Scorpio");

        Assert.Contains("data-search-player=\"182042648\"", html);
        Assert.DoesNotContain("k-pager", html);
    }

    [Fact]
    public async Task Cross_link_between_kinds()
    {
        using var f = new SiteFactory();
        await SeedZedd(f, 3);

        var html = await GetAsync(f, "/players/search?q=Zedd");

        Assert.Contains("href=\"/alliances/search?q=Zedd\"", html);
    }

    [Fact]
    public async Task Alliance_results_rows()
    {
        using var f = new SiteFactory();
        await Save(f, "alliance:1241:NAM", Fixture("alliance_full.json"));

        var html = await GetAsync(f, "/alliances/search?q=NewAge");

        Assert.Contains("<a class=\"k-row\" href=\"/alliances/1241/NAM\"", html);
        Assert.Contains("data-search-alliance=\"1241:NAM\"", html);
        Assert.Contains("href=\"/players/search?q=NewAge\"", html);
    }

    [Fact]
    public async Task Search_results_render_in_arabic()
    {
        using var f = new SiteFactory();
        await Save(f, "alliance:1241:NAM", Fixture("alliance_full.json"));

        var players = await GetAsync(f, "/players/search?q=Scorpio", "ar");
        Assert.Contains("dir=\"rtl\"", players);
        Assert.Matches("<span class=\"k-row__meta\" dir=\"auto\">[^<]*<bdi dir=\"ltr\">\\[NAM\\]</bdi>", players);

        var alliances = await GetAsync(f, "/alliances/search?q=NewAge", "ar");
        Assert.Contains("dir=\"rtl\"", alliances);
        Assert.Matches("<a class=\"k-row\" href=\"/alliances/1241/NAM\"", alliances);
        Assert.Contains("[NAM]", alliances);
    }

    [Fact]
    public async Task Count_line_says_found_below_the_cap()
    {
        using var f = new SiteFactory();
        await SeedZedd(f, 7);

        var html = await GetAsync(f, "/players/search?q=Zedd");

        Assert.Contains("data-search-count=\"7\"", html);
        Assert.Contains("7 found", html);
        Assert.DoesNotContain("Showing the best", html);
    }

    [Fact]
    public async Task Count_line_says_showing_first_when_the_cap_is_reached()
    {
        using var f = new SiteFactory();
        await SeedZedd(f, 7);
        var settings = f.Services.GetRequiredService<ISiteSettingsService>();
        await settings.SaveAsync((await settings.GetAsync()) with { SearchMaxResults = 5 });

        var html = await GetAsync(f, "/players/search?q=Zedd");

        Assert.Contains("data-search-count=\"5\"", html);
        Assert.Contains("Showing the best 5 matches", html);
        Assert.DoesNotContain("5 found", html);
    }
}

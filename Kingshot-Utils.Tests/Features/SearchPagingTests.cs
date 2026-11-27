using System.Net;
using System.Text.Json;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Paging;
using Kingshot_Utils.Search;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Features;

public class SearchPagingTests
{
    private static string Fixture(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    private static Task Save(SiteFactory f, string key, string json) =>
        f
            .Services.GetRequiredService<StoredResourceStore>()
            .SaveAsync(new StoredCopy(key, json, MightPulseStatus.Ok, DateTimeOffset.UtcNow, 0, null, null));

    private static SearchIndex Index(SiteFactory f) => f.Services.GetRequiredService<SearchIndex>();

    /// <summary>"Zedd 1" … "Zedd {count}", power equal to the number (or all <paramref name="samePower"/>).</summary>
    private static async Task SeedZedd(SiteFactory f, int count = 60, long? samePower = null)
    {
        for (var i = 1; i <= count; i++)
        {
            var gid = 70000000L + i;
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
                            Power = samePower ?? i,
                        },
                    },
                    MightPulseJson.Options
                )
            );
        }
    }

    /// <summary>Copies of the alliance fixture, each with its own tag (the name stays "NewAgeMonarchs").</summary>
    private static async Task SeedAlliances(SiteFactory f, int count)
    {
        var template = Fixture("alliance_full.json");
        for (var i = 1; i <= count; i++)
        {
            var tag = $"A{i:00}";
            await Save(f, $"alliance:1241:{tag}", template.Replace("\"NAM\"", $"\"{tag}\""));
        }
    }

    [Fact]
    public async Task Page_two_returns_the_next_slice_and_total()
    {
        using var f = new SiteFactory();
        await SeedZedd(f);

        var page1 = await Index(f).SearchPlayersPagedAsync("Zedd", new PageRequest(1, 25), 200);
        var page2 = await Index(f).SearchPlayersPagedAsync("Zedd", new PageRequest(2, 25), 200);

        Assert.Equal(25, page2.Items.Count);
        Assert.Equal(60, page2.Total);
        Assert.Equal(3, page2.Pages);
        Assert.Empty(page1.Items.Select(h => h.GovernorId).Intersect(page2.Items.Select(h => h.GovernorId)));
    }

    [Fact]
    public async Task Tied_matches_page_without_repeats_or_gaps()
    {
        using var f = new SiteFactory();
        await SeedZedd(f, 30, samePower: 1000);

        var pages = new List<long>();
        for (var p = 1; p <= 3; p++)
            pages.AddRange((await Index(f).SearchPlayersPagedAsync("Zedd", new PageRequest(p, 10), 200)).Items.Select(h => h.GovernorId));

        Assert.Equal(30, pages.Count);
        Assert.Equal(30, pages.Distinct().Count());
        Assert.Equal(pages.OrderBy(g => g), pages);
    }

    [Fact]
    public async Task Last_page_is_short()
    {
        using var f = new SiteFactory();
        await SeedZedd(f);

        var page3 = await Index(f).SearchPlayersPagedAsync("Zedd", new PageRequest(3, 25), 200);

        Assert.Equal(10, page3.Items.Count);
    }

    [Fact]
    public async Task Reach_cap_bounds_total_and_offset()
    {
        using var f = new SiteFactory();
        await SeedZedd(f);

        var page1 = await Index(f).SearchPlayersPagedAsync("Zedd", new PageRequest(1, 25), 30);
        var page2 = await Index(f).SearchPlayersPagedAsync("Zedd", new PageRequest(2, 25), 30);
        var page3 = await Index(f).SearchPlayersPagedAsync("Zedd", new PageRequest(3, 25), 30);

        Assert.Equal(30, page1.Total);
        Assert.Equal(5, page2.Items.Count);
        Assert.Empty(page3.Items);
    }

    [Fact]
    public async Task Page_never_returns_more_than_its_size()
    {
        using var f = new SiteFactory();
        await SeedZedd(f);

        var page = await Index(f).SearchPlayersPagedAsync("Zedd", new PageRequest(1, 7), 200);

        Assert.Equal(7, page.Items.Count);
    }

    [Fact]
    public async Task Alliance_paging_matches()
    {
        using var f = new SiteFactory();
        await SeedAlliances(f, 30);

        var page3 = await Index(f).SearchAlliancesPagedAsync("NewAge", new PageRequest(3, 10), 100);
        Assert.Equal(10, page3.Items.Count);
        Assert.Equal(30, page3.Total);

        var capped = await Index(f).SearchAlliancesPagedAsync("NewAge", new PageRequest(1, 10), 15);
        Assert.Equal(15, capped.Total);
    }

    [Fact]
    public async Task Blank_query_is_empty()
    {
        using var f = new SiteFactory();
        await SeedZedd(f, 3);

        var page = await Index(f).SearchPlayersPagedAsync("   ", new PageRequest(1, 25), 200);

        Assert.Empty(page.Items);
        Assert.Equal(0, page.Total);
    }

    [Fact]
    public async Task Search_page_shows_only_its_slice_and_past_the_end_goes_to_the_last_page()
    {
        using var f = new SiteFactory();
        await SeedZedd(f);
        var settings = f.Services.GetRequiredService<ISiteSettingsService>();
        await settings.SaveAsync((await settings.GetAsync()) with { SearchMaxResults = 200 });
        var client = f.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var page2 = await (await client.GetAsync("/players/search?q=Zedd&page=2")).Content.ReadAsStringAsync();
        Assert.Contains("data-search-count=\"60\"", page2);
        Assert.Equal(25, page2.Split("data-search-player=").Length - 1);

        var past = await client.GetAsync("/players/search?q=Zedd&page=99");
        Assert.Equal(HttpStatusCode.Found, past.StatusCode);
        Assert.Equal("/players/search?q=Zedd&page=3", past.Headers.Location!.OriginalString);
    }
}

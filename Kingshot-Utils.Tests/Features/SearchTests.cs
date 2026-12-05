using System.Net;
using System.Text.Json;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Search;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Features;

public class SearchTests
{
    private static string Fixture(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    private static Task Save(SiteFactory f, string key, string json) =>
        f
            .Services.GetRequiredService<StoredResourceStore>()
            .SaveAsync(new StoredCopy(key, json, MightPulseStatus.Ok, DateTimeOffset.UtcNow, 0, null, null));

    private static SearchIndex Index(SiteFactory f) => f.Services.GetRequiredService<SearchIndex>();

    [Fact]
    public async Task Saving_an_alliance_indexes_it_and_every_member()
    {
        using var f = new SiteFactory();
        await Save(f, "alliance:1241:NAM", Fixture("alliance_full.json"));

        var members = await Index(f).SearchPlayersAsync("ungfu", 25); // part of "KungfuQwerty"
        var kungfu = Assert.Single(members);
        Assert.Equal(134423818, kungfu.GovernorId);
        Assert.Equal("NAM", kungfu.AllianceTag);
        Assert.Equal(1241, kungfu.Kid);

        Assert.Equal("NAM", Assert.Single(await Index(f).SearchAlliancesAsync("nam", 25)).Tag); // tags match case-insensitively
        Assert.Equal("NewAgeMonarchs", Assert.Single(await Index(f).SearchAlliancesAsync("AgeMon", 25)).Name);
    }

    [Fact]
    public async Task Player_pages_boards_and_kingdoms_feed_the_index_without_erasing_known_facts()
    {
        using var f = new SiteFactory();
        await Save(f, "player:governor:183828662", Fixture("player_full.json"));
        var hit = Assert.Single(await Index(f).SearchPlayersAsync("ManOfSteel", 25));
        Assert.Equal("ULU", hit.AllianceTag);
        Assert.NotNull(hit.Power);

        // A kingdom's boards add their players and alliances.
        await Save(f, "kingdom:1241", Fixture("kingdom_boards.json"));
        var (players, alliances) = await Index(f).CountsAsync();
        Assert.True(players > 50);
        Assert.True(alliances > 50);
        Assert.Equal("ULU", Assert.Single(await Index(f).SearchPlayersAsync("ManOfSteel", 25)).AllianceTag);

        // A full player record saying "no alliance" clears the tag.
        var dto = JsonSerializer.Deserialize<PlayerDto>(Fixture("player_full.json"), MightPulseJson.Options)!;
        var alone = dto with { Player = dto.Player! with { Alliance = null } };
        await Save(f, "player:governor:183828662", JsonSerializer.Serialize(alone, MightPulseJson.Options));
        Assert.Null(Assert.Single(await Index(f).SearchPlayersAsync("ManOfSteel", 25)).AllianceTag);
    }

    [Fact]
    public async Task Ids_exact_names_and_prefixes_rank_first_and_arabic_works()
    {
        using var f = new SiteFactory();
        static string Player(long gid, string name, long power) =>
            JsonSerializer.Serialize(
                new PlayerDto
                {
                    GovernorId = gid,
                    Uid = gid + 1,
                    Player = new PlayerBaseDto
                    {
                        GovernorId = gid,
                        NickName = name,
                        Kid = 10,
                        Power = power,
                    },
                },
                MightPulseJson.Options
            );
        await Save(f, "player:governor:11111111", Player(11111111, "Big Ali", 900));
        await Save(f, "player:governor:22222222", Player(22222222, "Ali", 10));
        await Save(f, "player:governor:33333333", Player(33333333, "Alice", 50));
        await Save(f, "player:governor:44444444", Player(44444444, "أبو ليلى", 70));

        var ali = await Index(f).SearchPlayersAsync("ali", 25);
        Assert.Equal([22222222L, 33333333L, 11111111L], ali.Select(h => h.GovernorId));

        Assert.Equal(44444444, Assert.Single(await Index(f).SearchPlayersAsync("ليلى", 25)).GovernorId);
        Assert.Equal(33333333, Assert.Single(await Index(f).SearchPlayersAsync("33333334", 25)).GovernorId); // uid
        Assert.Equal(2, (await Index(f).SearchPlayersAsync("ali", 2)).Count);
        Assert.Empty(await Index(f).SearchPlayersAsync("\"+*()", 25));
    }

    [Fact]
    public async Task Rebuild_indexes_copies_stored_before_search_existed()
    {
        using var f = new SiteFactory();
        var store = new StoredResourceStore(f.Services.GetRequiredService<Kingshot_Utils.Data.IMySqlDb>()); // no index: an old copy
        await store.SaveAsync(
            new StoredCopy("alliance:1241:NAM", Fixture("alliance_full.json"), MightPulseStatus.Ok, DateTimeOffset.UtcNow, 0, null, null)
        );
        Assert.Empty(await Index(f).SearchAlliancesAsync("NAM", 25));

        Assert.Equal(1, await Index(f).RebuildAsync(store));
        Assert.Single(await Index(f).SearchAlliancesAsync("NAM", 25));
    }

    [Fact]
    public async Task Lookup_sends_names_to_search_and_ids_to_the_profile()
    {
        using var f = new SiteFactory();
        var client = f.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var byId = await client.GetAsync("/players/lookup?id=183828662");
        Assert.Equal("/players/183828662", byId.Headers.Location!.OriginalString);

        var byName = await client.GetAsync("/players/lookup?id=Man%20Of");
        Assert.Equal("/players/search?q=Man%20Of", byName.Headers.Location!.OriginalString);

        foreach (var bad in new[] { "1", "a", "" })
        {
            var res = await client.GetAsync("/players/lookup?id=" + bad);
            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
            Assert.Contains("data-validation=\"GovernorId\"", await res.Content.ReadAsStringAsync());
        }
    }

    [Fact]
    public async Task Search_pages_list_matches_and_follow_the_settings()
    {
        using var f = new SiteFactory();
        await Save(f, "alliance:1241:NAM", Fixture("alliance_full.json"));
        var client = f.CreateClient();

        var players = await (await client.GetAsync("/players/search?q=Scorpio")).Content.ReadAsStringAsync();
        Assert.Contains("data-search-player=\"182042648\"", players);
        Assert.Contains("href=\"/players/182042648\"", players);
        Assert.Contains("[NAM]", players); // the player's alliance tag, set in its own left-to-right span

        var alliances = await (await client.GetAsync("/alliances/search?q=NewAge")).Content.ReadAsStringAsync();
        Assert.Contains("data-search-alliance=\"1241:NAM\"", alliances);

        var none = await (await client.GetAsync("/players/search?q=zzzzzz")).Content.ReadAsStringAsync();
        Assert.Contains("data-search-empty", none);

        var settings = f.Services.GetRequiredService<ISiteSettingsService>();
        await settings.SaveAsync((await settings.GetAsync()) with { SearchMinChars = 4, SearchMaxResults = 5 });
        Assert.Contains("data-search-short", await (await client.GetAsync("/players/search?q=Sco")).Content.ReadAsStringAsync());

        for (var i = 1; i <= 7; i++)
        {
            await Save(
                f,
                $"player:governor:5555555{i}",
                JsonSerializer.Serialize(
                    new PlayerDto
                    {
                        GovernorId = 55555550 + i,
                        Player = new PlayerBaseDto
                        {
                            GovernorId = 55555550 + i,
                            NickName = $"Zedd {i}",
                            Kid = 9,
                            Power = i,
                        },
                    },
                    MightPulseJson.Options
                )
            );
        }

        var capped = await (await client.GetAsync("/players/search?q=Zedd")).Content.ReadAsStringAsync();
        Assert.Contains("data-search-count=\"5\"", capped);
        Assert.Equal(5, capped.Split("data-search-player=").Length - 1);
    }

    [Fact]
    public async Task Search_results_show_compact_power_with_exact_title()
    {
        using var f = new SiteFactory();
        await Save(
            f,
            "player:governor:66666661",
            JsonSerializer.Serialize(
                new PlayerDto
                {
                    GovernorId = 66666661,
                    Player = new PlayerBaseDto
                    {
                        GovernorId = 66666661,
                        NickName = "Compacto",
                        Kid = 9,
                        Power = 1234567890,
                    },
                },
                MightPulseJson.Options
            )
        );

        var html = await (await f.CreateClient().GetAsync("/players/search?q=Compacto")).Content.ReadAsStringAsync();

        Assert.Contains("1.23B", html);
        // The v2 row shows the compact figure, left to right, after a screen-reader-only "Power" label.
        Assert.Matches(
            "<span class=\"k-row__trailing k-num\" dir=\"ltr\"><span class=\"k-sr\" dir=\"auto\">[^<]+</span>1.23B</span>",
            html
        );
    }
}

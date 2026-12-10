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
        var db = f.Services.GetRequiredService<Kingshot_Utils.Data.IMySqlDb>();
        var matched = await db.ExecuteScalarAsync<long>(
            "SELECT COUNT(*) FROM search_players WHERE MATCH(nick_name) AGAINST('\"ali\"' IN BOOLEAN MODE)"
        );
        var liked = await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM search_players WHERE nick_name LIKE '%ali%'");
        Assert.True(
            ali.Select(h => h.GovernorId).SequenceEqual([22222222L, 33333333L, 11111111L]),
            $"Hits for \"ali\": [{string.Join(", ", ali.Select(h => h.GovernorId))}]; MATCH finds {matched} rows, LIKE '%ali%' finds {liked}. "
                + "Fewer MATCH than LIKE rows means the full-text index lost short pieces (see docs/ops/flaky-tests.md)."
        );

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
}

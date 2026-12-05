using Kingshot_Utils.Features.Access;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.MightPulse.Keys;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Features;

/// <summary>The site-wide UX pass: standing line on KvK, member fast paths on home, folded hero gear.</summary>
public class UxPassTests
{
    private static async Task<SiteFactory> SiteAsync()
    {
        var fake = new FakeMightPulseClient();
        fake.Player.Returns(TestFixtures.Load<PlayerDto>("player_full.json"));
        fake.Kingdom.Returns(TestFixtures.Load<KingdomDetailDto>("kingdom_boards.json"));
        fake.Events.Returns(TestFixtures.Load<KingdomEventsDto>("events.json"));
        fake.Kvk.Returns(TestFixtures.Load<KvkDto>("kvk.json"));
        fake.KvkScores.Returns(TestFixtures.Load<KvkScoresDto>("kvk_scores.json"));
        fake.Alliance.Returns(TestFixtures.Load<AllianceDto>("alliance_full.json"));
        var f = new SiteFactory().ConfigureTestServices(s =>
        {
            s.AddSingleton<IMightPulseClientFactory>(new FakeMightPulseClientFactory(fake));
            s.AddSingleton<IApiKeyStore>(new FakeApiKeyStore().Add(1));
        });
        await f
            .Services.GetRequiredService<ISiteSettingsService>()
            .SaveAsync(new SiteSettings { HomeKingdomId = 1241, HomeAllianceTag = "NAM" });
        return f;
    }

    private static async Task<string> GetAsync(SiteFactory f, string url) =>
        await (await f.CreateClient().GetAsync(url)).Content.ReadAsStringAsync();

    [Fact]
    public async Task Kvk_page_states_the_standing_in_one_line()
    {
        using var f = await SiteAsync();
        var html = await GetAsync(f, "/kvk/1241");
        Assert.Contains("data-kvk-verdict", html);
        Assert.Contains("prep days", html);
        Assert.Matches("k-kvk-verdict-lead--(ahead|behind|level)", html);
    }

    [Fact]
    public async Task Home_offers_a_player_search_and_member_tools()
    {
        using var f = await SiteAsync();
        var html = await GetAsync(f, "/");
        Assert.Contains("data-home-find", html);
        Assert.Contains("id=\"home-find\"", html);
        Assert.Contains("href=\"/gift-codes\"", html);
    }

    [Fact]
    public async Task Home_leaves_out_hidden_member_tools()
    {
        using var f = await SiteAsync();
        await f.Services.GetRequiredService<FeatureAccessStore>().SaveAsync(Kingshot_Utils.Features.GiftCodes.GiftCodeFeatures.List, "off");
        var html = await GetAsync(f, "/");
        Assert.DoesNotContain("id=\"gift-card\"", html);
    }

    [Fact]
    public async Task Hero_gear_is_folded_on_the_profile()
    {
        using var f = await SiteAsync();
        var html = await GetAsync(f, "/players/183828662");
        Assert.Contains("<details class=\"k-fold k-hero-gear\">", html);
        Assert.DoesNotContain("<details class=\"k-fold k-hero-gear\" open", html);
    }
}

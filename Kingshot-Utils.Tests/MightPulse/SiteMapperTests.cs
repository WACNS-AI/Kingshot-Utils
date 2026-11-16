using System.Text.Json.Nodes;
using Kingshot_Utils.MightPulse.Site;
using Kingshot_Utils.Tests.Infrastructure;

namespace Kingshot_Utils.Tests.MightPulse;

/// <summary>The MightPulse website's JSON (recorded 2026-11-16) mapped onto the API's DTOs.</summary>
public class SiteMapperTests
{
    [Fact]
    public void Player_fixture_maps_base_alliance_ranks_heroes_and_gear()
    {
        var p = SiteMapper.Player(TestFixtures.Read("site_player.json"))!;

        Assert.Equal(2648884, p.Uid);
        Assert.Equal(10101166, p.GovernorId);
        Assert.Equal("ᴴᵃʳᵈ고잉", p.NickName);
        Assert.Equal(1, p.Kid);
        Assert.Equal(1009011105, p.Power);
        Assert.Equal(70, p.TownCenterLevel);
        Assert.Equal(212958862, p.Kills);
        Assert.Equal("https://got-global-avatar.akamaized.net/avatar/2026/10/19/7R1nj_1792406488.png", p.AvatarUrl);
        Assert.Equal("KOR", p.Alliance!.Abbr);
        Assert.Equal(1000027, p.Alliance.Aid);
        Assert.Equal(4, p.Alliance.Rank);
        Assert.Equal("R4", p.Alliance.RankLabel);
        Assert.Equal(1, p.Ranks!.PowerRank);
        Assert.Equal(4, p.Ranks.KillsRank);
        Assert.Equal(11, p.Ranks.TownCenterRank);
        Assert.Equal("Personal Power", p.Ranks.Leaderboards![0].Name);
        Assert.True(p.GovGear!.Hidden);
        Assert.Equal(5, p.Heroes!.Count);
        var hero = p.Heroes[0];
        Assert.Equal(50034, hero.Id);
        Assert.Equal("Diego", hero.Name);
        Assert.Equal(80, hero.Level);
        Assert.Equal(1, hero.Position);
        Assert.Equal("Meteor Blade", hero.ExclusiveGear!.Name);
        Assert.Equal(10, hero.ExclusiveGearLevel);
        Assert.Equal(4, hero.Gear!.Count);
        Assert.Equal("Champion's Helm", hero.Gear[0].Name);
        Assert.Equal(200, hero.Gear[0].EnhancementLevel);
        Assert.Equal(20, hero.Gear[0].RefineLevel);
        Assert.True(p.Ok);
    }

    [Fact]
    public void Player_data_time_is_when_the_profile_was_last_read()
    {
        var json = TestFixtures.Read("site_player.json");
        Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(1794820258001), SiteMapper.PlayerDataTime(json));
    }

    [Fact]
    public void Player_without_nickname_is_unreadable()
    {
        var node = JsonNode.Parse(TestFixtures.Read("site_player.json"))!.AsObject();
        node["nick_name"] = null;
        Assert.Null(SiteMapper.Player(node.ToJsonString()));
    }

    [Fact]
    public void Player_without_kingdom_is_unreadable()
    {
        var node = JsonNode.Parse(TestFixtures.Read("site_player.json"))!.AsObject();
        node.Remove("kid");
        Assert.Null(SiteMapper.Player(node.ToJsonString()));
    }

    [Theory]
    [InlineData("<html><body>Just a moment...</body></html>")]
    [InlineData("")]
    [InlineData("[]")]
    public void Non_json_or_wrong_shape_is_unreadable(string body)
    {
        Assert.Null(SiteMapper.Player(body));
        Assert.Null(SiteMapper.Alliance(body));
        Assert.Null(SiteMapper.KvkScores(body));
        Assert.Null(SiteMapper.SearchUid(body, "10101166"));
    }

    [Fact]
    public void Search_finds_the_uid_of_the_exact_governor_id()
    {
        Assert.Equal(2648884, SiteMapper.SearchUid(TestFixtures.Read("site_search.json"), "10101166"));
    }

    [Fact]
    public void Search_without_an_exact_governor_id_match_finds_nothing()
    {
        // The site's search matches names too ("clay19999999999"); only an exact fid counts.
        Assert.Null(SiteMapper.SearchUid(TestFixtures.Read("site_search_nomatch.json"), "999999999"));
    }

    [Fact]
    public void Alliance_fixture_maps_info_and_members()
    {
        var a = SiteMapper.Alliance(TestFixtures.Read("site_alliance.json"))!;

        Assert.Equal(1000027, a.Aid);
        Assert.Equal(1, a.Kid);
        Assert.Equal("KOR", a.Tag);
        Assert.Equal("KOR", a.Info!.Abbr);
        Assert.Equal("한국", a.Info.Name);
        Assert.Equal(44336593358, a.Info.Power);
        Assert.Equal(89, a.Info.Count);
        Assert.Equal(2012410, a.Info.LeaderUid);
        Assert.Equal(1, a.Info.PowerRank);
        Assert.Equal("/assets/icons/capital_icon_got_2.png", a.Info.FlagUrl);
        Assert.Equal(90, a.MemberCount);
        Assert.Equal(3, a.Members!.Count);
        var m = a.Members[0];
        Assert.Equal(10101166, m.GovernorId);
        Assert.Equal(2648884, m.Uid);
        Assert.Equal("ᴴᵃʳᵈ고잉", m.NickName);
        Assert.Equal(4, m.AllianceRank);
        Assert.Equal("R4", m.AllianceRankLabel);
        Assert.Equal(70, m.TownCenterLevel);
        Assert.True(a.Ok);
    }

    [Fact]
    public void Alliance_data_time_is_its_updated_at()
    {
        var json = TestFixtures.Read("site_alliance.json");
        Assert.Equal(1794834173, SiteMapper.AllianceDataTime(json)!.Value.ToUnixTimeSeconds());
    }

    [Fact]
    public void Alliance_without_abbr_is_unreadable()
    {
        var node = JsonNode.Parse(TestFixtures.Read("site_alliance.json"))!.AsObject();
        node["alliance"]!.AsObject().Remove("abbr");
        Assert.Null(SiteMapper.Alliance(node.ToJsonString()));
    }

    [Fact]
    public void Kvk_scores_fixture_maps_totals_and_days_in_the_api_wording()
    {
        var k = SiteMapper.KvkScores(TestFixtures.Read("site_kvk_scores.json"))!;

        Assert.Equal(23, k.Season);
        Assert.Equal("armament", k.Stage);
        Assert.Equal(1, k.Kingdom);
        Assert.Equal(118, k.Opponent);
        Assert.Equal(8455347533, k.Score);
        Assert.Equal(7423180696, k.OpponentScore);
        Assert.Equal(
            DateTimeOffset.Parse("2026-11-07T09:51:38.172104+00:00", System.Globalization.CultureInfo.InvariantCulture),
            k.UpdatedAt
        );
        Assert.Equal(5, k.Days!.Count);
        Assert.Equal("Ended", k.Days[0].Status);
        Assert.Equal("I", k.Days[0].Name);
        Assert.Equal("V", k.Days[4].Name);
        Assert.Equal(1760656160, k.Days[0].KingdomScore);
        Assert.Equal(1814996380, k.Days[0].OpponentScore);
        Assert.Equal(1793577600, k.Days[0].BeginTs);
    }

    [Theory]
    [InlineData("done", "Ended")]
    [InlineData("live", "In progress")]
    [InlineData("active", "In progress")]
    [InlineData("upcoming", "Upcoming")]
    [InlineData(null, "Upcoming")]
    public void Kvk_day_status_uses_the_api_words(string? site, string api)
    {
        Assert.Equal(api, SiteMapper.DayStatus(site));
    }

    [Fact]
    public void Kvk_scores_without_kingdom_is_unreadable()
    {
        var node = JsonNode.Parse(TestFixtures.Read("site_kvk_scores.json"))!.AsObject();
        node.Remove("kid");
        Assert.Null(SiteMapper.KvkScores(node.ToJsonString()));
    }
}

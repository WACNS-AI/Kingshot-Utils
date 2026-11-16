using System.Text.Json;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;

namespace Kingshot_Utils.Tests.MightPulse;

public class DtoDeserializationTests
{
    private static T Load<T>(string file)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", file);
        return JsonSerializer.Deserialize<T>(File.ReadAllText(path), MightPulseJson.Options)!;
    }

    [Fact]
    public void Player_fixture_deserializes_base_heroes_ranks_and_gear()
    {
        var p = Load<PlayerDto>("player_full.json");
        Assert.True(p.GovernorId > 0);
        Assert.False(string.IsNullOrEmpty(p.NickName));
        Assert.NotNull(p.Alliance?.Abbr);
        Assert.NotEmpty(p.Heroes!);
        Assert.NotNull(p.Ranks?.PowerRank);
        Assert.NotNull(p.GovGear);
        Assert.True(p.Ok);
        Assert.NotNull(p.CachedAt);
        Assert.NotNull(p.Power);
        Assert.NotEmpty(p.Heroes![0].Gear!);
        Assert.NotEmpty(p.Ranks!.Leaderboards!);
    }

    [Fact]
    public void Pending_fixture_sets_envelope_flags()
    {
        var p = Load<PlayerDto>("player_pending.json");
        Assert.True(p.Pending);
        Assert.Equal(5, p.RetryAfter);
        Assert.Null(p.Player);
    }

    [Fact]
    public void Batch_fixture_has_three_players()
    {
        var b = Load<PlayersBatchDto>("players_batch.json");
        Assert.Equal(3, b.Players!.Count);
        Assert.All(b.Players, p => Assert.False(string.IsNullOrEmpty(p.NickName)));
        Assert.Empty(b.NotFound!);
    }

    [Fact]
    public void Alliance_fixture_has_info_and_roster()
    {
        var a = Load<AllianceDto>("alliance_full.json");
        Assert.Equal("NAM", a.Info!.Abbr);
        Assert.Equal(1241, a.Kid);
        Assert.NotEmpty(a.Roster!);
        Assert.NotNull(a.Roster![0].AllianceRank);
        Assert.Equal(a.Members!.Count, a.Roster.Count);
    }

    [Fact]
    public void Kingdoms_page_fixture_deserializes()
    {
        var k = Load<KingdomPage>("kingdoms_page.json");
        Assert.Equal(24, k.Kingdoms!.Count);
        Assert.True(k.Pages > 1);
        Assert.NotNull(k.Kingdoms[0].Power);
        Assert.NotEmpty(k.Kingdoms[0].BoardTotals!);
    }

    [Fact]
    public void Kingdom_boards_fixture_deserializes_kingdom_and_26_boards()
    {
        var k = Load<KingdomDetailDto>("kingdom_boards.json");
        Assert.Equal(1241, k.Kingdom!.Kid);
        Assert.Equal(26, k.Boards!.Count);
        Assert.Equal("alliance_power", k.Boards[0].Key);
        Assert.NotEmpty(k.Boards[0].Rows!);
    }

    [Fact]
    public void Alliance_ranks_fixture_has_alliance_rows()
    {
        var r = Load<RanksDto>("ranks_alliance_power.json");
        var b = Assert.Single(r.Boards!);
        Assert.Equal("alliance", b.Kind);
        Assert.Equal("NAM", b.Rows![0].Abbr);
        Assert.True(b.Rows[0].Aid > 0);
        Assert.True(b.Rows[0].Score > 0);
        Assert.Equal(1, b.Rows[0].Rank);
    }

    [Fact]
    public void Personal_ranks_fixture_has_player_rows()
    {
        var r = Load<RanksDto>("ranks_personal_power.json");
        var row = r.Boards![0].Rows![0];
        Assert.Equal("ManOfSteel", row.NickName);
        Assert.True(row.GovernorId > 0);
        Assert.True(row.Uid > 0);
    }

    [Fact]
    public void Events_fixture_deserializes()
    {
        var e = Load<KingdomEventsDto>("events.json");
        Assert.Equal(21, e.Count);
        Assert.Equal(21, e.Categories!.Sum(c => c.Events!.Count));
        Assert.True(e.Categories![0].Events![0].BeginTs > 0);
    }

    [Fact]
    public void Kvk_fixture_deserializes()
    {
        var k = Load<KvkDto>("kvk.json");
        Assert.Equal(23, k.Season);
        Assert.Equal(1241, k.Kingdom!.Kid);
        Assert.Equal(1305, k.Opponent!.Kid);
    }

    [Fact]
    public void Kvk_scores_fixture_deserializes()
    {
        var s = Load<KvkScoresDto>("kvk_scores.json");
        Assert.Equal(1241, s.Kingdom);
        Assert.Equal(1305, s.Opponent);
        Assert.NotNull(s.Score);
        Assert.NotEmpty(s.Days!);
        Assert.Equal("Ended", s.Days![0].Status);
    }

    [Fact]
    public void Kvk_matchups_fixture_deserializes()
    {
        var m = Load<KvkMatchupsDto>("kvk_matchups.json");
        Assert.Equal(m.Count, m.Matchups!.Count);
        Assert.Equal(1, m.Matchups[0].Kingdom);
        Assert.Equal(118, m.Matchups[0].Opponent);
    }

    [Fact]
    public void Usage_fixture_deserializes()
    {
        var u = Load<UsageDto>("usage.json");
        Assert.True(u.Mighty);
        Assert.Equal(120, u.Minute!.Limit);
        Assert.Equal(10000, u.Daily!.Limit);
        Assert.NotNull(u.Daily.ResetsAt);
    }

    [Fact]
    public void Error_fixture_deserializes()
    {
        var e = Load<ApiErrorDto>("error_404.json");
        Assert.False(e.Ok);
        Assert.Equal("player_not_found", e.Error);
    }

    [Fact]
    public void Missing_stats_stay_null_not_zero()
    {
        var p = JsonSerializer.Deserialize<PlayerDto>("""{"ok":true,"player":{"governor_id":5}}""", MightPulseJson.Options)!;
        Assert.Null(p.Power);
        Assert.Null(p.Kills);
    }

    [Fact]
    public void Numbers_as_strings_are_accepted()
    {
        var p = JsonSerializer.Deserialize<PlayerDto>("""{"player":{"governor_id":"7","power":"123"}}""", MightPulseJson.Options)!;
        Assert.Equal(7, p.Player!.GovernorId);
        Assert.Equal(123, p.Power);
    }

    [Fact]
    public void LeaderboardCatalog_has_26_unique_slugs()
    {
        Assert.Equal(26, LeaderboardCatalog.All.Select(b => b.Slug).Distinct().Count());
        Assert.Equal(
            new[] { "alliance_power", "alliance_kills" },
            LeaderboardCatalog.All.Where(b => b.IsAllianceBoard).Select(b => b.Slug)
        );
    }

    [Fact]
    public void LeaderboardCatalog_matches_recorded_board_order()
    {
        var k = Load<KingdomDetailDto>("kingdom_boards.json");
        Assert.Equal(k.Boards!.Select(b => b.Key), LeaderboardCatalog.All.Select(b => b.Slug));
    }

    [Fact]
    public void PlayerIncludes_All_maps_to_query() => Assert.Equal("base,heroes,ranks,gov_gear", PlayerIncludes.All.ToQueryValue());

    [Fact]
    public void AllianceIncludes_map_to_query() =>
        Assert.Equal("info,roster", (AllianceIncludes.Info | AllianceIncludes.Roster).ToQueryValue());

    [Fact]
    public void Alliance_with_members_full_has_a_full_player_answer_per_member()
    {
        var a = Load<AllianceMembersDto>("alliance_members_full.json");
        Assert.Equal(1241, a.Kid);
        Assert.Equal("NAM", a.Tag);
        Assert.Equal("NAM", a.Info?.Abbr);
        Assert.Equal(3, a.Members?.Count);
        var m = a.Members![0];
        Assert.Equal(134423818, m.GovernorId);
        Assert.Equal("KungfuQwerty", m.Player?.NickName);
        Assert.NotEmpty(m.Heroes!);
        Assert.NotNull(m.Ranks);
        Assert.Equal(4, m.AllianceRank);
        Assert.Equal("R4", m.AllianceRankLabel);
        Assert.Equal(0, a.MembersPending);
    }
}

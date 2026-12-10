using Kingshot_Utils.Features;
using Kingshot_Utils.Features.Kingdoms;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.Paging;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.Options;

namespace Kingshot_Utils.Tests.Features;

public class KingdomServiceTests
{
    private static KingdomService Make(FakeMightPulseClient fake) => new(fake, Options.Create(new MightPulseOptions()));

    private static KingdomDetailDto Detail() => TestFixtures.Load<KingdomDetailDto>("kingdom_boards.json");

    private static RanksDto Personal() => TestFixtures.Load<RanksDto>("ranks_personal_power.json");

    [Fact]
    public void Concentration_is_top_n_sum_over_total()
    {
        var scores = Enumerable.Range(1, 30).Select(i => (long)(31 - i) * 10).ToList(); // 300, 290, ... 10
        var c = PowerConcentration.Compute(10_000, scores)!;

        Assert.Equal(300 / 10_000d, c.Top1, 10);
        Assert.Equal(scores.Take(10).Sum() / 10_000d, c.Top10, 10);
        Assert.Equal(scores.Take(20).Sum() / 10_000d, c.Top20, 10);
    }

    [Fact]
    public void Concentration_sorts_unordered_scores_and_copes_with_short_boards()
    {
        var c = PowerConcentration.Compute(1000, [100, 400, 200])!;

        Assert.Equal(0.4, c.Top1, 10);
        Assert.Equal(0.7, c.Top10, 10);
        Assert.Equal(0.7, c.Top20, 10);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0L)]
    [InlineData(-5L)]
    public void Concentration_is_null_without_a_usable_total(long? total) => Assert.Null(PowerConcentration.Compute(total, [10, 20]));

    [Fact]
    public void Concentration_is_null_without_scores()
    {
        Assert.Null(PowerConcentration.Compute(1000, null));
        Assert.Null(PowerConcentration.Compute(1000, []));
    }

    [Fact]
    public async Task List_forwards_the_page_and_maps_paging()
    {
        var fake = new FakeMightPulseClient();
        fake.Kingdoms.Returns(TestFixtures.Load<KingdomPage>("kingdoms_page.json"));

        var r = await Make(fake).ListAsync(new PageRequest(2, 24), default);

        Assert.Equal(MightPulseStatus.Ok, r.Status);
        Assert.Equal((2, 24), Assert.Single(fake.KingdomsRequests));
        Assert.Equal(109, r.Model!.Pages);
        Assert.Equal(2614, r.Model.Total);
        Assert.Equal(1, r.Model.Items[0].Kid);
        Assert.Null(r.Model.Items[0].Name);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    public async Task List_clamps_a_page_below_one(int page)
    {
        var fake = new FakeMightPulseClient();
        fake.Kingdoms.Returns(TestFixtures.Load<KingdomPage>("kingdoms_page.json"));

        await Make(fake).ListAsync(PageRequest.From(page, 24), default);

        Assert.Equal(1, fake.KingdomsRequests.Single().Page);
    }

    [Fact]
    public async Task Get_asks_for_boards_and_computes_concentration_from_total_power()
    {
        var fake = new FakeMightPulseClient();
        var detail = Detail();
        var ranks = Personal();
        fake.Kingdom.Returns(detail);
        fake.Ranks.Returns(ranks);

        var r = await Make(fake).GetAsync(1241, default);

        Assert.Equal((1241, true), Assert.Single(fake.KingdomRequests));
        // The power board comes in the same kingdom read, so no ranks call is made for the concentration.
        Assert.Equal(0, fake.Ranks.Calls);
        var k = r.Model!;
        Assert.Equal(1241, k.Kid);
        Assert.Equal(112926057630, k.Power);
        Assert.Equal(1032710717 / 112926057630d, k.Concentration!.Top1, 10);
        Assert.Equal(6622837328 / 112926057630d, k.Concentration.Top10, 10);
        Assert.Equal(0.9145, Math.Round(k.Concentration.Top1 * 100, 4));
        Assert.Equal(5.8648, Math.Round(k.Concentration.Top10 * 100, 4));
        Assert.Equal(9.8991, Math.Round(k.Concentration.Top20 * 100, 4));
        Assert.Equal(11178666179 / 112926057630d, k.Concentration.Top20, 10);
        Assert.Equal(detail.Kingdom!.BoardTotals!.Count, k.BoardTotals.Count);
    }

    [Fact]
    public async Task Get_hides_concentration_when_the_power_board_is_missing_from_the_read()
    {
        var fake = new FakeMightPulseClient();
        var detail = Detail();
        fake.Kingdom.Returns(detail with { Boards = detail.Boards!.Where(b => b.Key != "personal_power").ToList() });

        var r = await Make(fake).GetAsync(1241, default);

        Assert.Equal(MightPulseStatus.Ok, r.Status);
        Assert.NotNull(r.Model);
        Assert.Null(r.Model!.Concentration);
        Assert.Null(r.Model.Ring);
    }

    [Fact]
    public async Task Get_lists_the_top_alliances_and_players_from_the_kingdom_read()
    {
        var fake = new FakeMightPulseClient();
        fake.Kingdom.Returns(Detail());

        var r = await Make(fake).GetAsync(1241, default);

        var k = r.Model!;
        Assert.Equal(0, fake.Ranks.Calls);
        Assert.Equal(5, k.TopAlliances.Count);
        Assert.Equal(10, k.TopPlayers.Count);
        Assert.Equal(1, k.TopAlliances[0].Rank);
        Assert.Equal("NAM", k.TopAlliances[0].Tag);
        Assert.Equal("ManOfSteel", k.TopPlayers[0].Name);
        Assert.Equal("183828662", k.TopPlayers[0].GovernorId);
    }

    [Fact]
    public async Task Get_sums_the_composition_parts_and_names_the_missing_one()
    {
        var fake = new FakeMightPulseClient();
        var detail = Detail();
        fake.Kingdom.Returns(detail with { Kingdom = detail.Kingdom! with { PetPower = null } });

        var r = await Make(fake).GetAsync(1241, default);

        var k = r.Model!;
        Assert.Equal(new[] { "hero", "troop", "building", "research", "master" }, k.Composition.Select(p => p.Key));
        Assert.Equal(new[] { "pet" }, k.MissingParts);
        Assert.Equal(k.Composition.Sum(p => p.Share), 1d, 10);
        Assert.Equal(k.Composition.Sum(p => p.Value), k.CompositionTotal);
    }

    [Fact]
    public async Task Get_has_no_verdicts_or_opponent_or_divisions_without_their_sources()
    {
        var fake = new FakeMightPulseClient();
        fake.Kingdom.Returns(Detail());

        var r = await Make(fake).GetAsync(1241, default);

        var k = r.Model!;
        Assert.Empty(k.Verdicts);
        Assert.Null(k.Opponent);
        Assert.Empty(k.Divisions);
        Assert.Equal(0, k.DivisionsCounted);
    }

    [Fact]
    public async Task Get_hides_concentration_when_total_power_is_missing()
    {
        var fake = new FakeMightPulseClient();
        var detail = Detail();
        fake.Kingdom.Returns(detail with { Kingdom = detail.Kingdom! with { Power = null } });
        fake.Ranks.Returns(Personal());

        var r = await Make(fake).GetAsync(1241, default);

        Assert.Null(r.Model!.Concentration);
    }

    [Fact]
    public async Task Get_returns_not_found_and_skips_ranks_when_the_kingdom_is_missing()
    {
        var fake = new FakeMightPulseClient();
        fake.Kingdom.Returns(MightPulseStatus.NotFound);

        var r = await Make(fake).GetAsync(9999, default);

        Assert.Equal(MightPulseStatus.NotFound, r.Status);
        Assert.Equal(0, fake.Ranks.Calls);
    }

    [Fact]
    public async Task Ok_body_without_a_kingdom_is_not_found()
    {
        var fake = new FakeMightPulseClient();
        fake.Kingdom.Returns(new KingdomDetailDto { Ok = true, Kid = 5 });

        var r = await Make(fake).GetAsync(5, default);

        Assert.Equal(MightPulseStatus.NotFound, r.Status);
    }

    [Fact]
    public async Task Unknown_slug_is_invalid_without_an_api_call()
    {
        var fake = new FakeMightPulseClient();

        var r = await Make(fake).GetBoardAsync(1241, "not_a_board", default);

        Assert.Equal(MightPulseStatus.InvalidRequest, r.Status);
        Assert.Null(r.Model);
        Assert.Equal(0, fake.TotalCalls);
    }

    [Fact]
    public async Task Alliance_board_maps_rows_with_tags_and_flags()
    {
        var fake = new FakeMightPulseClient();
        fake.Ranks.Returns(TestFixtures.Load<RanksDto>("ranks_alliance_power.json"));

        var r = await Make(fake).GetBoardAsync(1241, "alliance_power", default);

        Assert.Equal((1241, "alliance_power", 100), Assert.Single(fake.RanksRequests));
        var b = r.Model!;
        Assert.True(b.IsAllianceBoard);
        Assert.Equal("NAM", b.Rows[0].Tag);
        Assert.Equal("NewAgeMonarchs", b.Rows[0].Name);
        Assert.Equal(31713069363, b.Rows[0].Score);
        Assert.StartsWith("https://api.mightpulse.com/assets/icons/", b.Rows[0].FlagUrl);
        Assert.InRange(b.Rows[0].ColourIndex, 1, 7);
        Assert.NotNull(b.CapturedAt);
    }

    [Fact]
    public async Task Player_board_maps_governor_rows()
    {
        var fake = new FakeMightPulseClient();
        fake.Ranks.Returns(Personal());

        var r = await Make(fake).GetBoardAsync(1241, "personal_power", default);

        var b = r.Model!;
        Assert.False(b.IsAllianceBoard);
        Assert.Equal("183828662", b.Rows[0].GovernorId);
        Assert.Equal("ManOfSteel", b.Rows[0].Name);
        Assert.Equal("ULU", b.Rows[0].Tag);
    }

    [Fact]
    public async Task Board_missing_from_the_response_is_not_found()
    {
        var fake = new FakeMightPulseClient();
        fake.Ranks.Returns(new RanksDto { Ok = true, Kid = 1241 });

        var r = await Make(fake).GetBoardAsync(1241, "kills", default);

        Assert.Equal(MightPulseStatus.NotFound, r.Status);
    }
}

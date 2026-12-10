using Kingshot_Utils.Features.Insights;
using Kingshot_Utils.Features.Kingdoms;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Tests.Features;

/// <summary>The kingdom page's pure helpers: composition, the ring share and verdict text. No database.</summary>
public class KingdomPageMathTests
{
    private static readonly IReadOnlyList<string> AllParts = ["hero", "troop", "building", "research", "pet", "master"];

    [Fact]
    public void Composition_shares_are_of_the_parts_sum_not_the_kingdom_total()
    {
        var k = new KingdomDto { HeroPower = 100, TroopPower = 300, BuildingPower = 0, ResearchPower = 100, PetPower = 100, MasterPower = 400 };

        var r = PowerComposition.Build(k, AllParts);

        Assert.Equal(1000, r.Total);
        Assert.Empty(r.Missing);
        Assert.Equal(0.1, r.Parts[0].Share, 10);
        Assert.Equal(0.3, r.Parts[1].Share, 10);
        Assert.Equal(0d, r.Parts[2].Share, 10);
        Assert.Equal(0.4, r.Parts[5].Share, 10);
    }

    [Fact]
    public void A_missing_part_is_named_and_left_out_not_shown_as_zero()
    {
        var k = new KingdomDto { HeroPower = 100, TroopPower = 100, PetPower = null };

        var r = PowerComposition.Build(k, AllParts);

        Assert.DoesNotContain(r.Parts, p => p.Key == "pet");
        Assert.Contains("pet", r.Missing);
        Assert.Equal(200, r.Total);
    }

    [Fact]
    public void No_parts_with_a_value_gives_an_empty_bar()
    {
        var r = PowerComposition.Build(new KingdomDto(), AllParts);

        Assert.Empty(r.Parts);
        Assert.Equal(0, r.Total);
        Assert.Equal(6, r.Missing.Count);
    }

    [Fact]
    public void Unknown_part_keys_count_as_missing_and_repeats_are_read_once()
    {
        var k = new KingdomDto { HeroPower = 50 };

        var r = PowerComposition.Build(k, ["hero", "hero", "nope"]);

        Assert.Single(r.Parts);
        Assert.Equal(new[] { "nope" }, r.Missing);
    }

    [Fact]
    public void The_default_part_list_is_the_six_parts_in_order()
    {
        Assert.Equal(AllParts, KingdomSettings.CompositionParts.DefaultOf());
    }

    [Theory]
    [InlineData(10)]
    [InlineData(1)]
    public void Top_share_takes_any_n_not_only_a_cut_off(int top)
    {
        var scores = Enumerable.Range(1, 30).Select(i => (long)(31 - i) * 10).ToList();

        var share = PowerConcentration.TopShare(10_000, scores, top);

        Assert.Equal(scores.Take(top).Sum() / 10_000d, share!.Value, 10);
    }

    [Fact]
    public void Top_share_is_null_without_a_total_or_scores_and_is_capped_at_one()
    {
        Assert.Null(PowerConcentration.TopShare(null, [1], 1));
        Assert.Null(PowerConcentration.TopShare(0, [1], 1));
        Assert.Null(PowerConcentration.TopShare(100, [], 10));
        Assert.Equal(1d, PowerConcentration.TopShare(100, [900], 1));
    }

    [Fact]
    public void Verdict_text_fills_named_arguments_and_skips_missing_resources()
    {
        var verdict = VerdictFactory.Create("growth", VerdictSeverity.Good, "Insight.Trend.Surging", new Dictionary<string, object?> { ["pct"] = 4.5d }, 80);
        var resources = new Dictionary<string, string> { ["Insight.Trend.Surging"] = "Surging: +{pct}% a week" };

        Assert.Equal("Surging: +4.5% a week", KingdomVerdictText.Render(verdict, key => resources.GetValueOrDefault(key)));

        var missing = VerdictFactory.Create("growth", VerdictSeverity.Good, "Insight.Nope", new Dictionary<string, object?>(), 80);
        Assert.Null(KingdomVerdictText.Render(missing, _ => null));
    }
}

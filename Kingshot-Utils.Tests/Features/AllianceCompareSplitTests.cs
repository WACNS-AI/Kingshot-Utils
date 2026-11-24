using Kingshot_Utils.Features.Alliances;

namespace Kingshot_Utils.Tests.Features;

public class AllianceCompareSplitTests
{
    /// <summary>A side whose roster holds the given powers (no powers at all when called with none).</summary>
    private static AllianceDetailsVm Side(string tag, params long?[] powers) =>
        new()
        {
            Kid = 1241,
            Tag = tag,
            Roster = powers.Select((p, i) => new AllianceMemberVm((1000 + i).ToString(), "m" + i, p, 20, null, 1, "R1", null)).ToList(),
        };

    [Fact]
    public void Split_is_share_of_combined_power()
    {
        var vm = AllianceCompare.Build(Side("AAA", 300), Side("BBB", 100));

        Assert.Equal(75.0, vm.SplitPercentForA);
    }

    [Fact]
    public void Split_is_null_when_a_total_is_unknown_or_zero()
    {
        Assert.Null(AllianceCompare.Build(Side("AAA", (long?)null), Side("BBB", 100)).SplitPercentForA);
        Assert.Null(AllianceCompare.Build(Side("AAA", 300), Side("BBB", 0)).SplitPercentForA);
        Assert.Null(AllianceCompare.Build(Side("AAA", 300), Side("BBB")).SplitPercentForA);
    }
}

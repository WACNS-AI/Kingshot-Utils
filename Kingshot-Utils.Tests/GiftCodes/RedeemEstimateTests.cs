using Kingshot_Utils.GiftCodes.Redeem;

namespace Kingshot_Utils.Tests.GiftCodes;

public class RedeemEstimateTests
{
    [Fact]
    public void Calls_per_minute_is_the_lower_of_exits_and_parallel_calls()
    {
        Assert.Equal(192, RedeemEstimate.CallsPerMinute(598, 30, 16, null));
        Assert.Equal(480, RedeemEstimate.CallsPerMinute(598, 30, 16, 2.0));
        Assert.Equal(60, RedeemEstimate.CallsPerMinute(2, 30, 16, 5)); // exits are the limit
        Assert.Equal(30, RedeemEstimate.CallsPerMinute(0, 30, 16, 5)); // ready exits floored at 1
        Assert.Equal(600, RedeemEstimate.CallsPerMinute(10, 60, 200, 5)); // parallel clamps to 64: min(600, 768)
        Assert.Equal(192, RedeemEstimate.CallsPerMinute(598, 30, 16, 0)); // zero average falls back to 5
    }

    [Fact]
    public void Minutes_round_up_and_zero_work_takes_none()
    {
        Assert.Equal(2, RedeemEstimate.Minutes(262, 192));
        Assert.Equal(0, RedeemEstimate.Minutes(0, 192));
        Assert.Equal(1, RedeemEstimate.Minutes(1, 1000));
    }
}

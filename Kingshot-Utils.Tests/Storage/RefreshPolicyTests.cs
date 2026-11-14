using Kingshot_Utils.MightPulse.Storage;

namespace Kingshot_Utils.Tests.Storage;

public class RefreshPolicyTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 13, 12, 0, 0, TimeSpan.Zero);
    private static readonly PlanLimits Free = new(30, 20);
    private static readonly PlanLimits Supporter = new(5, 100);

    private static RefreshDecision Decide(
        DateTimeOffset? dataTime,
        PlanLimits limits,
        int inLastHour = 0,
        bool owner = false,
        bool featureAllowed = true,
        bool keyAvailable = true
    ) => RefreshPolicy.Decide(Now, dataTime, limits, inLastHour, owner, featureAllowed, keyAvailable);

    [Fact]
    public void Free_plan_with_ten_minute_old_data_must_wait_twenty_minutes()
    {
        var d = Decide(Now.AddMinutes(-10), Free);
        Assert.False(d.Allowed);
        Assert.Equal(RefreshBlock.TooSoon, d.Reason);
        Assert.Equal(TimeSpan.FromMinutes(20), d.Wait);
    }

    [Fact]
    public void Supporter_with_ten_minute_old_data_is_allowed()
    {
        var d = Decide(Now.AddMinutes(-10), Supporter);
        Assert.True(d.Allowed);
        Assert.Null(d.Reason);
        Assert.Null(d.Wait);
    }

    [Fact]
    public void Owner_is_allowed_with_brand_new_data()
    {
        Assert.True(Decide(Now, Free, owner: true).Allowed);
    }

    [Fact]
    public void Owner_still_needs_an_api_key()
    {
        var d = Decide(Now.AddHours(-5), Free, owner: true, keyAvailable: false);
        Assert.False(d.Allowed);
        Assert.Equal(RefreshBlock.NoApiKeyAvailable, d.Reason);
    }

    [Fact]
    public void Free_plan_at_the_hourly_cap_is_blocked()
    {
        var d = Decide(Now.AddHours(-5), Free, inLastHour: 20);
        Assert.Equal(RefreshBlock.HourlyCapReached, d.Reason);
        Assert.True(Decide(Now.AddHours(-5), Free, inLastHour: 19).Allowed);
    }

    [Fact]
    public void Feature_not_allowed_is_not_allowed()
    {
        var d = Decide(Now.AddHours(-5), Free, featureAllowed: false);
        Assert.Equal(RefreshBlock.NotAllowed, d.Reason);
    }

    [Fact]
    public void Null_data_time_is_always_old_enough()
    {
        Assert.True(Decide(null, Free).Allowed);
    }

    [Fact]
    public void No_key_is_reported_before_every_other_reason()
    {
        var d = Decide(Now, Free, inLastHour: 99, featureAllowed: false, keyAvailable: false);
        Assert.Equal(RefreshBlock.NoApiKeyAvailable, d.Reason);
    }

    [Fact]
    public void Not_allowed_wins_over_cap_and_age()
    {
        Assert.Equal(RefreshBlock.NotAllowed, Decide(Now, Free, inLastHour: 99, featureAllowed: false).Reason);
        Assert.Equal(RefreshBlock.HourlyCapReached, Decide(Now, Free, inLastHour: 99).Reason);
    }

    [Fact]
    public void Exactly_min_age_old_is_allowed()
    {
        Assert.True(Decide(Now.AddMinutes(-30), Free).Allowed);
    }
}

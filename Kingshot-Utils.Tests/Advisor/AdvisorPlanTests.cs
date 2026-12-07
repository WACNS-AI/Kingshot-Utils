using Kingshot_Utils.Features.Advisor;

namespace Kingshot_Utils.Tests.Advisor;

public sealed class AdvisorPlanTests
{
    [Fact]
    public void RecalculatesPrerequisitesAndSubtractsAvailableResources()
    {
        var account = new AdvisorAccount { TownCenter = 25, Embassy = 25, Range = 24, Bread = 90_000_000 };
        var plan = AdvisorPlan.Build(account, DateTimeOffset.UtcNow, SeededAdvisorData.Value);
        Assert.True(plan.Steps.Single(s => s.Label == "Embassy 25").Done);
        Assert.False(plan.Steps.Single(s => s.Label == "Range 25").Done);
        Assert.Equal(10_000_000L, plan.Shortfalls[0].Amount);
        Assert.Null(plan.Shortfalls[1].Amount);
    }

    [Fact]
    public void UsesUtcEventDatesAndOnlyDisplaysAnUnexpiredStage()
    {
        var start = new DateTimeOffset(2026, 11, 30, 0, 0, 0, TimeSpan.Zero);
        var account = new AdvisorAccount { EventStartUtc = start.UtcDateTime, EventName = "Kingdom of Power", IsKvkPrep = true };
        Assert.Contains("Construction", AdvisorPlan.Build(account, start, SeededAdvisorData.Value).EventAction);
        Assert.Contains("Troop", AdvisorPlan.Build(account, start.AddDays(3), SeededAdvisorData.Value).EventAction);
        Assert.Null(AdvisorPlan.Build(account, start.AddDays(5), SeededAdvisorData.Value).EventAction);
    }
}

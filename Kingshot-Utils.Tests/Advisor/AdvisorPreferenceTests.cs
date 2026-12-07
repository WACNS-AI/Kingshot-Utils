using System.Text.Json;
using Kingshot_Utils.Features.Advisor;

namespace Kingshot_Utils.Tests.Advisor;

public sealed class AdvisorPreferenceTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 27, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void OlderAccountsDefaultToBalanced()
    {
        var account = JsonSerializer.Deserialize<AdvisorAccount>("""{"TownCenter":24}""")!;
        Assert.Equal(AdvisorPriority.Balanced, account.Priority);
        Assert.Equal(48, account.EventPlanningHours);
    }

    [Fact]
    public void BalancedKeepsBuildingWhileEventRewardsPrioritizesTheScoringWindow()
    {
        var account = new AdvisorAccount
        {
            TownCenter = 24, Range = 23, BuilderAvailable = true,
            EventStartUtc = Now.AddHours(-1).UtcDateTime, EventEndUtc = Now.AddHours(8).UtcDateTime,
            EventConfirmed = true, ScoringActivity = AdvisorActivity.Training,
        };
        account.Troops[0].Infantry = 30;
        account.TrainingMinutes = 60;
        account.TrainingReserveMinutes = 40;

        Assert.Contains("Range 24", AdvisorPlan.Build(account, Now, SeededAdvisorData.Value).NextAction);
        account.Priority = AdvisorPriority.EventRewards;
        var plan = AdvisorPlan.Build(account, Now, SeededAdvisorData.Value);
        Assert.Contains("promotions", plan.NextAction);
        Assert.Contains("20 minutes", plan.NextAction);
        Assert.Contains("Range 24", plan.FollowUp);
    }

    [Fact]
    public void KvkUsesConfirmedPrepAndIgnoresUnrelatedEvents()
    {
        var account = new AdvisorAccount
        {
            TownCenter = 24, Range = 23, BuilderAvailable = true, Priority = AdvisorPriority.KvkReadiness,
            EventStartUtc = Now.AddHours(5).UtcDateTime, EventEndUtc = Now.AddDays(1).UtcDateTime,
            EventConfirmed = true,
        };

        Assert.Contains("Range 24", AdvisorPlan.Build(account, Now, SeededAdvisorData.Value).NextAction);
        account.IsKvkPrep = true;
        Assert.Contains("KvK", AdvisorPlan.Build(account, Now, SeededAdvisorData.Value).NextAction);
    }

    [Fact]
    public void UnconfirmedEventsPromptVerificationBeforeSpending()
    {
        var account = new AdvisorAccount
        {
            Priority = AdvisorPriority.EventRewards, ScoringActivity = AdvisorActivity.Building,
            EventStartUtc = Now.AddHours(-1).UtcDateTime,
        };
        Assert.Contains("Confirm", AdvisorPlan.Build(account, Now, SeededAdvisorData.Value).NextAction);
        account.Priority = AdvisorPriority.Progression;
        Assert.Contains("Town Center level", AdvisorPlan.Build(account, Now, SeededAdvisorData.Value).NextAction);
    }
}

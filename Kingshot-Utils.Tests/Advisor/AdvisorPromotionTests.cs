using Kingshot_Utils.Features.Advisor;

namespace Kingshot_Utils.Tests.Advisor;

public sealed class AdvisorPromotionTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 27, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void FindsThePointsGapAndTheSpeedupsNeededAfterReserves()
    {
        var account = Example();
        var result = AdvisorPromotionPlan.Calculate(account, Now)!;
        Assert.Equal(900, result.Points);
        Assert.Equal(89, result.MinimumTroops);
        Assert.Equal(0, result.PointsRemaining);
        Assert.Equal(15, result.SpeedupMinutes);
        Assert.True(result.CanReachTarget);

        account.TrainingReserveMinutes = 26;
        Assert.False(AdvisorPromotionPlan.Calculate(account, Now)!.CanReachTarget);
    }

    [Fact]
    public void AnAlreadyReachedRewardDoesNotTriggerSpending()
    {
        var account = Example();
        account.Promotion!.CurrentPoints = 2_000;
        Assert.False(AdvisorPromotionPlan.Calculate(account, Now)!.CanReachTarget);
    }

    [Fact]
    public void UnknownStockOrUnconfirmedScoringPreventsRecommendation()
    {
        var account = Example();
        account.ArcherHealth = 13;
        account.Wood = null;
        Assert.False(AdvisorPromotionPlan.Calculate(account, Now)!.CanReachTarget);

        account.Wood = 1_000;
        account.Promotion!.ScoringConfirmed = false;
        Assert.False(AdvisorPromotionPlan.Calculate(account, Now)!.CanReachTarget);
    }

    [Fact]
    public void AFeasibleBatchOnlyMovesAheadOfProgressionDuringTheStage()
    {
        var account = Example();
        account.Priority = AdvisorPriority.EventRewards;
        Assert.StartsWith("Promote 100 archers", AdvisorPlan.Build(account, Now, SeededAdvisorData.Value).NextAction);
        Assert.DoesNotContain("Promote 100 archers", AdvisorPlan.Build(account, Now.AddMinutes(-30), SeededAdvisorData.Value).NextAction);
        account.Priority = AdvisorPriority.Balanced;
        Assert.DoesNotContain("Promote 100 archers", AdvisorPlan.Build(account, Now, SeededAdvisorData.Value).NextAction);
    }

    private static AdvisorAccount Example()
    {
        var account = new AdvisorAccount
        {
            TownCenter = 25, Range = 24, Bread = 1_000, Wood = 1_000, Stone = 1_000, Iron = 1_000,
            TrainingMinutes = 40, TrainingReserveMinutes = 25,
            Promotion = new AdvisorPromotionInput
            {
                TroopType = AdvisorTroopType.Archers, SourceTier = 7, TargetTier = 8, Count = 100,
                Bread = 100, Wood = 200, Stone = 0, Iron = 0, DurationMinutes = 74, PointsPerTroop = 9,
                CurrentPoints = 1_200, TargetPoints = 2_000, ScoringConfirmed = true,
                StartsUtc = Now.AddMinutes(-20).UtcDateTime, EndsUtc = Now.AddMinutes(60).UtcDateTime,
            },
        };
        account.Troops[6].Archers = 200;
        return account;
    }
}

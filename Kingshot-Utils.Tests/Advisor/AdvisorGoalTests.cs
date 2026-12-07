using Kingshot_Utils.Features.Advisor;

namespace Kingshot_Utils.Tests.Advisor;

public sealed class AdvisorGoalTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 27, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void T9ArchersRequiresRange25BeforeTownCenter26AndRange26After()
    {
        var account = Account();
        var plan = AdvisorGoalPlan.Build(account, Now, SeededAdvisorData.Value)!;
        Assert.Equal(["Embassy 25", "Range 25", "Town Center 26", "Range 26"], plan.Stages.Select(stage => stage.Label));
        Assert.Equal(16_000_000, plan.Shortfalls[0].Amount);
        Assert.Contains("after", plan.DeadlineStatus);
    }

    [Fact]
    public void TwoBuildersFinishEarlierWithoutSkippingDependencies()
    {
        var account = Account();
        var sequential = AdvisorGoalPlan.Build(account, Now, SeededAdvisorData.Value)!;
        account.UpgradeGoal!.Builders = 2;
        var parallel = AdvisorGoalPlan.Build(account, Now, SeededAdvisorData.Value)!;
        Assert.True(parallel.Finish < sequential.Finish);
        Assert.Equal(Now, parallel.Stages[0].Starts);
        Assert.Equal(Now, parallel.Stages[1].Starts);
        Assert.True(parallel.Stages[2].Starts >= parallel.Stages[0].Ends);
        Assert.True(parallel.Stages[2].Starts >= parallel.Stages[1].Ends);
    }

    [Fact]
    public void ActiveTownCenterUsesItsFinishAndDoesNotChargeTheBuildAgain()
    {
        var account = Account();
        account.TownCenter = 24;
        account.Embassy = 24;
        account.Barracks = 24;
        account.UpgradeTarget = 25;
        account.UpgradeEndsUtc = Now.AddHours(10).UtcDateTime;
        var plan = AdvisorGoalPlan.Build(account, Now, SeededAdvisorData.Value)!;
        Assert.True(plan.Stages[0].InProgress);
        Assert.Equal(Now.AddHours(10), plan.Stages[0].Ends);
        Assert.Equal(16_000_000, plan.Shortfalls[0].Amount);
        account.UpgradeEndsUtc = null;
        Assert.Null(AdvisorGoalPlan.Build(account, Now, SeededAdvisorData.Value)!.Finish);
    }

    [Fact]
    public void T10RouteUsesTheTownCenterPrerequisiteRotation()
    {
        var account = Account();
        account.TownCenter = 26;
        account.Embassy = 26;
        account.Range = 26;
        account.Barracks = 26;
        account.Stable = 25;
        account.Academy = 26;
        account.UpgradeGoal!.Target = AdvisorGoalTarget.T10;
        var plan = AdvisorGoalPlan.Build(account, Now, SeededAdvisorData.Value)!;
        Assert.Contains("Stable 26", plan.Stages.Select(stage => stage.Label));
        Assert.Contains("Academy 27", plan.Stages.Select(stage => stage.Label));
        Assert.Contains("Barracks 28", plan.Stages.Select(stage => stage.Label));
        Assert.Equal("Range 30", plan.Stages.Last().Label);
    }

    [Fact]
    public void OccupiedBuilderWithoutAUsableTimerBlocksAnUnrelatedGoalEstimate()
    {
        var account = Account();
        account.TownCenter = 26;
        account.Barracks = 25;
        account.UpgradeTarget = 27;
        account.UpgradeGoal!.TroopType = AdvisorTroopType.Infantry;

        var plan = AdvisorGoalPlan.Build(account, Now, SeededAdvisorData.Value)!;
        Assert.Null(plan.Finish);
        Assert.Null(Assert.Single(plan.Stages).Starts);

        account.UpgradeEndsUtc = Now.AddHours(4).UtcDateTime;
        plan = AdvisorGoalPlan.Build(account, Now, SeededAdvisorData.Value)!;
        Assert.Equal(Now.AddHours(4), Assert.Single(plan.Stages).Starts);
    }

    private static AdvisorAccount Account() => new()
    {
        TownCenter = 25,
        Embassy = 24,
        Range = 24,
        Bread = 0,
        Wood = 0,
        Stone = 0,
        Iron = 0,
        Goal = "Test",
        UpgradeGoal = new AdvisorGoalInput { Target = AdvisorGoalTarget.T9, TroopType = AdvisorTroopType.Archers,
            DeadlineUtc = Now.AddDays(1).UtcDateTime },
    };
}

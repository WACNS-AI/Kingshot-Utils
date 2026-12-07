using Kingshot_Utils.Features.Advisor;
using Kingshot_Utils.GameData;

namespace Kingshot_Utils.Tests.Advisor;

public sealed class AdvisorGameDataTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 27, 12, 0, 0, TimeSpan.Zero);

    private static AdvisorGameData Without(Func<GameRowDraft, bool> drop)
    {
        var tables = new AdvisorGameTableSeeds().Seeds()
            .Select(d => new GameTableDraft(d.Slug, d.Names, d.Descriptions, d.Columns, d.SourceText, d.SourceUrl, d.CheckedOn, d.LicenseNote, d.SortOrder, d.Rows.Where(r => !drop(r)).ToList()).ToTable())
            .ToList();
        return SeededAdvisorData.From(tables);
    }

    [Fact]
    public void TheTownCenterRangeComesFromTheTable()
    {
        Assert.Equal(24, SeededAdvisorData.Value.TownCenterFloor());
        Assert.Equal(30, SeededAdvisorData.Value.TownCenterCeiling());
        Assert.Null(AdvisorGameData.Empty.TownCenterFloor());
    }

    [Fact]
    public void ARowTheOwnerRemovedReadsAsNoDataNotAsZero()
    {
        var data = Without(r => r.RowKey == "townCenter:26");
        Assert.Null(data.Cost(AdvisorBuilding.TownCenter, 26));
        Assert.NotNull(data.Cost(AdvisorBuilding.TownCenter, 27));
    }

    [Fact]
    public void WithoutTheTownCenter26RowTheChecklistHidesTheGapAndSaysThereIsNoCostData()
    {
        var account = new AdvisorAccount { TownCenter = 25, Embassy = 25, Range = 25, Bread = 1 };
        var plan = AdvisorPlan.Build(account, Now, Without(r => r.RowKey == "townCenter:26"));
        Assert.Empty(plan.Shortfalls);
        Assert.Contains("No cost data", plan.NextAction);
        Assert.NotEmpty(AdvisorPlan.Build(account, Now, SeededAdvisorData.Value).Shortfalls);
    }

    [Fact]
    public void AGoalWithAMissingCostRowSaysSoInsteadOfPlanningWithAGuess()
    {
        var account = new AdvisorAccount
        {
            TownCenter = 25, Embassy = 25, Barracks = 25, Range = 25, Stable = 25, Academy = 25,
            UpgradeGoal = new AdvisorGoalInput { Target = AdvisorGoalTarget.TownCenter26 },
        };
        var plan = AdvisorGoalPlan.Build(account, Now, Without(r => r.RowKey == "townCenter:26"))!;
        Assert.Contains("No cost data", plan.Advice);
        Assert.Empty(plan.Stages);
        Assert.NotEmpty(AdvisorGoalPlan.Build(account, Now, SeededAdvisorData.Value)!.Stages);
    }

    [Fact]
    public void WithNoTablesAtAllTheAdvisorStillRenders()
    {
        var account = new AdvisorAccount { TownCenter = 25, UpgradeGoal = new AdvisorGoalInput { Target = AdvisorGoalTarget.TownCenter30 }, IsKvkPrep = true, EventStartUtc = Now.UtcDateTime };
        Assert.Contains("No cost data", AdvisorGoalPlan.Build(account, Now, AdvisorGameData.Empty)!.Advice);
        Assert.NotNull(AdvisorPlan.Build(account, Now, AdvisorGameData.Empty));
    }

    [Fact]
    public void AKvkDayTheOwnerRenamedChangesTheAdvice()
    {
        var data = Without(r => r.RowKey == "day:5");
        Assert.Equal(4, data.KvkDays.Count);
        var start = new DateTimeOffset(2026, 11, 30, 0, 0, 0, TimeSpan.Zero);
        var account = new AdvisorAccount { EventStartUtc = start.UtcDateTime, IsKvkPrep = true, EventName = "KvK" };
        Assert.Null(AdvisorPlan.Build(account, start.AddDays(4), data).EventAction);
        Assert.NotNull(AdvisorPlan.Build(account, start.AddDays(4), SeededAdvisorData.Value).EventAction);
    }
}

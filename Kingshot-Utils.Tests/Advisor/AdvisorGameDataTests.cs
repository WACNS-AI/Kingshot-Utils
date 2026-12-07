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
    public void ARemovedKvkDayLosesOnlyItsOwnAdviceAndTheOtherDaysKeepTheirs()
    {
        var data = Without(r => r.RowKey == "day:2");
        Assert.Equal(5, data.KvkWindowDays);
        Assert.Null(data.KvkDay(2));
        Assert.Equal(AdvisorActivity.HeroesAndPets, data.KvkDay(3)!.Activity); // not renumbered into day 2
        var start = new DateTimeOffset(2026, 11, 30, 0, 0, 0, TimeSpan.Zero);
        var account = new AdvisorAccount { EventStartUtc = start.UtcDateTime, IsKvkPrep = true, EventName = "KvK" };
        Assert.Null(AdvisorPlan.Build(account, start.AddDays(1), data).EventAction); // day 2: no row
        Assert.Contains("Heroes", AdvisorPlan.Build(account, start.AddDays(2), data).EventAction); // day 3 unchanged
        Assert.Contains("Troop", AdvisorPlan.Build(account, start.AddDays(3), data).EventAction);
        Assert.NotNull(AdvisorPlan.Build(account, start.AddDays(4), data).EventAction); // day 5 still inside the window
    }

    [Fact]
    public void TheWindowLengthIsTheSettingNotTheRowCount()
    {
        var tables = new AdvisorGameTableSeeds().Seeds().Select(d => d.ToTable()).ToList();
        var data = AdvisorGameData.FromTables(null, null, tables.Single(t => t.Slug == GameTables.KvkPrepDays), kvkWindowDays: 3);
        var start = new DateTimeOffset(2026, 11, 30, 0, 0, 0, TimeSpan.Zero);
        var account = new AdvisorAccount { EventStartUtc = start.UtcDateTime, IsKvkPrep = true, EventName = "KvK" };
        Assert.NotNull(AdvisorPlan.Build(account, start.AddDays(2), data).EventAction);
        Assert.Null(AdvisorPlan.Build(account, start.AddDays(3), data).EventAction);
    }

    [Fact]
    public void ATownCenter26RowWithNoResourceFieldsIsUnknownNotFree()
    {
        var tables = new AdvisorGameTableSeeds().Seeds().Select(d => d.ToTable()).ToList();
        var costs = tables.Single(t => t.Slug == GameTables.BuildingCosts);
        var bare = costs with
        {
            Rows = costs.Rows.Select(r => r.RowKey == "townCenter:26"
                ? r with { Data = r.Data.Where(kv => kv.Key is "building" or "level" or "seconds").ToDictionary(kv => kv.Key, kv => kv.Value) }
                : r).ToList(),
        };
        var data = AdvisorGameData.FromTables(bare, tables.Single(t => t.Slug == GameTables.TownCenterPrerequisites), null);
        Assert.Null(data.Cost(AdvisorBuilding.TownCenter, 26)!.Bread);

        var account = new AdvisorAccount { TownCenter = 25, Embassy = 25, Range = 25, Bread = 1, Wood = 1, Stone = 1, Iron = 1 };
        var plan = AdvisorPlan.Build(account, Now, data);
        Assert.Empty(plan.Shortfalls);
        Assert.Contains("No cost data", plan.NextAction);
        Assert.DoesNotContain("Ready", plan.NextAction);

        account.UpgradeGoal = new AdvisorGoalInput { Target = AdvisorGoalTarget.TownCenter26 };
        var goal = AdvisorGoalPlan.Build(account, Now, data)!;
        Assert.Contains("No cost data", goal.Advice);
        Assert.Empty(goal.Shortfalls);
    }
}

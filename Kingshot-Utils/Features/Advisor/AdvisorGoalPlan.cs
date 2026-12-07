using System.ComponentModel.DataAnnotations;

namespace Kingshot_Utils.Features.Advisor;

public enum AdvisorGoalTarget
{
    [Display(Name = "No upgrade goal")]
    None,
    [Display(Name = "Tier 9 troops")]
    T9,
    [Display(Name = "Tier 10 troops")]
    T10,
    [Display(Name = "Town Center 26")]
    TownCenter26,
    [Display(Name = "Town Center 30")]
    TownCenter30,
}

public sealed class AdvisorGoalInput
{
    [EnumDataType(typeof(AdvisorGoalTarget))] public AdvisorGoalTarget Target { get; set; }
    [EnumDataType(typeof(AdvisorTroopType))] public AdvisorTroopType TroopType { get; set; }
    [Range(1, 2)] public int Builders { get; set; } = 1;
    public DateTime? BuilderReadyUtc { get; set; }
    public DateTime? SecondBuilderReadyUtc { get; set; }
    public DateTime? DeadlineUtc { get; set; }
}

public sealed record AdvisorGoalStage(string Label, DateTimeOffset? Starts, DateTimeOffset? Ends, bool InProgress);

public sealed record AdvisorGoalPlan(
    string Advice, AdvisorGoalStage[] Stages, AdvisorShortfall[] Shortfalls, DateTimeOffset? Finish = null, string? DeadlineStatus = null)
{
    private readonly record struct Upgrade(AdvisorBuilding Building, int Level)
    {
        public string Label => AdvisorText.Level(AdvisorGameData.Label(Building), Level);
    }

    internal static AdvisorGoalPlan? Build(AdvisorAccount account, DateTimeOffset now, AdvisorGameData data)
    {
        if (account.UpgradeGoal is not { Target: not AdvisorGoalTarget.None } goal)
            return null;

        if (data.TownCenterFloor() is not { } floor || data.TownCenterCeiling() is not { } ceiling)
            return new(AdvisorText.Get("Advisor.Goal.NoCostData"), [], []);

        if (account.TownCenter is not { } townCenter || townCenter < floor || townCenter > ceiling)
            return new(AdvisorText.Get("Advisor.Goal.EnterTownCenter"), [], []);

        var targetLevel = goal.Target is AdvisorGoalTarget.T9 or AdvisorGoalTarget.TownCenter26 ? 26 : 30;
        var finalBuilding = goal.Target is AdvisorGoalTarget.TownCenter26 or AdvisorGoalTarget.TownCenter30
            ? AdvisorBuilding.TownCenter
            : goal.TroopType switch
            {
                AdvisorTroopType.Infantry => AdvisorBuilding.Barracks,
                AdvisorTroopType.Cavalry => AdvisorBuilding.Stable,
                _ => AdvisorBuilding.Range,
            };

        var active = account.UpgradeTarget == account.TownCenter + 1
            ? new Upgrade(AdvisorBuilding.TownCenter, account.UpgradeTarget.Value)
            : (Upgrade?)null;
        var activeEnd = AdvisorPlan.AsUtc(account.UpgradeEndsUtc);
        var jobs = new Dictionary<Upgrade, List<Upgrade>>();
        var missing = new HashSet<AdvisorBuilding>();
        var noData = false;
        Add(new Upgrade(finalBuilding, targetLevel));
        if (missing.Count > 0)
            return new(AdvisorText.Format("Advisor.Goal.EnterLevels", AdvisorText.List(missing.Select(AdvisorGameData.Label))), [], []);
        if (jobs.Count == 0)
            return new(AdvisorText.Get("Advisor.Goal.AlreadyMet"), [], [], now);

        // Every upgrade on the route needs a cost row; a gap in the tables means the plan cannot be timed, and it says so.
        if (noData || jobs.Keys.Any(job => data.Cost(job.Building, job.Level) is not { IsComplete: true }))
            return new(AdvisorText.Get("Advisor.Goal.NoCostData"), [], []);

        if (active is not null && (activeEnd is null || activeEnd <= now))
            return new(AdvisorText.Get("Advisor.Goal.UpdateActive"),
                jobs.Keys.Select(job => new AdvisorGoalStage(job.Label, null, null, job == active)).ToArray(), []);

        var lanes = new[] { Ready(goal.BuilderReadyUtc), Ready(goal.SecondBuilderReadyUtc) };
        var laneCount = Math.Clamp(goal.Builders, 1, 2);
        var stages = new List<AdvisorGoalStage>();
        var ends = new Dictionary<Upgrade, DateTimeOffset>();
        if (active is { } underway)
        {
            if (jobs.ContainsKey(underway))
            {
                ends.Add(underway, activeEnd!.Value);
                stages.Add(new(underway.Label, null, activeEnd, true));
            }

            if (activeEnd is { } knownEnd && knownEnd > lanes[0])
                lanes[0] = knownEnd;
        }

        Upgrade? firstBuild = null;
        while (ends.Count < jobs.Count)
        {
            var lane = laneCount == 2 && lanes[1] < lanes[0] ? 1 : 0;
            var next = jobs.Where(job => !ends.ContainsKey(job.Key) && job.Value.All(ends.ContainsKey))
                .Select(job => (Job: job.Key, Starts: job.Value.Aggregate(lanes[lane], (start, dep) => ends[dep] > start ? ends[dep] : start)))
                .OrderBy(job => job.Starts)
                .ThenByDescending(job => data.Cost(job.Job.Building, job.Job.Level)!.BaseSeconds)
                .First();
            var rule = data.Cost(next.Job.Building, next.Job.Level)!;
            var multiplier = 1 + Math.Max(0m, account.ConstructionSpeed ?? 0m) / 100;
            var duration = TimeSpan.FromSeconds((double)decimal.Ceiling(rule.BaseSeconds / multiplier));
            if (DateTimeOffset.MaxValue - next.Starts < duration)
                return new(AdvisorText.Get("Advisor.Goal.Unrealistic"), [], []);

            var finish = next.Starts + duration;
            lanes[lane] = finish;
            ends.Add(next.Job, finish);
            stages.Add(new(next.Job.Label, next.Starts, finish, false));
            firstBuild ??= next.Job;
        }

        var finishAt = ends.Values.Max();
        var deadline = AdvisorPlan.AsUtc(goal.DeadlineUtc)
            ?? (account.Promotion is { ScoringConfirmed: true } quote ? AdvisorPlan.AsUtc(quote.StartsUtc) : null);
        var deadlineStatus = deadline is { } end
            ? AdvisorText.Format(finishAt <= end ? "Advisor.Goal.ByDeadline" : "Advisor.Goal.AfterDeadline", AdvisorText.When(end))
            : null;
        var nextStage = stages.FirstOrDefault(stage => !stage.InProgress);
        var advice = nextStage is null
            ? AdvisorText.Get("Advisor.Goal.LetFinish")
            : nextStage.Starts == now
                ? AdvisorText.Format("Advisor.Goal.CheckQuote", nextStage.Label)
                : AdvisorText.Format("Advisor.Goal.PrepareFor", nextStage.Label, AdvisorText.When(nextStage.Starts!.Value));
        return new(advice, stages.ToArray(), firstBuild is { } first ? Gaps(first) : [], finishAt, deadlineStatus);

        DateTimeOffset Ready(DateTime? value) => AdvisorPlan.AsUtc(value) is { } at && at > now ? at : now;

        bool Add(Upgrade job)
        {
            if (jobs.ContainsKey(job))
                return true;

            var current = job.Building switch
            {
                AdvisorBuilding.TownCenter => account.TownCenter,
                AdvisorBuilding.Embassy => account.Embassy,
                AdvisorBuilding.Barracks => account.Barracks,
                AdvisorBuilding.Range => account.Range,
                AdvisorBuilding.Stable => account.Stable,
                _ => account.Academy,
            };
            if (current is null)
            {
                missing.Add(job.Building);
                return false;
            }

            if (current >= job.Level)
                return false;

            var deps = new List<Upgrade>();
            if (job != active)
            {
                Require(job.Building, job.Level - 1);
                if (job.Building == AdvisorBuilding.TownCenter)
                {
                    Require(AdvisorBuilding.Embassy, job.Level - 1);
                    if (data.TownCenterPrerequisite(job.Level) is { } prerequisite)
                        Require(prerequisite, job.Level - 1);
                    else
                        noData = true;
                }
                else if (job.Level > account.TownCenter)
                    Require(AdvisorBuilding.TownCenter, job.Level);
            }

            jobs.Add(job, deps);
            return true;

            void Require(AdvisorBuilding building, int level)
            {
                var dependency = new Upgrade(building, level);
                if (Add(dependency))
                    deps.Add(dependency);
            }
        }

        AdvisorShortfall[] Gaps(Upgrade job)
        {
            var cost = data.Cost(job.Building, job.Level)!;
            return
            [
                new(AdvisorText.Get("Advisor.Resource.Bread"), Gap(cost.Bread!.Value, account.Bread, account.BreadInChests)),
                new(AdvisorText.Get("Advisor.Resource.Wood"), Gap(cost.Wood!.Value, account.Wood, account.WoodInChests)),
                new(AdvisorText.Get("Advisor.Resource.Stone"), Gap(cost.Stone!.Value, account.Stone, account.StoneInChests)),
                new(AdvisorText.Get("Advisor.Resource.Iron"), Gap(cost.Iron!.Value, account.Iron, account.IronInChests)),
            ];
        }
    }

    private static long? Gap(long cost, long? stock, long? chests) =>
        cost == 0 ? 0 : stock is { } amount ? Math.Max(0, cost - amount - (chests ?? 0)) : null;
}

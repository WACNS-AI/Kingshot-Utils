using System.Globalization;
using Kingshot_Utils.MightPulse.Dtos;

namespace Kingshot_Utils.Features.Advisor;

public sealed record AdvisorStep(string Label, bool Done);
public sealed record AdvisorShortfall(string Resource, long? Amount);
public sealed record AdvisorKingdomEvent(string Name, DateTimeOffset Starts, DateTimeOffset Ends, bool IsStale)
{
    public static AdvisorKingdomEvent? Next(KingdomEventsDto feed, DateTimeOffset now, bool stale)
    {
        return (feed.Categories ?? [])
            .Where(category => !string.Equals(category.Name, "Deals", StringComparison.OrdinalIgnoreCase))
            .SelectMany(category => category.Events ?? [])
            .Where(item => !string.IsNullOrWhiteSpace(item.Name)
                && item.BeginTs is >= 0 and <= 253402300799L
                && item.EndTs is >= 0 and <= 253402300799L
                && item.EndTs > item.BeginTs)
            .Select(item => new AdvisorKingdomEvent(
                item.Name!, DateTimeOffset.FromUnixTimeSeconds(item.BeginTs!.Value),
                DateTimeOffset.FromUnixTimeSeconds(item.EndTs!.Value), stale))
            .Where(item => item.Starts >= now)
            .OrderBy(item => item.Starts)
            .FirstOrDefault();
    }
}

public sealed record AdvisorPlan(string NextAction, AdvisorStep[] Steps, AdvisorShortfall[] Shortfalls, string? EventAction)
{
    public string? FollowUp { get; init; }
    public AdvisorPromotionPlan? Promotion { get; init; }
    public AdvisorGoalPlan? UpgradeGoal { get; init; }

    public static AdvisorPlan Build(AdvisorAccount account, DateTimeOffset now, AdvisorKingdomEvent? nextKingdomEvent = null)
    {
        var promotion = AdvisorPromotionPlan.Calculate(account, now);
        var goal = AdvisorGoalPlan.Build(account, now);
        var plan = BuildProgression(account, now) with { Promotion = promotion, UpgradeGoal = goal };
        if (goal is not null)
            plan = plan with { NextAction = goal.Advice };
        if (account.Priority == AdvisorPriority.EventRewards && promotion is { CanReachTarget: true, StartAt: { } start } && start <= now)
            return plan with { NextAction = promotion.Advice, FollowUp = plan.NextAction };

        var recommendation = AdvisorStrategy.Recommend(account, now, nextKingdomEvent);
        if (recommendation is null)
            return plan;

        return recommendation.Prioritize
            ? plan with { NextAction = recommendation.Action, FollowUp = plan.NextAction }
            : plan with { FollowUp = recommendation.Action };
    }

    // One line of guidance per KvK prep day, in order (Advisor.KvkStage.1 to 5 in the string table).
    private const int KvkStages = 5;

    private static AdvisorPlan BuildProgression(AdvisorAccount account, DateTimeOffset now)
    {
        if (account.TownCenter is null)
            return new(AdvisorText.Get("Advisor.Plan.EnterTownCenter"), [], [], EventAdvice(account, now));

        if (account.TownCenter is < 24 or > 26)
            return new(AdvisorText.Get("Advisor.Plan.OutsideChecklist"), [], [], EventAdvice(account, now));

        AdvisorStep[] steps =
        [
            new(Step(AdvisorBuilding.Range, 24), account.Range >= 24),
            new(Step(AdvisorBuilding.TownCenter, 25), account.TownCenter >= 25),
            new(Step(AdvisorBuilding.Embassy, 25), account.Embassy >= 25),
            new(Step(AdvisorBuilding.Range, 25), account.Range >= 25),
            new(Step(AdvisorBuilding.TownCenter, 26), account.TownCenter >= 26),
        ];
        AdvisorShortfall[] shortfalls =
        [
            new(AdvisorText.Get("Advisor.Resource.Bread"), Gap(100_000_000, account.Bread, account.BreadInChests)),
            new(AdvisorText.Get("Advisor.Resource.Wood"), Gap(100_000_000, account.Wood, account.WoodInChests)),
            new(AdvisorText.Get("Advisor.Resource.Stone"), Gap(21_000_000, account.Stone, account.StoneInChests)),
            new(AdvisorText.Get("Advisor.Resource.Iron"), Gap(5_200_000, account.Iron, account.IronInChests)),
        ];

        string next;
        if (account.TownCenter == 26)
            return new(AdvisorText.Get("Advisor.Plan.Tc26Done"), steps, [], EventAdvice(account, now));

        if (account.UpgradeTarget > account.TownCenter && AsUtc(account.UpgradeEndsUtc) <= now)
            next = AdvisorText.Get("Advisor.Plan.CheckTcFinished");
        else if (account.TownCenter == 24 && account.Range is null)
            next = AdvisorText.Get("Advisor.Plan.EnterRange");
        else if (account.TownCenter == 24 && account.Range < 24 && account.BuilderAvailable)
            next = AdvisorText.Get("Advisor.Plan.StartRange24");
        else if (account.UpgradeTarget > account.TownCenter)
            next = AdvisorText.Get("Advisor.Plan.LetTcRun");
        else if (account.TownCenter == 24)
            next = AdvisorText.Get("Advisor.Plan.StartTc25");
        else if (account.Embassy is null || account.Range is null)
            next = AdvisorText.Get("Advisor.Plan.EnterEmbassyRange");
        else if (account.Embassy < 25 || account.Range < 25)
            next = AdvisorText.Get("Advisor.Plan.Bring25");
        else if (shortfalls.Any(s => s.Amount is null or > 0))
            next = AdvisorText.Get("Advisor.Plan.GatherShortfall");
        else
            next = AdvisorText.Get("Advisor.Plan.ReadyTc26");

        return new(next, steps, shortfalls, EventAdvice(account, now));
    }

    private static string Step(AdvisorBuilding building, int level) => AdvisorText.Level(AdvisorUpgradeCatalog.Label(building), level);

    public static DateTimeOffset? AsUtc(DateTime? value) =>
        value is { } date ? new DateTimeOffset(DateTime.SpecifyKind(date, DateTimeKind.Utc)) : null;

    private static long? Gap(long cost, long? stock, long? chests) =>
        stock is { } amount ? Math.Max(0, cost - amount - (chests ?? 0)) : null;

    private static string? EventAdvice(AdvisorAccount account, DateTimeOffset now)
    {
        if (AsUtc(account.EventStartUtc) is not { } start)
            return null;

        if (AsUtc(account.EventEndUtc) <= now)
            return null;

        if (now < start)
            return AdvisorText.Get("Advisor.Event.Before");

        if (!account.IsKvkPrep)
            return account.EventEndUtc is null
                ? AdvisorText.Get("Advisor.Event.StillActive")
                : AdvisorText.Get("Advisor.Event.ActiveStage");

        var day = (now - start).TotalDays;
        return day < KvkStages ? AdvisorText.Get("Advisor.KvkStage." + ((int)day + 1).ToString(CultureInfo.InvariantCulture)) : null;
    }
}

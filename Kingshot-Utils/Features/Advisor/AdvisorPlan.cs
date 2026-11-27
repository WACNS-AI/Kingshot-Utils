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

    private static readonly string[] KvkStages =
    [
        "Construction — compare build speedups and eligible upgrades with your in-game scoring.",
        "Research — check which research upgrades and speedups score.",
        "Heroes and pets — check eligible shards and pet materials before spending.",
        "Troop training — check whether promotions score and use your highest unlocked tier.",
        "Gear and final points — compare eligible upgrades with the next reward milestone.",
    ];

    private static AdvisorPlan BuildProgression(AdvisorAccount account, DateTimeOffset now)
    {
        if (account.TownCenter is null)
            return new("Enter your Town Center level to see your next building step.", [], [], EventAdvice(account, now));

        if (account.TownCenter is < 24 or > 26)
            return new("Check the next Town Center requirements in game. This build checklist covers TC24 through TC26.", [], [], EventAdvice(account, now));

        AdvisorStep[] steps =
        [
            new("Range 24", account.Range >= 24),
            new("Town Center 25", account.TownCenter >= 25),
            new("Embassy 25", account.Embassy >= 25),
            new("Range 25", account.Range >= 25),
            new("Town Center 26", account.TownCenter >= 26),
        ];
        AdvisorShortfall[] shortfalls =
        [
            new("Bread", Gap(100_000_000, account.Bread, account.BreadInChests)),
            new("Wood", Gap(100_000_000, account.Wood, account.WoodInChests)),
            new("Stone", Gap(21_000_000, account.Stone, account.StoneInChests)),
            new("Iron", Gap(5_200_000, account.Iron, account.IronInChests)),
        ];

        string next;
        if (account.TownCenter == 26)
            return new("Town Center 26 is complete.", steps, [], EventAdvice(account, now));

        if (account.UpgradeTarget > account.TownCenter && AsUtc(account.UpgradeEndsUtc) <= now)
            next = "Check whether your Town Center upgrade finished, then update its level.";
        else if (account.TownCenter == 24 && account.Range is null)
            next = "Enter your Range level to see whether it needs an upgrade.";
        else if (account.TownCenter == 24 && account.Range < 24 && account.BuilderAvailable)
            next = "Check the Range 24 cost, gather the missing resources, and start it with your free builder.";
        else if (account.UpgradeTarget > account.TownCenter)
            next = "Let the Town Center upgrade run. Gather resources and keep gems and speedups for a specific event reward.";
        else if (account.TownCenter == 24)
            next = "Check the Town Center 25 prerequisites and start the upgrade when ready.";
        else if (account.Embassy is null || account.Range is null)
            next = "Enter your Embassy and Range levels to check the TC26 prerequisites.";
        else if (account.Embassy < 25 || account.Range < 25)
            next = "Bring Embassy and Range to level 25. Check their costs before reserving resources for TC26.";
        else if (shortfalls.Any(s => s.Amount is null or > 0))
            next = "Update your resource totals and gather the remaining TC26 shortfall.";
        else
            next = "Your recorded prerequisites and resources are ready. Check the in-game cost and start TC26.";

        return new(next, steps, shortfalls, EventAdvice(account, now));
    }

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
            return "Before the event, check your scoring and save eligible speedups and materials for the relevant stage.";

        if (!account.IsKvkPrep)
            return account.EventEndUtc is null
                ? "Check whether the event is still active and verify its scoring in game."
                : "Check the active stage and reward milestones in game before spending.";

        var day = (now - start).TotalDays;
        return day < KvkStages.Length ? KvkStages[(int)day] : null;
    }
}

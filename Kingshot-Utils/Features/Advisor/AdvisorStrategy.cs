using System.ComponentModel.DataAnnotations;

namespace Kingshot_Utils.Features.Advisor;

public enum AdvisorPriority
{
    Balanced,
    Progression,
    [Display(Name = "Event rewards")]
    EventRewards,
    [Display(Name = "KvK readiness")]
    KvkReadiness,
}

public enum AdvisorActivity
{
    [Display(Name = "Choose based on the event")]
    Automatic,
    Building,
    Research,
    [Display(Name = "Troop training and promotions")]
    Training,
    [Display(Name = "Heroes and pets")]
    HeroesAndPets,
    Gear,
}

internal static class AdvisorStrategy
{
    private static readonly AdvisorActivity[] KvkActivities =
    [
        AdvisorActivity.Building,
        AdvisorActivity.Research,
        AdvisorActivity.HeroesAndPets,
        AdvisorActivity.Training,
        AdvisorActivity.Gear,
    ];

    internal sealed record Recommendation(string Action, bool Prioritize);

    internal static Recommendation? Recommend(AdvisorAccount account, DateTimeOffset now, AdvisorKingdomEvent? next)
    {
        if (account.Priority == AdvisorPriority.Progression)
            return null;

        var prioritize = account.Priority is AdvisorPriority.EventRewards or AdvisorPriority.KvkReadiness;
        var start = AdvisorPlan.AsUtc(account.EventStartUtc);
        var end = AdvisorPlan.AsUtc(account.EventEndUtc);
        var kvk = account.IsKvkPrep;
        var confirmed = account.EventConfirmed;
        var eventName = account.EventName;
        if (start is null || end <= now || (kvk && (now - start.Value).TotalDays >= KvkActivities.Length))
        {
            if (next is null || account.Priority == AdvisorPriority.KvkReadiness)
                return prioritize ? new("Set the next event window from the in-game calendar so the advisor can plan when to spend.", false) : null;

            (start, end, eventName, kvk, confirmed) = (next.Starts, next.Ends, next.Name, false, false);
        }

        if (account.Priority == AdvisorPriority.KvkReadiness && !kvk)
            return new("Enter the next KvK prep start from the in-game calendar and keep speedups above your chosen reserves.", false);

        var name = kvk ? "KvK prep" : eventName ?? "the event";
        if ((start.Value - now).TotalHours > account.EventPlanningHours)
            return new($"Recheck {name} on {start:MMM d, HH:mm} UTC. Keep progressing until it enters your planning window.", false);

        if (!confirmed || (end is null && start <= now && !kvk))
            return new($"Confirm the dates and scoring for {name} in game before committing stock or speedups.", prioritize);

        if (start > now)
            return new($"Prepare for {name} at {start:MMM d, HH:mm} UTC. Gather resources and keep eligible upgrades or promotions for their scoring stage.", prioritize);

        var activity = kvk ? KvkActivities[(int)(now - start.Value).TotalDays] : account.ScoringActivity;
        return new(ActiveAction(account, name, activity, now), prioritize);
    }

    private static string ActiveAction(AdvisorAccount account, string name, AdvisorActivity activity, DateTimeOffset now) =>
        activity switch
        {
            AdvisorActivity.Building => BuildingAction(account, name, now),
            AdvisorActivity.Research => $"{name}: queue research that earns points and compare the reward with your speedup budget. "
                + Budget(account.ResearchMinutes, account.ResearchReserveMinutes, account),
            AdvisorActivity.Training => $"{name}: check whether troop promotions score before training new batches. "
                + TrainingAdvice(account) + " " + Budget(account.TrainingMinutes, account.TrainingReserveMinutes, account),
            AdvisorActivity.HeroesAndPets => $"{name}: compare eligible hero shards and pet materials against your next reward milestone.",
            AdvisorActivity.Gear => $"{name}: check which gear or charm materials earn points and use them on an upgrade you already need.",
            _ => $"{name}: enter the current scoring activity and check your next reward milestone before spending.",
        };

    private static string BuildingAction(AdvisorAccount account, string name, DateTimeOffset now)
    {
        var budget = Budget(account.ConstructionMinutes, account.ConstructionReserveMinutes, account);
        if (account.UpgradeTarget > account.TownCenter && AdvisorPlan.AsUtc(account.UpgradeEndsUtc) is { } finish && finish > now)
            return $"{name}: your Town Center build is due {finish:MMM d, HH:mm} UTC. Check whether finishing during this stage earns points. {budget}";

        return $"{name}: check whether starting or finishing a planned building upgrade earns points. {budget}";
    }

    private static string TrainingAdvice(AdvisorAccount account)
    {
        var belowTopTier = new[] { 0, 1, 2 }.Select(column => account.Troops
            .Select(tier => column == 0 ? tier.Infantry : column == 1 ? tier.Cavalry : tier.Archers)
            .Reverse().SkipWhile(count => count is null or 0).Skip(1).Sum(count => count ?? 0)).Sum();
        return belowTopTier > 0
            ? $"{belowTopTier:N0} recorded troops are below the highest tier you own for their type."
            : "Check your unlocked troop tiers and enter lower-tier counts to identify promotion candidates.";
    }

    private static string Budget(int? specific, int reserve, AdvisorAccount account)
    {
        if (specific is null && account.GeneralMinutes is null)
            return "Enter your speedup inventory to see what is available above your reserves.";

        var spendable = Math.Max(0, (specific ?? 0) - reserve)
            + Math.Max(0, (account.GeneralMinutes ?? 0) - account.GeneralReserveMinutes);
        return $"You have {spendable:N0} minutes recorded above your reserves.";
    }
}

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
    internal sealed record Recommendation(string Action, bool Prioritize);

    internal static Recommendation? Recommend(AdvisorAccount account, DateTimeOffset now, AdvisorKingdomEvent? next, AdvisorGameData data)
    {
        if (account.Priority == AdvisorPriority.Progression)
            return null;

        var prioritize = account.Priority is AdvisorPriority.EventRewards or AdvisorPriority.KvkReadiness;
        var start = AdvisorPlan.AsUtc(account.EventStartUtc);
        var end = AdvisorPlan.AsUtc(account.EventEndUtc);
        var kvk = account.IsKvkPrep;
        var confirmed = account.EventConfirmed;
        var eventName = account.EventName;
        if (start is null || end <= now || (kvk && (now - start.Value).TotalDays >= data.KvkWindowDays))
        {
            if (next is null || account.Priority == AdvisorPriority.KvkReadiness)
                return prioritize ? new(AdvisorText.Get("Advisor.Advice.SetWindow"), false) : null;

            (start, end, eventName, kvk, confirmed) = (next.Starts, next.Ends, next.Name, false, false);
        }

        if (account.Priority == AdvisorPriority.KvkReadiness && !kvk)
            return new(AdvisorText.Get("Advisor.Advice.EnterKvkStart"), false);

        var name = kvk ? AdvisorText.Get("Advisor.Advice.KvkPrep") : eventName ?? AdvisorText.Get("Advisor.Advice.TheEvent");
        if ((start.Value - now).TotalHours > account.EventPlanningHours)
            return new(AdvisorText.Format("Advisor.Advice.Recheck", name, AdvisorText.When(start.Value)), false);

        if (!confirmed || (end is null && start <= now && !kvk))
            return new(AdvisorText.Format("Advisor.Advice.Confirm", name), prioritize);

        if (start > now)
            return new(AdvisorText.Format("Advisor.Advice.Prepare", name, AdvisorText.When(start.Value)), prioritize);

        AdvisorActivity activity;
        if (kvk)
        {
            // A prep day the table does not hold has no advice; the other days keep theirs.
            if (data.KvkDay((int)(now - start.Value).TotalDays + 1) is not { } kvkDay)
                return null;
            activity = kvkDay.Activity;
        }
        else
        {
            activity = account.ScoringActivity;
        }

        return new(ActiveAction(account, name, activity, now), prioritize);
    }

    private static string ActiveAction(AdvisorAccount account, string name, AdvisorActivity activity, DateTimeOffset now) =>
        activity switch
        {
            AdvisorActivity.Building => BuildingAction(account, name, now),
            AdvisorActivity.Research => AdvisorText.Format(
                "Advisor.Advice.Research", name, Budget(account.ResearchMinutes, account.ResearchReserveMinutes, account)),
            AdvisorActivity.Training => AdvisorText.Format(
                "Advisor.Advice.Training", name, TrainingAdvice(account), Budget(account.TrainingMinutes, account.TrainingReserveMinutes, account)),
            AdvisorActivity.HeroesAndPets => AdvisorText.Format("Advisor.Advice.HeroesAndPets", name),
            AdvisorActivity.Gear => AdvisorText.Format("Advisor.Advice.Gear", name),
            _ => AdvisorText.Format("Advisor.Advice.OtherActivity", name),
        };

    private static string BuildingAction(AdvisorAccount account, string name, DateTimeOffset now)
    {
        var budget = Budget(account.ConstructionMinutes, account.ConstructionReserveMinutes, account);
        if (account.UpgradeTarget > account.TownCenter && AdvisorPlan.AsUtc(account.UpgradeEndsUtc) is { } finish && finish > now)
            return AdvisorText.Format("Advisor.Advice.BuildingDue", name, AdvisorText.When(finish), budget);

        return AdvisorText.Format("Advisor.Advice.Building", name, budget);
    }

    private static string TrainingAdvice(AdvisorAccount account)
    {
        var belowTopTier = new[] { 0, 1, 2 }.Select(column => account.Troops
            .Select(tier => column == 0 ? tier.Infantry : column == 1 ? tier.Cavalry : tier.Archers)
            .Reverse().SkipWhile(count => count is null or 0).Skip(1).Sum(count => count ?? 0)).Sum();
        return belowTopTier > 0
            ? AdvisorText.Format("Advisor.Advice.BelowTopTier", belowTopTier)
            : AdvisorText.Get("Advisor.Advice.CheckTiers");
    }

    private static string Budget(int? specific, int reserve, AdvisorAccount account)
    {
        if (specific is null && account.GeneralMinutes is null)
            return AdvisorText.Get("Advisor.Advice.EnterSpeedups");

        var spendable = Math.Max(0, (specific ?? 0) - reserve)
            + Math.Max(0, (account.GeneralMinutes ?? 0) - account.GeneralReserveMinutes);
        return AdvisorText.Format("Advisor.Advice.Spendable", spendable);
    }
}

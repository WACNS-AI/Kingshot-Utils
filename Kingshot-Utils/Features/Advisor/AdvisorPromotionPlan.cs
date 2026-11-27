using System.ComponentModel.DataAnnotations;

namespace Kingshot_Utils.Features.Advisor;

public enum AdvisorTroopType
{
    Infantry,
    Cavalry,
    Archers,
}

public sealed class AdvisorPromotionInput
{
    [EnumDataType(typeof(AdvisorTroopType))] public AdvisorTroopType TroopType { get; set; }
    [Range(1, 10)] public int? SourceTier { get; set; }
    [Range(2, 11)] public int? TargetTier { get; set; }
    [Range(1, 10_000_000)] public int? Count { get; set; }
    [Range(0, 1_000_000_000)] public int? Bread { get; set; }
    [Range(0, 1_000_000_000)] public int? Wood { get; set; }
    [Range(0, 1_000_000_000)] public int? Stone { get; set; }
    [Range(0, 1_000_000_000)] public int? Iron { get; set; }
    [Range(1, 10_000_000)] public int? DurationMinutes { get; set; }
    [Range(0, 1_000_000)] public int? PointsPerTroop { get; set; }
    [Range(0, 9_000_000_000_000)] public long? CurrentPoints { get; set; }
    [Range(1, 9_000_000_000_000)] public long? TargetPoints { get; set; }
    public DateTime? StartsUtc { get; set; }
    public DateTime? EndsUtc { get; set; }
    public bool ScoringConfirmed { get; set; }
}

public sealed record AdvisorPromotionPlan(
    string Advice, bool CanReachTarget = false, long? Points = null, long? PointsRemaining = null,
    int? SpeedupMinutes = null, int? MinutesAboveReserves = null, DateTimeOffset? StartAt = null,
    long? MinimumTroops = null)
{
    public static AdvisorPromotionPlan? Calculate(AdvisorAccount account, DateTimeOffset now)
    {
        var input = account.Promotion;
        if (input is null || (input.SourceTier is null && input.TargetTier is null && input.Count is null && input.TargetPoints is null))
            return null;

        if (input.SourceTier is not (>= 1 and <= 10) || input.TargetTier is not (>= 2 and <= 11)
            || input.TargetTier <= input.SourceTier || input.Count is not > 0 || input.DurationMinutes is not > 0)
            return new("Enter a valid source tier, higher target tier, batch size, and quoted promotion duration.");

        if (input.PointsPerTroop is null || input.CurrentPoints is null || input.TargetPoints is null)
            return new("Enter your current points, reward threshold, and points per promoted troop from the scoring screen.");

        var points = (long)input.Count.Value * input.PointsPerTroop.Value;
        var initialGap = Math.Max(0, input.TargetPoints.Value - input.CurrentPoints.Value);
        var remaining = Math.Max(0, initialGap - points);
        var minimum = input.PointsPerTroop is > 0 and var rate ? (initialGap + rate - 1) / rate : (long?)null;
        var result = new AdvisorPromotionPlan(
            "Check the promotion quote.", Points: points, PointsRemaining: remaining, MinimumTroops: minimum);

        if (initialGap == 0)
            return result with { Advice = "You already reached this reward. Save your promotions and speedups for another goal." };

        if (!input.ScoringConfirmed || AdvisorPlan.AsUtc(input.StartsUtc) is not { } start
            || AdvisorPlan.AsUtc(input.EndsUtc) is not { } end || end <= start)
            return result with { Advice = "Confirm that promotions score on completion and enter the exact scoring-stage window." };

        if (now >= end)
            return result with { Advice = "This scoring stage has ended. Save the batch for another event or a higher tier." };

        if (remaining > 0)
            return result with { Advice = $"This batch falls short by {remaining:N0} points. Save it unless another planned action covers the gap." };

        var units = account.Troops.ElementAtOrDefault(input.SourceTier.Value - 1);
        var owned = input.TroopType switch
        {
            AdvisorTroopType.Infantry => units?.Infantry,
            AdvisorTroopType.Cavalry => units?.Cavalry,
            AdvisorTroopType.Archers => units?.Archers,
            _ => null,
        };
        if (owned is null || owned < input.Count)
            return result with { Advice = "Update the source-tier troop count. The recorded roster does not cover this batch." };

        if (!CanAfford(input.Bread, account.Bread, account.BreadInChests)
            || !CanAfford(input.Wood, account.Wood, account.WoodInChests)
            || !CanAfford(input.Stone, account.Stone, account.StoneInChests)
            || !CanAfford(input.Iron, account.Iron, account.IronInChests))
            return result with { Advice = "Check all four quoted costs and available resources before committing this batch." };

        var begin = now < start ? start : now;
        // Leave one minute for submitting or claiming the batch before the stage closes.
        var available = Math.Max(0, Math.Floor((end - begin).TotalMinutes) - 1);
        var speedups = (int)Math.Max(0, input.DurationMinutes.Value - available);
        var aboveReserves = Math.Max(0, (account.TrainingMinutes ?? 0) - account.TrainingReserveMinutes)
            + Math.Max(0, (account.GeneralMinutes ?? 0) - account.GeneralReserveMinutes);

        result = result with { SpeedupMinutes = speedups, MinutesAboveReserves = aboveReserves, StartAt = begin };
        if (end - begin <= TimeSpan.FromMinutes(1) || speedups > aboveReserves)
            return result with { Advice = "Save this batch. It cannot finish inside the scoring window with the speedups above your reserves." };

        return result with
        {
            CanReachTarget = true,
            Advice = $"Promote {input.Count:N0} {input.TroopType.ToString().ToLowerInvariant()} from T{input.SourceTier} to T{input.TargetTier} "
                + $"at or after {begin:MMM d, HH:mm} UTC if the relevant training queue is free. "
                + (speedups == 0 ? "The batch fits without speedups." : $"Budget at least {speedups:N0} minutes of speedups."),
        };
    }

    private static bool CanAfford(int? cost, long? stock, long? chests) =>
        cost == 0 || (cost is > 0 && stock is { } amount && amount + (chests ?? 0) >= cost);
}

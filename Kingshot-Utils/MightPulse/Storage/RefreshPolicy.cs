namespace Kingshot_Utils.MightPulse.Storage;

/// <summary>What a plan allows: the data must be at least this old, and at most this many refreshes per hour.</summary>
public sealed record PlanLimits(int MinAgeMinutes, int PerHour);

public enum RefreshBlock
{
    NotAllowed,
    TooSoon,
    HourlyCapReached,
    NoApiKeyAvailable,
}

/// <summary>The verdict on one refresh request. <see cref="Wait"/> is set for <see cref="RefreshBlock.TooSoon"/>.</summary>
public sealed record RefreshDecision(bool Allowed, RefreshBlock? Reason, TimeSpan? Wait)
{
    public static RefreshDecision Yes { get; } = new(true, null, null);

    public static RefreshDecision No(RefreshBlock reason, TimeSpan? wait = null) => new(false, reason, wait);
}

/// <summary>The refresh rule: a resource may be refreshed once its data is older than the plan's minimum age and the hourly allowance is left.</summary>
public static class RefreshPolicy
{
    /// <summary>
    /// Order of checks: no API key, owner (no limits), feature not allowed, hourly cap, minimum age. A null
    /// <paramref name="dataTime"/> (no stored copy) is always old enough.
    /// </summary>
    public static RefreshDecision Decide(
        DateTimeOffset now,
        DateTimeOffset? dataTime,
        PlanLimits limits,
        int refreshesInLastHour,
        bool isOwner,
        bool featureAllowed,
        bool keyAvailable
    )
    {
        if (!keyAvailable)
            return RefreshDecision.No(RefreshBlock.NoApiKeyAvailable);
        if (isOwner)
            return RefreshDecision.Yes;
        if (!featureAllowed)
            return RefreshDecision.No(RefreshBlock.NotAllowed);
        if (refreshesInLastHour >= limits.PerHour)
            return RefreshDecision.No(RefreshBlock.HourlyCapReached);

        if (dataTime is { } dt)
        {
            var minAge = TimeSpan.FromMinutes(limits.MinAgeMinutes);
            var age = now - dt;
            if (age < minAge)
                return RefreshDecision.No(RefreshBlock.TooSoon, minAge - age);
        }

        return RefreshDecision.Yes;
    }
}

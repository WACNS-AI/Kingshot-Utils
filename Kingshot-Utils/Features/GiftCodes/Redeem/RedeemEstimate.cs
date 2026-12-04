namespace Kingshot_Utils.Features.GiftCodes.Redeem;

/// <summary>The admin page's run-time estimate: what the connections can really do, not what they could do all at once.</summary>
public static class RedeemEstimate
{
    /// <summary>Seconds a call is assumed to take until some have been measured.</summary>
    public const double DefaultCallSeconds = 5;

    /// <summary>
    /// Calls a minute: the lower of what the ready exits allow and what the parallel calls allow at the measured call length.
    /// An exit is held for the whole call, so one exit does at most the owner's per-minute pace or 60 / call length, whichever
    /// is lower. Never below 1.
    /// </summary>
    public static int CallsPerMinute(int readyExits, int perMinute, int parallelCalls, double? averageCallSeconds)
    {
        var seconds = averageCallSeconds is > 0 ? averageCallSeconds.Value : DefaultCallSeconds;
        var byExits = (double)Math.Max(1, readyExits) * Math.Min(Math.Clamp(perMinute, 1, 60), 60 / seconds);
        var byParallel = Math.Clamp(parallelCalls, RedeemLimits.ParallelMin, RedeemLimits.ParallelMax) * 60 / seconds;
        return (int)Math.Max(1, Math.Floor(Math.Min(byExits, byParallel)));
    }

    /// <summary>Whole minutes (rounded up) to do <paramref name="pendingWork"/> calls; 0 when there is none.</summary>
    public static long Minutes(long pendingWork, int callsPerMinute) =>
        pendingWork <= 0 ? 0 : (pendingWork + Math.Max(1, callsPerMinute) - 1) / Math.Max(1, callsPerMinute);
}

namespace Kingshot_Utils.MightPulse;

/// <summary>
/// How long one page may wait for game data in total, however many resources it asks for. The first call in a request starts
/// the budget (stored on the request's own <c>HttpContext.Items</c>); every later call gets what is left, so three slow
/// resources share one wait instead of waiting three times. Time comes from the injected <see cref="TimeProvider"/>.
/// </summary>
public static class PageWaitBudget
{
    private static readonly object ItemKey = new();

    private sealed record Budget(DateTimeOffset Until);

    /// <summary>
    /// What is left of the request's budget: the first call stores <c>now + liveWaitSeconds</c> and later calls return the
    /// rest, never negative. With no request it is <see cref="TimeSpan.Zero"/>: background work has nothing to wait for.
    /// </summary>
    public static TimeSpan Remaining(HttpContext? http, int liveWaitSeconds, TimeProvider time)
    {
        if (http is null)
            return TimeSpan.Zero;

        var now = time.GetUtcNow();
        Budget budget;
        lock (http.Items) // a page may ask for several resources at once
        {
            if (http.Items.TryGetValue(ItemKey, out var stored) && stored is Budget existing)
                budget = existing;
            else
            {
                budget = new Budget(now + TimeSpan.FromSeconds(Math.Max(0, liveWaitSeconds)));
                http.Items[ItemKey] = budget;
            }
        }

        var left = budget.Until - now;
        return left > TimeSpan.Zero ? left : TimeSpan.Zero;
    }
}

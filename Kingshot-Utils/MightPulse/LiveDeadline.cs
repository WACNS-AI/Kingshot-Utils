namespace Kingshot_Utils.MightPulse;

/// <summary>
/// The moment a visitor's fetch must be over by, on this async flow. A fetch run inside <see cref="Use"/> gives the website
/// read and every API attempt only the time left, and does not wait for MightPulse's queued update. Anything not wrapped has no
/// deadline and keeps its own limits (background work).
/// </summary>
public static class LiveDeadline
{
    private static readonly AsyncLocal<DateTimeOffset?> Current = new();

    public static DateTimeOffset? Now => Current.Value;

    /// <summary>Sets the deadline for every fetch made until the returned scope is disposed.</summary>
    public static IDisposable Use(DateTimeOffset until)
    {
        var previous = Current.Value;
        Current.Value = until;
        return new Scope(previous);
    }

    /// <summary>The time left: null when no deadline is set, <see cref="TimeSpan.Zero"/> once it has passed.</summary>
    public static TimeSpan? Remaining(TimeProvider time) =>
        Current.Value is { } until ? TimeSpan.FromTicks(Math.Max(0, (until - time.GetUtcNow()).Ticks)) : null;

    private sealed class Scope(DateTimeOffset? previous) : IDisposable
    {
        public void Dispose() => Current.Value = previous;
    }
}

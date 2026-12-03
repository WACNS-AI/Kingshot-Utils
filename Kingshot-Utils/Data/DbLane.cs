namespace Kingshot_Utils.Data;

public enum DbLaneKind
{
    Web,
    Background,
}

/// <summary>
/// Which connection pool the current async flow uses. Visitor pages are the default lane; background work enters the
/// background lane with <see cref="UseBackground"/> so that it can never use up the connections pages need.
/// </summary>
public static class DbLane
{
    private static readonly AsyncLocal<DbLaneKind?> Current = new();

    public static DbLaneKind Now => Current.Value ?? DbLaneKind.Web;

    /// <summary>Puts the current flow in the background lane until the returned scope is disposed.</summary>
    public static IDisposable UseBackground()
    {
        var previous = Current.Value;
        Current.Value = DbLaneKind.Background;
        return new Scope(previous);
    }

    /// <summary>
    /// Runs <paramref name="work"/> on its own execution flow in the background lane. The non-async starters need it
    /// (DataReset.StartAsync, BackgroundRefreshQueue.StartAsync): a scope opened in them would be set on the host's
    /// start-up flow. Loops use the same wrapper, so every background entry point follows one pattern and only the
    /// loop's own flow carries the lane.
    /// </summary>
    internal static Task RunInBackgroundAsync(Func<Task> work) =>
        Task.Run(async () =>
        {
            using var lane = UseBackground();
            await work().ConfigureAwait(false);
        });

    private sealed class Scope(DbLaneKind? previous) : IDisposable
    {
        public void Dispose() => Current.Value = previous;
    }
}

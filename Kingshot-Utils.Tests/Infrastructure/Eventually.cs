namespace Kingshot_Utils.Tests.Infrastructure;

/// <summary>
/// Waits for something a background task does ("the queue drained", "the store was told") by polling for the condition, not by
/// sleeping for a guessed time. The cap is only so a broken run fails instead of hanging; it is far above what a slow CI runner
/// needs, and a healthy run returns on the first polls.
/// </summary>
internal static class Eventually
{
    public static readonly TimeSpan Cap = TimeSpan.FromSeconds(30);

    /// <summary>Polls until <paramref name="condition"/> is true. Returns false if it still is not after <paramref name="cap"/>.</summary>
    public static async Task<bool> UntilAsync(Func<bool> condition, TimeSpan? cap = null) =>
        await UntilAsync(() => Task.FromResult(condition()), cap);

    /// <inheritdoc cref="UntilAsync(Func{bool}, TimeSpan?)"/>
    public static async Task<bool> UntilAsync(Func<Task<bool>> condition, TimeSpan? cap = null)
    {
        var start = TimeProvider.System.GetTimestamp();
        var limit = cap ?? Cap;
        while (!await condition())
        {
            if (TimeProvider.System.GetElapsedTime(start) > limit)
                return false;
            await Task.Delay(20);
        }

        return true;
    }
}

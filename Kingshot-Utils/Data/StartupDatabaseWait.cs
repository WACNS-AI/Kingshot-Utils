namespace Kingshot_Utils.Data;

/// <summary>
/// Waits at start-up until MySQL accepts a connection. After a server reboot Docker starts every container at once and
/// ignores <c>depends_on</c> (that only applies to <c>docker compose up</c>), so the app can come up a minute before the
/// database. Retries with a growing pause, logging each wait, and gives up (throws the last error) after the budget.
/// The budget is a configuration key, not an admin setting: the settings live in the database being waited for.
/// </summary>
public static class StartupDatabaseWait
{
    /// <summary>Seconds to wait for the database, in configuration (<c>Database__StartupWaitSeconds</c>). 0 means one try, no wait.</summary>
    public const string ConfigKey = "Database:StartupWaitSeconds";

    public static readonly TimeSpan DefaultMaxWait = TimeSpan.FromMinutes(3);
    public static readonly TimeSpan FirstPause = TimeSpan.FromSeconds(1);
    public static readonly TimeSpan LongestPause = TimeSpan.FromSeconds(10);

    public static TimeSpan MaxWaitFrom(IConfiguration config) =>
        config.GetValue<double?>(ConfigKey) is { } seconds && seconds >= 0 ? TimeSpan.FromSeconds(seconds) : DefaultMaxWait;

    /// <returns>The number of failed attempts before the database answered (0 when it was up at once).</returns>
    public static async Task<int> WaitAsync(
        IMySqlDb db,
        TimeSpan maxWait,
        ILogger? logger,
        TimeProvider? time = null,
        Func<TimeSpan, CancellationToken, Task>? delay = null,
        CancellationToken ct = default
    )
    {
        time ??= TimeProvider.System;
        delay ??= (pause, token) => Task.Delay(pause, time, token);
        var started = time.GetTimestamp();
        var pauseFor = FirstPause;
        for (var failed = 0; ; )
        {
            try
            {
                using var lane = DbLane.UseBackground();
                await using var conn = await db.OpenAsync(false, ct);
                if (failed > 0)
                    logger?.LogInformation("The database answered after {Failed} failed attempts; continuing start-up", failed);
                return failed;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                failed++;
                var left = maxWait - time.GetElapsedTime(started);
                if (left <= TimeSpan.Zero)
                {
                    logger?.LogCritical("The database did not answer within {Seconds:N0} s ({Failed} attempts); giving up", maxWait.TotalSeconds, failed);
                    throw;
                }

                var pause = pauseFor < left ? pauseFor : left;
                logger?.LogWarning(
                    "The database is not reachable yet ({Reason}); attempt {Failed} failed, trying again in {Pause:N0} s ({Left:N0} s left)",
                    ex.GetType().Name,
                    failed,
                    pause.TotalSeconds,
                    left.TotalSeconds
                );
                await delay(pause, ct);
                pauseFor = TimeSpan.FromTicks(Math.Min(pauseFor.Ticks * 2, LongestPause.Ticks));
            }
        }
    }
}

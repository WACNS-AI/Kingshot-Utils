using Kingshot_Utils.Data;

namespace Kingshot_Utils.Admin;

/// <summary>
/// Per-IP brute-force guard for the owner login: 5 failures lock that IP out for 5 minutes; failures while locked are
/// ignored, and the count starts over once a lock lapses. Counts live in <c>login_failures</c>, so the limit holds across
/// every node sharing the database. A database error never locks anyone out (the login itself still checks the password).
/// </summary>
public sealed class LoginThrottle(IMySqlDb db, TimeProvider time, ILogger<LoginThrottle>? logger = null)
{
    public const int MaxFailures = 5;
    public static readonly TimeSpan LockDuration = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan KeepRows = TimeSpan.FromDays(1);
    private long _lastPruneTicks;

    public async Task<bool> IsLockedOutAsync(string ip, CancellationToken ct)
    {
        try
        {
            var now = time.GetUtcNow().UtcDateTime;
            return await db.ExecuteScalarAsync<long?>("SELECT locked_until > @now FROM login_failures WHERE ip = @ip", new { ip, now }, ct)
                == 1;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogWarning(ex, "Reading the login throttle failed");
            return false;
        }
    }

    /// <summary>
    /// One atomic upsert. Columns update left to right in MySQL, so <c>failures</c> is decided from the old lock first,
    /// then <c>locked_until</c> reads the new count.
    /// </summary>
    public async Task RecordFailureAsync(string ip, CancellationToken ct)
    {
        try
        {
            var now = time.GetUtcNow().UtcDateTime;
            await db.ExecuteAsync(
                """
                INSERT INTO login_failures (ip, failures, locked_until, updated_utc)
                VALUES (@ip, 1, IF(1 >= @max, @until, NULL), @now)
                ON DUPLICATE KEY UPDATE
                    failures = CASE
                        WHEN locked_until IS NOT NULL AND locked_until > @now THEN failures
                        WHEN locked_until IS NOT NULL THEN 1
                        ELSE failures + 1 END,
                    locked_until = CASE
                        WHEN locked_until IS NOT NULL AND locked_until > @now THEN locked_until
                        WHEN failures >= @max THEN @until
                        ELSE NULL END,
                    updated_utc = @now
                """,
                new
                {
                    ip,
                    now,
                    max = MaxFailures,
                    until = now + LockDuration,
                },
                ct
            );
            await PruneAsync(now, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogWarning(ex, "Recording a login failure failed");
        }
    }

    public async Task ResetAsync(string ip, CancellationToken ct)
    {
        try
        {
            await db.ExecuteAsync("DELETE FROM login_failures WHERE ip = @ip", new { ip }, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogWarning(ex, "Clearing the login throttle failed");
        }
    }

    private async Task PruneAsync(DateTime now, CancellationToken ct)
    {
        var last = Interlocked.Read(ref _lastPruneTicks);
        if (now.Ticks - last < TimeSpan.FromHours(1).Ticks && now.Ticks >= last)
            return;
        if (Interlocked.CompareExchange(ref _lastPruneTicks, now.Ticks, last) != last)
            return;
        await db.ExecuteAsync("DELETE FROM login_failures WHERE updated_utc < @cutoff", new { cutoff = now - KeepRows }, ct);
    }
}

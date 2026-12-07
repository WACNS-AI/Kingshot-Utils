using Dapper;
using Kingshot_Utils.Data;

namespace Kingshot_Utils.Features.Plans;

/// <summary>
/// The rate multiplier of each user's plan, kept in memory so the rate limiter's partition function never waits on the database.
/// It holds one row per user with a non-expired <c>user_plans</c> assignment, and the default plan's value for everyone else.
/// A request that finds the copy older than <see cref="RefreshAfter"/> (or never loaded) starts one background reload; no request
/// waits for it. Plan changes call <see cref="Invalidate"/>, which reloads at once. Until the first load every user gets 100.
/// </summary>
public sealed class PlanRateSnapshot(IMySqlDb db, TimeProvider time, ILogger<PlanRateSnapshot> logger)
{
    public const int NeutralPercent = 100;
    public static readonly TimeSpan RefreshAfter = TimeSpan.FromSeconds(60);

    private sealed record Entry(int Percent, DateTime StartsUtc, DateTime? EndsUtc);

    private sealed record Loaded(int DefaultPercent, IReadOnlyDictionary<long, Entry> Users, DateTimeOffset LoadedAt);

    private volatile Loaded _loaded = new(NeutralPercent, new Dictionary<long, Entry>(), DateTimeOffset.MinValue);
    private long _version;
    private int _refreshing;

    /// <summary>The multiplier (percent) for a user: their assignment's, if it is in force now, else the default plan's.</summary>
    public int PercentFor(long userId)
    {
        var loaded = _loaded;
        if (time.GetUtcNow() - loaded.LoadedAt > RefreshAfter && Interlocked.CompareExchange(ref _refreshing, 1, 0) == 0)
            _ = RefreshAsync();
        var now = time.GetUtcNow().UtcDateTime;
        return loaded.Users.TryGetValue(userId, out var e) && e.StartsUtc <= now && (e.EndsUtc is null || e.EndsUtc > now)
            ? e.Percent
            : loaded.DefaultPercent;
    }

    /// <summary>A plan or an assignment changed: reload now (in the background) instead of waiting for the next minute.</summary>
    public void Invalidate()
    {
        Interlocked.Increment(ref _version);
        // A reload already running started before this change; its stamp is dropped by the version check, so the next request reloads.
        if (Interlocked.CompareExchange(ref _refreshing, 1, 0) == 0)
            _ = RefreshAsync();
    }

    /// <summary>Sets the copy directly, as if just loaded (tests of code that reads the snapshot).</summary>
    internal void Seed(int defaultPercent, params (long UserId, int Percent, DateTime StartsUtc, DateTime? EndsUtc)[] users) =>
        _loaded = new Loaded(defaultPercent, users.ToDictionary(u => u.UserId, u => new Entry(u.Percent, u.StartsUtc, u.EndsUtc)), time.GetUtcNow());

    /// <summary>Loads now and waits (start-up and tests).</summary>
    public async Task RefreshNowAsync(CancellationToken ct = default)
    {
        var before = Volatile.Read(ref _version);
        var now = time.GetUtcNow();
        var rows = await db.QueryAsync<Row>(
            "SELECT up.user_id AS UserId, p.rate_multiplier_percent AS Percent, up.starts_utc AS StartsUtc, up.ends_utc AS EndsUtc "
                + "FROM user_plans up JOIN plans p ON p.id = up.plan_id WHERE up.ends_utc IS NULL OR up.ends_utc > @now",
            new { now = now.UtcDateTime },
            ct: ct
        );
        var def = await db.QuerySingleOrDefaultAsync<int?>(
            "SELECT rate_multiplier_percent FROM plans WHERE is_default = 1 ORDER BY id LIMIT 1",
            null,
            ct: ct
        );
        var users = rows.ToDictionary(r => r.UserId, r => new Entry(r.Percent, r.StartsUtc, r.EndsUtc));
        // A change that landed while this read ran is newer than what it returned: keep the load time old so the next request reloads.
        var stamp = Volatile.Read(ref _version) == before ? now : DateTimeOffset.MinValue;
        _loaded = new Loaded(def ?? NeutralPercent, users, stamp);
    }

    private async Task RefreshAsync()
    {
        try
        {
            await RefreshNowAsync();
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Plan rate multipliers could not be read; the last values stay in force");
            _loaded = _loaded with { LoadedAt = time.GetUtcNow() }; // retry after RefreshAfter, not on every request
        }
        finally
        {
            Interlocked.Exchange(ref _refreshing, 0);
        }
    }

    private sealed record Row(long UserId, int Percent, DateTime StartsUtc, DateTime? EndsUtc);
}

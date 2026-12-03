using System.Collections.Concurrent;
using System.Text;
using Dapper;
using Kingshot_Utils.Data;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.MightPulse.Storage;

public enum ViewTier
{
    Hot,
    Warm,
    Cold,
}

/// <summary>
/// Counts views of stored resources per hour (<c>resource_views</c>) and turns them into a refresh age: popular copies
/// (<see cref="SiteSettings.RefreshHotViews"/> views in 24 hours) are refreshed after <see cref="SiteSettings.RefreshHotMinutes"/>,
/// copies viewed more than once in <see cref="SiteSettings.RefreshWarmDays"/> after <see cref="SiteSettings.RefreshWarmHours"/>,
/// the rest after <see cref="SiteSettings.AutoRefreshAgeHours"/> (0: never). Views are counted in memory and written every
/// few seconds, so a page view costs no database write.
/// </summary>
public sealed class ResourceViews(IMySqlDb db, TimeProvider time, ILogger<ResourceViews>? logger = null) : BackgroundService
{
    private static readonly TimeSpan FlushEvery = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan PruneEvery = TimeSpan.FromHours(1);

    /// <summary>Rows older than this are deleted (the warm window is at most 90 days).</summary>
    public static readonly TimeSpan Keep = TimeSpan.FromDays(91);

    private ConcurrentDictionary<(string Key, DateTime Hour), int> _pending = new();
    private readonly SemaphoreSlim _flushGate = new(1, 1);
    private DateTime _lastPrune = DateTime.MinValue;

    private static DateTime HourOf(DateTimeOffset t)
    {
        var u = t.UtcDateTime;
        return new DateTime(u.Year, u.Month, u.Day, u.Hour, 0, 0, DateTimeKind.Utc);
    }

    public void Record(string key)
    {
        if (_pending.Count > 50_000)
            return; // the database is behind; popularity is a hint, not a ledger
        _pending.AddOrUpdate((key, HourOf(time.GetUtcNow())), 1, (_, n) => n + 1);
    }

    /// <summary>The popularity of <paramref name="key"/>, counting views not yet written.</summary>
    public async Task<ViewTier> TierAsync(string key, SiteSettings s, CancellationToken ct = default)
    {
        var now = time.GetUtcNow();
        var dayAgo = HourOf(now.AddHours(-23));
        var warmFrom = HourOf(now.AddDays(-Math.Clamp(s.RefreshWarmDays, 1, 90)));
        var row =
            await db.QuerySingleOrDefaultAsync<CountsRow>(
                    "SELECT COALESCE(SUM(CASE WHEN hour_utc >= @dayAgo THEN views ELSE 0 END), 0) AS Day, COALESCE(SUM(views), 0) AS Warm "
                        + "FROM resource_views WHERE resource_key = @key AND hour_utc >= @warmFrom",
                    new
                    {
                        key,
                        dayAgo,
                        warmFrom,
                    },
                    readOnly: false,
                    ct: ct
                )
                .ConfigureAwait(false)
            ?? new CountsRow();
        long day = (long)row.Day,
            warm = (long)row.Warm;
        foreach (var ((k, hour), n) in _pending)
        {
            if (!string.Equals(k, key, StringComparison.Ordinal))
                continue;
            if (hour >= dayAgo)
                day += n;
            if (hour >= warmFrom)
                warm += n;
        }

        return day >= Math.Max(1, s.RefreshHotViews) ? ViewTier.Hot
            : warm >= 2 ? ViewTier.Warm
            : ViewTier.Cold;
    }

    /// <summary>How old a copy of this tier may get before a view refreshes it; null never refreshes it.</summary>
    public static TimeSpan? MaxAge(ViewTier tier, SiteSettings s) =>
        tier switch
        {
            ViewTier.Hot => TimeSpan.FromMinutes(Math.Max(1, s.RefreshHotMinutes)),
            ViewTier.Warm => TimeSpan.FromHours(Math.Max(1, s.RefreshWarmHours)),
            _ => s.AutoRefreshAgeHours > 0 ? TimeSpan.FromHours(s.AutoRefreshAgeHours) : null,
        };

    protected override Task ExecuteAsync(CancellationToken stoppingToken) => DbLane.RunInBackgroundAsync(() => FlushLoopAsync(stoppingToken));

    private async Task FlushLoopAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(FlushEvery, time);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                try
                {
                    await FlushAsync(stoppingToken).ConfigureAwait(false);
                    await PruneIfDueAsync(stoppingToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                {
                    logger?.LogWarning(ex, "The view-count write failed; it will run again at the next tick");
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }

        await FlushAsync(CancellationToken.None).ConfigureAwait(false);
    }

    public async Task FlushAsync(CancellationToken ct = default)
    {
        await _flushGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var batch = Interlocked.Exchange(ref _pending, new ConcurrentDictionary<(string Key, DateTime Hour), int>()).ToList();
            foreach (var chunk in batch.Chunk(500))
            {
                var sql = new StringBuilder("INSERT INTO resource_views (resource_key, hour_utc, views) VALUES ");
                var args = new DynamicParameters();
                for (var i = 0; i < chunk.Length; i++)
                {
                    if (i > 0)
                        sql.Append(',');
                    sql.Append($"(@k{i},@h{i},@n{i})");
                    args.Add($"k{i}", chunk[i].Key.Key);
                    args.Add($"h{i}", chunk[i].Key.Hour);
                    args.Add($"n{i}", chunk[i].Value);
                }

                sql.Append(" AS new ON DUPLICATE KEY UPDATE views = resource_views.views + new.views");
                try
                {
                    await db.ExecuteAsync(sql.ToString(), args, CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    logger?.LogWarning(ex, "Saving {Count} view counts failed; they are dropped", chunk.Length);
                }
            }
        }
        finally
        {
            _flushGate.Release();
        }
    }

    private async Task PruneIfDueAsync(CancellationToken ct)
    {
        var now = time.GetUtcNow().UtcDateTime;
        if (now - _lastPrune < PruneEvery)
            return;
        _lastPrune = now;
        try
        {
            await db.ExecuteAsync("DELETE FROM resource_views WHERE hour_utc < @cutoff", new { cutoff = now - Keep }, ct)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogWarning(ex, "Pruning view counts failed");
        }
    }

    private sealed class CountsRow
    {
        public decimal Day { get; set; }
        public decimal Warm { get; set; }
    }
}

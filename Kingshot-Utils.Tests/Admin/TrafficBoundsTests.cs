using Kingshot_Utils.Data;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Kingshot_Utils.Traffic;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using MySqlConnector;

namespace Kingshot_Utils.Tests.Admin;

/// <summary>Forwards to the real database and counts the queries a summary runs.</summary>
internal sealed class CountingDb(IMySqlDb inner, Func<CancellationToken, Task>? beforeSingleQuery = null) : IMySqlDb
{
    public int Queries { get; private set; }

    /// <summary>Statements that read or count <c>request_log</c>: what a traffic page runs, without settings reads.</summary>
    public int TrafficQueries { get; private set; }

    private void Count(string sql)
    {
        Queries++;
        if (sql.Contains("request_log", StringComparison.Ordinal))
            TrafficQueries++;
    }

    public Task<int> ExecuteAsync(string sql, object? param = null, CancellationToken ct = default) => inner.ExecuteAsync(sql, param, ct);

    public Task<T?> ExecuteScalarAsync<T>(string sql, object? param = null, CancellationToken ct = default)
    {
        Count(sql);
        return inner.ExecuteScalarAsync<T>(sql, param, ct);
    }

    public Task<IReadOnlyList<T>> QueryAsync<T>(string sql, object? param = null, bool readOnly = false, CancellationToken ct = default)
    {
        Count(sql);
        return inner.QueryAsync<T>(sql, param, readOnly, ct);
    }

    public async Task<T?> QuerySingleOrDefaultAsync<T>(string sql, object? param = null, bool readOnly = false, CancellationToken ct = default)
    {
        Count(sql);
        if (beforeSingleQuery is not null)
            await beforeSingleQuery(ct);
        return await inner.QuerySingleOrDefaultAsync<T>(sql, param, readOnly, ct);
    }

    public Task InTransactionAsync(Func<MySqlConnection, MySqlTransaction, Task> work, CancellationToken ct = default) =>
        inner.InTransactionAsync(work, ct);

    public Task<MySqlConnection> OpenAsync(bool readOnly = false, CancellationToken ct = default) => inner.OpenAsync(readOnly, ct);
}

[Collection(TimingSensitive.Name)]
public class TrafficBoundsTests
{
    private static readonly IReadOnlySet<TrafficTopKind> NoTops = new HashSet<TrafficTopKind>();

    private static TrafficQuery Window(DateTime now) => new(now.AddHours(-1), now.AddHours(1));

    private static async Task Seed(SiteFactory f, int count, DateTime now)
    {
        var writer = f.Services.GetRequiredService<RequestLogWriter>();
        for (var i = 0; i < count; i++)
            writer.TryWrite(
                new RequestLogEntry(
                    now.AddSeconds(-i - 1),
                    "GET",
                    $"/page/{i % 7}",
                    null,
                    200,
                    5,
                    $"203.0.113.{i % 250}",
                    null,
                    null,
                    null,
                    "Mozilla/5.0 (Windows NT 10.0; Win64; x64) Chrome/131.0.0.0 Safari/537.36",
                    "desktop",
                    "Windows",
                    "Chrome",
                    false,
                    false,
                    null,
                    false,
                    null
                )
            );
        await writer.FlushAsync();
    }

    [Fact]
    public void Every_query_is_windowed_and_the_list_is_limited()
    {
        var q = new TrafficQuery(DateTime.UtcNow.AddHours(-1), DateTime.UtcNow.AddHours(1), Ip: "203.0.113.5", Status: "4xx", Path: "x");

        var sql = TrafficStats.BuildSql(q);

        Assert.Equal(14, sql.Count); // count, totals, series, 8 top-N lists, route report, ids, rows
        Assert.All(sql, s => Assert.Contains("utc >= @from AND utc < @to", s));
        Assert.All(sql, s => Assert.Contains("FROM request_log WHERE", s));
        var tops = sql.Where(s => s.Contains("GROUP BY Name", StringComparison.Ordinal)).ToList();
        Assert.Equal(8, tops.Count);
        Assert.All(tops, s => Assert.Contains("LIMIT 10", s));
        Assert.Single(sql, s => s.Contains("ORDER BY utc DESC, id DESC LIMIT @take", StringComparison.Ordinal));
        Assert.DoesNotContain(sql, s => s.Contains("OFFSET", StringComparison.Ordinal));
    }

    [Fact]
    public void Timeout_hint_goes_right_after_the_first_select()
    {
        Assert.Equal("SELECT /*+ MAX_EXECUTION_TIME(8000) */ a FROM t", TrafficStats.WithTimeout("SELECT a FROM t", 8));
    }

    [Fact]
    public async Task Rows_are_paged_in_sql()
    {
        using var f = new SiteFactory();
        var now = DateTime.UtcNow;
        await Seed(f, 120, now);
        var stats = f.Services.GetRequiredService<TrafficStats>();
        var q = Window(now) with { Size = 50 };

        var p1 = await stats.RowsAsync(q);
        Assert.Equal(50, p1.Rows.Count);
        Assert.Equal(120, p1.Total);
        Assert.True(p1.Rows.Zip(p1.Rows.Skip(1)).All(pair => pair.First.Utc >= pair.Second.Utc), "newest first");
        Assert.False(p1.HasNewer);
        Assert.True(p1.HasOlder);

        var p2 = await stats.RowsAsync(q with { Before = p1.OlderCursor });
        var p3 = await stats.RowsAsync(q with { Before = p2.OlderCursor });
        Assert.Equal(50, p2.Rows.Count);
        Assert.Equal(20, p3.Rows.Count);
        Assert.True(p3.HasNewer);
        Assert.False(p3.HasOlder);

        var ids = new[] { p1, p2, p3 }.SelectMany(r => r.Rows).Select(r => r.Id).ToList();
        Assert.Equal(120, ids.Distinct().Count());

        // A garbage cursor is the first page, not an error.
        var garbage = await stats.RowsAsync(q with { Before = "not-a-cursor" });
        Assert.Equal(p1.Rows.Select(r => r.Id), garbage.Rows.Select(r => r.Id));
    }

    [Fact]
    public async Task Summary_runs_only_the_requested_queries()
    {
        using var f = new SiteFactory();
        var settings = f.Services.GetRequiredService<ISiteSettingsService>();
        await settings.SaveAsync((await settings.GetAsync()) with { SummaryCacheSeconds = 0 });
        var db = new CountingDb(f.Services.GetRequiredService<IMySqlDb>());
        var stats = new TrafficStats(db, settings, new SummaryCache(TimeProvider.System), TimeProvider.System);
        var q = Window(DateTime.UtcNow);

        await stats.SummaryAsync(q, NoTops);
        Assert.Equal(2, db.Queries);

        var before = db.Queries;
        await stats.SummaryAsync(q, new HashSet<TrafficTopKind> { TrafficTopKind.Paths, TrafficTopKind.Ips });
        Assert.Equal(4, db.Queries - before);
    }

    [Fact]
    public async Task Summary_is_cached_for_the_configured_seconds()
    {
        using var f = new SiteFactory();
        var settings = f.Services.GetRequiredService<ISiteSettingsService>();
        await settings.SaveAsync((await settings.GetAsync()) with { SummaryCacheSeconds = 60 });
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var db = new CountingDb(f.Services.GetRequiredService<IMySqlDb>());
        var stats = new TrafficStats(db, settings, new SummaryCache(clock), clock);
        var q = Window(clock.GetUtcNow().UtcDateTime);
        var open = new HashSet<TrafficTopKind> { TrafficTopKind.Paths };

        await stats.SummaryAsync(q, open);
        var first = db.Queries;
        Assert.Equal(3, first);

        await stats.SummaryAsync(q, open);
        Assert.Equal(first, db.Queries);

        clock.Advance(TimeSpan.FromSeconds(61));
        await stats.SummaryAsync(q, open);
        Assert.Equal(first * 2, db.Queries);

        await settings.SaveAsync((await settings.GetAsync()) with { SummaryCacheSeconds = 0 });
        var uncachedFrom = db.Queries;
        await stats.SummaryAsync(q, open);
        await stats.SummaryAsync(q, open);
        Assert.Equal(6, db.Queries - uncachedFrom);
    }

    [Fact]
    public async Task Slow_summary_is_reported()
    {
        using var f = new SiteFactory();
        var settings = f.Services.GetRequiredService<ISiteSettingsService>();
        await settings.SaveAsync((await settings.GetAsync()) with { SummaryTimeoutSeconds = 1, SummaryCacheSeconds = 0 });
        var stats = f.Services.GetRequiredService<TrafficStats>();
        stats.SqlTransform = s =>
            s.Contains("AS Requests", StringComparison.Ordinal)
                ? "SELECT SLEEP(3) AS Requests, 0 AS UniqueIps, 0 AS Users, 0 AS ClientErrors, 0 AS ServerErrors, 0 AS AvgMs"
                : s;

        await Assert.ThrowsAsync<TrafficTooSlowException>(() => stats.SummaryAsync(Window(DateTime.UtcNow), NoTops));
    }

    [Fact]
    public async Task Time_limit_applies_per_query_not_to_the_whole_summary()
    {
        using var f = new SiteFactory();
        var settings = f.Services.GetRequiredService<ISiteSettingsService>();
        await settings.SaveAsync((await settings.GetAsync()) with { SummaryTimeoutSeconds = 3, SummaryCacheSeconds = 0 });
        var stats = f.Services.GetRequiredService<TrafficStats>();
        // Each query sleeps 0.8 s: five of them take about 4 s together, past the 3 s limit, yet each one keeps 2.2 s of
        // headroom under its own limit (a busy CI runner adds delay per query; half a second of headroom was not enough).
        stats.SqlTransform = s =>
            s.Contains("AS Requests", StringComparison.Ordinal)
            || s.Contains("AS Bucket", StringComparison.Ordinal)
            || s.Contains("AS Name", StringComparison.Ordinal)
                ? "SELECT SLEEP(0.8) AS Requests, 0 AS UniqueIps, 0 AS Users, 0 AS ClientErrors, 0 AS ServerErrors, 0 AS AvgMs"
                : s;
        var open = new HashSet<TrafficTopKind> { TrafficTopKind.Paths, TrafficTopKind.Ips, TrafficTopKind.Devices };

        var watch = System.Diagnostics.Stopwatch.StartNew();
        var summary = await stats.SummaryAsync(Window(DateTime.UtcNow), open);

        Assert.True(watch.Elapsed > TimeSpan.FromSeconds(3), $"expected the queries to add up past the limit, took {watch.Elapsed}");
        Assert.Equal(3, summary.Tops.Count);
    }

    [Fact]
    public async Task Cancelling_the_first_caller_leaves_the_shared_summary_running()
    {
        using var f = new SiteFactory();
        var settings = f.Services.GetRequiredService<ISiteSettingsService>();
        await settings.SaveAsync((await settings.GetAsync()) with { SummaryCacheSeconds = 60, SummaryTimeoutSeconds = 10 });
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var db = new CountingDb(f.Services.GetRequiredService<IMySqlDb>(), async ct =>
        {
            started.TrySetResult();
            await release.Task.WaitAsync(ct);
        });
        var stats = new TrafficStats(db, settings, new SummaryCache(TimeProvider.System), TimeProvider.System);
        var q = Window(DateTime.UtcNow);
        using var cancelled = new CancellationTokenSource();

        var first = stats.SummaryAsync(q, NoTops, cancelled.Token);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(30));
        var second = stats.SummaryAsync(q, NoTops);
        try
        {
            await cancelled.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first.WaitAsync(TimeSpan.FromSeconds(30)));
        }
        finally
        {
            release.TrySetResult();
        }

        await second;
        Assert.Equal(2, db.Queries);
    }

    [Fact]
    public async Task Caller_cancellation_is_not_reported_as_too_slow()
    {
        using var f = new SiteFactory();
        var stats = f.Services.GetRequiredService<TrafficStats>();
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        var ex = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            stats.SummaryAsync(Window(DateTime.UtcNow), NoTops, cancelled.Token)
        );
        Assert.IsNotType<TrafficTooSlowException>(ex);
    }
}

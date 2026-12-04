using Kingshot_Utils.Data;
using Kingshot_Utils.Features.Images;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Site;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Traffic;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using MySqlConnector;

namespace Kingshot_Utils.Tests.Jobs;

/// <summary>
/// The background writers run with BackgroundServiceExceptionBehavior.Ignore, so one escaped exception would stop one of them
/// for good. Each test makes a statement fail the way a database timeout does (a TaskCanceledException that is not shutdown)
/// and checks that the next write still happens.
/// </summary>
public class BackgroundWriterSurvivalTests
{
    private sealed class StubDb(Func<string, bool> failsOnce) : IMySqlDb
    {
        private readonly HashSet<string> _failed = [];
        private readonly List<string> _statements = [];

        public int Count(string prefix)
        {
            lock (_statements)
                return _statements.Count(s => s.StartsWith(prefix, StringComparison.Ordinal));
        }

        public Task<int> ExecuteAsync(string sql, object? param = null, CancellationToken ct = default)
        {
            lock (_statements)
            {
                _statements.Add(sql);
                if (failsOnce(sql) && _failed.Add(sql[..Math.Min(sql.Length, 20)]))
                    return Task.FromException<int>(new TaskCanceledException("timed out"));
            }

            return Task.FromResult(1);
        }

        public Task<T?> ExecuteScalarAsync<T>(string sql, object? param = null, CancellationToken ct = default) => throw new NotSupportedException();

        public Task<IReadOnlyList<T>> QueryAsync<T>(string sql, object? param = null, bool readOnly = false, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<T?> QuerySingleOrDefaultAsync<T>(string sql, object? param = null, bool readOnly = false, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task InTransactionAsync(Func<MySqlConnection, MySqlTransaction, Task> work, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<MySqlConnection> OpenAsync(bool readOnly = false, CancellationToken ct = default) => throw new NotSupportedException();
    }

    private sealed class FixedSettings : ISiteSettingsService
    {
        public Task<SiteSettings> GetAsync(CancellationToken ct = default) => Task.FromResult(new SiteSettings());

        public Task SaveAsync(SiteSettings settings, CancellationToken ct = default) => Task.CompletedTask;
    }

    /// <summary>Advances the fake clock until <paramref name="done"/> holds (a tick that lands before the timer is armed is simply repeated).</summary>
    private static async Task PumpAsync(FakeTimeProvider clock, TimeSpan step, Func<bool> done)
    {
        for (var i = 0; i < 500 && !done(); i++)
        {
            clock.Advance(step);
            await Task.Delay(10);
        }

        Assert.True(done(), "the writer did not write again after the failed run");
    }

    /// <summary>
    /// The prune (a DELETE) fails first; the writer must still flush what arrives afterwards. <paramref name="insert"/> is the
    /// start of its flush statement.
    /// </summary>
    private static async Task WriterSurvivesFailedPruneAsync(
        Func<IMySqlDb, FakeTimeProvider, BackgroundService> build,
        Action<BackgroundService> enqueue,
        string insert,
        StubDb db,
        FakeTimeProvider clock,
        TimeSpan flushEvery
    )
    {
        var writer = build(db, clock);
        await writer.StartAsync(CancellationToken.None);
        try
        {
            enqueue(writer);
            await PumpAsync(clock, flushEvery, () => db.Count("DELETE") >= 1 && db.Count(insert) >= 1);
            enqueue(writer);
            await PumpAsync(clock, flushEvery, () => db.Count(insert) >= 2);
        }
        finally
        {
            await writer.StopAsync(CancellationToken.None);
        }
    }

    private static readonly DateTimeOffset Start = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task ApiCallLog_keeps_writing_after_a_failed_prune()
    {
        var db = new StubDb(s => s.StartsWith("DELETE", StringComparison.Ordinal));
        var clock = new FakeTimeProvider(Start);
        var call = new ApiCall(clock.GetUtcNow().UtcDateTime, "test", "kingdom:1", "ok", null, null, null, null);
        await WriterSurvivesFailedPruneAsync(
            (d, c) => new ApiCallLog(d, new FixedSettings(), c, new SummaryCache(c)),
            w => ((ApiCallLog)w).Record(call),
            "INSERT INTO api_calls",
            db,
            clock,
            TimeSpan.FromSeconds(2)
        );
    }

    [Fact]
    public async Task SiteRequestLog_keeps_writing_after_a_failed_prune()
    {
        var db = new StubDb(s => s.StartsWith("DELETE", StringComparison.Ordinal));
        var clock = new FakeTimeProvider(Start);
        var request = new SiteRequest(0, Start.UtcDateTime, "test", "kingdom:1", "fetch", "GET", "https://x", "ua", "ok", 200, null, null, 0, 0, null, null, null, null, null);
        await WriterSurvivesFailedPruneAsync(
            (d, c) => new SiteRequestLog(d, new FixedSettings(), c),
            w => ((SiteRequestLog)w).Record(request),
            "INSERT INTO site_requests",
            db,
            clock,
            TimeSpan.FromSeconds(2)
        );
    }

    [Fact]
    public async Task RequestLogWriter_keeps_writing_after_a_failed_prune()
    {
        var db = new StubDb(s => s.StartsWith("DELETE", StringComparison.Ordinal));
        var clock = new FakeTimeProvider(Start);
        var entry = new RequestLogEntry(Start.UtcDateTime, "GET", "/", null, 200, 1, null, null, null, null, null, "desktop", null, null, false, false, null, false, null);
        await WriterSurvivesFailedPruneAsync(
            (d, c) => new RequestLogWriter(d, new FixedSettings(), c),
            w =>
            {
                var log = (RequestLogWriter)w;
                Assert.True(log.TryWrite(entry));
            },
            "INSERT INTO request_log",
            db,
            clock,
            TimeSpan.FromSeconds(2)
        );
    }

    [Fact]
    public async Task ResourceViews_keeps_writing_after_a_failed_prune()
    {
        var db = new StubDb(s => s.StartsWith("DELETE", StringComparison.Ordinal));
        var clock = new FakeTimeProvider(Start);
        await WriterSurvivesFailedPruneAsync(
            (d, c) => new ResourceViews(d, c),
            w => ((ResourceViews)w).Record("kingdom:1"),
            "INSERT INTO resource_views",
            db,
            clock,
            TimeSpan.FromSeconds(10)
        );
    }

    [Fact]
    public async Task ImageStore_keeps_recording_after_a_timed_out_write()
    {
        var db = new StubDb(s => s.StartsWith("INSERT IGNORE INTO images", StringComparison.Ordinal));
        var time = new FakeTimeProvider(Start);
        var snapshot = new SettingsSnapshot(new FixedSettings(), time, Microsoft.Extensions.Logging.Abstractions.NullLogger<SettingsSnapshot>.Instance);
        var store = new ImageStore(db, null!, new FixedSettings(), time, snapshot);
        await store.StartAsync(CancellationToken.None);
        try
        {
            Assert.NotNull(store.Local("https://example.test/a.png"));
            await WaitAsync(() => db.Count("INSERT IGNORE INTO images") >= 1);
            Assert.NotNull(store.Local("https://example.test/b.png"));
            await WaitAsync(() => db.Count("INSERT IGNORE INTO images") >= 2);
        }
        finally
        {
            await store.StopAsync(CancellationToken.None);
        }
    }

    private sealed class FailsOnceSettings : ISiteSettingsService
    {
        private int _calls;

        public Task<SiteSettings> GetAsync(CancellationToken ct = default) =>
            Interlocked.Increment(ref _calls) == 1
                ? Task.FromException<SiteSettings>(new TaskCanceledException("timed out"))
                : Task.FromResult(new SiteSettings());

        public Task SaveAsync(SiteSettings settings, CancellationToken ct = default) => Task.CompletedTask;
    }

    [Fact]
    public async Task DbLogWriter_keeps_writing_after_a_timed_out_settings_read()
    {
        // The first flush reads the settings and gets a TaskCanceledException that is not shutdown: that used to end the writer.
        var db = new StubDb(_ => false);
        var clock = new FakeTimeProvider(Start);
        var settings = new FailsOnceSettings();
        var queue = new Kingshot_Utils.Diagnostics.DbLogQueue();
        queue.MinLevel = LogLevel.Information;
        var writer = new Kingshot_Utils.Diagnostics.DbLogWriter(queue, db, settings, clock, new Kingshot_Utils.Diagnostics.ErrorLog(db, settings, clock));
        await writer.StartAsync(CancellationToken.None);
        try
        {
            Assert.True(queue.TryWrite(new Kingshot_Utils.Diagnostics.AppLogWrite(Start.UtcDateTime, "Warning", "test", null, "first", null, null, null)));
            await PumpAsync(clock, TimeSpan.FromSeconds(2), () => db.Count("INSERT INTO app_log") >= 1);
            Assert.True(queue.TryWrite(new Kingshot_Utils.Diagnostics.AppLogWrite(Start.UtcDateTime, "Warning", "test", null, "second", null, null, null)));
            await PumpAsync(clock, TimeSpan.FromSeconds(2), () => db.Count("INSERT INTO app_log") >= 2);
        }
        finally
        {
            await writer.StopAsync(CancellationToken.None);
        }
    }

    private static async Task WaitAsync(Func<bool> done)
    {
        for (var i = 0; i < 500 && !done(); i++)
            await Task.Delay(10);
        Assert.True(done(), "the store did not record again after the failed write");
    }
}

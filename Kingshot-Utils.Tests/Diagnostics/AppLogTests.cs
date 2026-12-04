using Kingshot_Utils.Paging;
using System.Diagnostics;
using System.Net;
using Kingshot_Utils.Diagnostics;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Kingshot_Utils.Tests.Diagnostics;

public class AppLogTests
{
    private static async Task<IReadOnlyList<AppLogEntry>> SearchAsync(SiteFactory f, string? text = null)
    {
        await f.Services.GetRequiredService<DbLogWriter>().FlushAsync();
        return (await f.Services.GetRequiredService<AppLogStore>().SearchAsync(null, null, null, text, KeysetRequest.FirstPage(50), CancellationToken.None)).Rows;
    }

    private static ILogger Logger(SiteFactory f, string category) =>
        f.Services.GetRequiredService<ILoggerFactory>().CreateLogger(category);

    [Fact]
    public async Task Warnings_and_errors_reach_app_log_with_the_trace_id()
    {
        using var f = new SiteFactory();
        using var activity = new Activity("test").Start();
        var trace = activity.TraceId.ToHexString();

        Logger(f, "Kingshot_Utils.Tests.Sample").LogWarning("Something odd about {Thing}", "kingdom 1241");
        Logger(f, "Kingshot_Utils.Tests.Sample").LogError(new InvalidOperationException("bad"), "It broke");
        await f.Services.GetRequiredService<DbLogWriter>().FlushAsync();

        var rows = await f.Services.GetRequiredService<AppLogStore>().ForTraceAsync(trace, CancellationToken.None);
        Assert.Equal(2, rows.Count);
        Assert.Equal("Warning", rows[0].Level);
        Assert.Equal("Kingshot_Utils.Tests.Sample", rows[0].Category);
        Assert.Equal("Something odd about kingdom 1241", rows[0].Message);
        Assert.Equal("Error", rows[1].Level);
        Assert.Contains("InvalidOperationException: bad", rows[1].Exception);
    }

    [Fact]
    public async Task Information_is_skipped_at_the_default_level_and_kept_when_lowered()
    {
        using var f = new SiteFactory();
        Logger(f, "Kingshot_Utils.Tests.Sample").LogInformation("quiet-one");
        Assert.Empty(await SearchAsync(f, "quiet-one"));

        var settings = f.Services.GetRequiredService<ISiteSettingsService>();
        await settings.SaveAsync((await settings.GetAsync()) with { AppLogMinLevel = "Information" });
        await f.Services.GetRequiredService<DbLogWriter>().FlushAsync(); // picks up the new level

        Logger(f, "Kingshot_Utils.Tests.Sample").LogInformation("loud-two");
        Assert.Single(await SearchAsync(f, "loud-two"));
    }

    [Fact]
    public async Task Database_logger_ignores_its_own_and_MySqlConnector_categories()
    {
        using var f = new SiteFactory();

        Logger(f, "Kingshot_Utils.Diagnostics.DbLogWriter").LogWarning("self-noise");
        Logger(f, "MySqlConnector.ConnectionPool").LogWarning("driver-noise");

        Assert.Empty(await SearchAsync(f, "noise"));
    }

    [Fact]
    public void Full_queue_drops_instead_of_blocking()
    {
        var queue = new DbLogQueue();
        var watch = Stopwatch.StartNew();
        for (var i = 0; i < DbLogQueue.Capacity + 1; i++)
            queue.TryWrite(new AppLogWrite(DateTime.UtcNow, "Warning", "c", null, "m", null, null, null));

        Assert.True(watch.ElapsedMilliseconds < 2000);
        Assert.Equal(DbLogQueue.Capacity, queue.Count);
    }

    [Fact]
    public async Task Logging_survives_a_database_outage()
    {
        using var f = new SiteFactory().ConfigureTestServices(s =>
            s.AddSingleton(sp => new DbLogWriter(
                sp.GetRequiredService<DbLogQueue>(),
                new FailingDb(),
                sp.GetRequiredService<ISiteSettingsService>(),
                TimeProvider.System,
                sp.GetRequiredService<ErrorLog>()
            ))
        );

        Logger(f, "Kingshot_Utils.Tests.Sample").LogError("while the database is down");
        await f.Services.GetRequiredService<DbLogWriter>().FlushAsync(); // must not throw

        Assert.Equal(HttpStatusCode.OK, (await f.CreateClient().GetAsync("/privacy")).StatusCode);
    }

    /// <summary>A database that refuses everything, counting the statements it was asked to run.</summary>
    private sealed class CountingDownDb : Kingshot_Utils.Data.IMySqlDb
    {
        public List<string> Statements { get; } = [];

        private Task<T> Fail<T>(string sql)
        {
            lock (Statements)
                Statements.Add(sql);
            return Task.FromException<T>(new InvalidOperationException("database is down"));
        }

        public Task<int> ExecuteAsync(string sql, object? param = null, CancellationToken ct = default) => Fail<int>(sql);

        public Task<T?> ExecuteScalarAsync<T>(string sql, object? param = null, CancellationToken ct = default) => Fail<T?>(sql);

        public Task<IReadOnlyList<T>> QueryAsync<T>(string sql, object? param = null, bool readOnly = false, CancellationToken ct = default) =>
            Fail<IReadOnlyList<T>>(sql);

        public Task<T?> QuerySingleOrDefaultAsync<T>(string sql, object? param = null, bool readOnly = false, CancellationToken ct = default) =>
            Fail<T?>(sql);

        public Task InTransactionAsync(
            Func<MySqlConnector.MySqlConnection, MySqlConnector.MySqlTransaction, Task> work,
            CancellationToken ct = default
        ) => Fail<int>("transaction");

        public Task<MySqlConnector.MySqlConnection> OpenAsync(bool readOnly = false, CancellationToken ct = default) =>
            Fail<MySqlConnector.MySqlConnection>("open");
    }

    [Fact]
    public async Task A_failed_batch_does_not_retry_each_error_one_by_one()
    {
        using var f = new SiteFactory();
        var settings = f.Services.GetRequiredService<ISiteSettingsService>();
        var down = new CountingDownDb();
        var queue = new DbLogQueue();
        var writer = new DbLogWriter(queue, down, settings, TimeProvider.System, new ErrorLog(down, settings, TimeProvider.System));
        for (var i = 0; i < 3; i++)
            queue.TryWrite(new AppLogWrite(DateTime.UtcNow, "Error", "Kingshot_Utils.Tests.Job", null, "failed", "x", null, null, new InvalidOperationException("x")));

        await writer.FlushAsync();

        Assert.Single(down.Statements, s => s.Contains("INSERT INTO app_log", StringComparison.Ordinal));
        Assert.DoesNotContain(down.Statements, s => s.Contains("INSERT INTO error_log", StringComparison.Ordinal));
        Assert.Equal(0, queue.Count);
    }

    [Fact]
    public async Task Background_exceptions_land_in_error_log()
    {
        using var f = new SiteFactory();
        const string category = "Kingshot_Utils.MightPulse.Storage.HomeRefreshJob";

        Logger(f, category).LogWarning(new InvalidOperationException("tick exploded"), "The home refresh tick failed");
        await f.Services.GetRequiredService<DbLogWriter>().FlushAsync();

        var (rows, _) = await f.Services.GetRequiredService<ErrorLog>().SearchAsync(null, "tick exploded", KeysetRequest.FirstPage(50), CancellationToken.None);
        var row = Assert.Single(rows);
        Assert.Equal(category, row.Source);
        Assert.Null(row.Path);
    }

    [Fact]
    public async Task Request_exceptions_are_not_recorded_twice()
    {
        using var f = new SiteFactory().ConfigureTestServices(s =>
            s.AddSingleton<Microsoft.AspNetCore.Hosting.IStartupFilter>(new FailingPagesStartupFilter("once-only"))
        );

        await f.CreateClient().GetAsync("/__test/boom");
        await f.Services.GetRequiredService<DbLogWriter>().FlushAsync();

        var (rows, _) = await f.Services.GetRequiredService<ErrorLog>().SearchAsync(null, "once-only", KeysetRequest.FirstPage(50), CancellationToken.None);
        Assert.Single(rows);
    }
}

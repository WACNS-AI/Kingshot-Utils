using System.Diagnostics;
using System.Text;
using System.Threading.Channels;
using Kingshot_Utils.Data;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Diagnostics;

/// <summary>One log event on its way to <c>app_log</c>.</summary>
public sealed record AppLogWrite(
    DateTime Utc,
    string Level,
    string Category,
    int? EventId,
    string Message,
    string? Exception,
    string? TraceId,
    string? SpanId,
    Exception? Error = null
);

/// <summary>
/// The hand-off between loggers and <see cref="DbLogWriter"/>. It has no dependencies, so the logging system can build
/// the provider before anything that itself logs (settings, the database) exists. Full means dropped, never blocked.
/// </summary>
public sealed class DbLogQueue
{
    public const int Capacity = 5_000;

    private readonly Channel<AppLogWrite> _channel = Channel.CreateBounded<AppLogWrite>(
        new BoundedChannelOptions(Capacity) { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true }
    );

    private volatile int _minLevel = (int)LogLevel.Warning;

    /// <summary>The lowest level written; <see cref="DbLogWriter"/> keeps it in line with the site settings.</summary>
    public LogLevel MinLevel
    {
        get => (LogLevel)_minLevel;
        set => _minLevel = (int)value;
    }

    public int Count => _channel.Reader.Count;

    public bool TryWrite(AppLogWrite entry) => _channel.Writer.TryWrite(entry);

    internal bool TryRead(out AppLogWrite entry) => _channel.Reader.TryRead(out entry!);
}

/// <summary>Logs warnings and errors (or the configured level) from every category to the database, except its own and the driver's.</summary>
public sealed class DbLoggerProvider(DbLogQueue queue) : ILoggerProvider
{
    private static readonly string[] Skipped = ["Kingshot_Utils.Diagnostics", "MySqlConnector"];

    public ILogger CreateLogger(string categoryName) =>
        Skipped.Any(s => categoryName.StartsWith(s, StringComparison.Ordinal)) ? NullLogger.Instance : new DbLogger(categoryName, queue);

    public void Dispose() { }

    private sealed class NullLogger : ILogger
    {
        public static readonly NullLogger Instance = new();

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => false;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter
        ) { }
    }

    private sealed class DbLogger(string category, DbLogQueue queue) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None && logLevel >= queue.MinLevel;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter
        )
        {
            if (!IsEnabled(logLevel))
                return;
            var activity = Activity.Current;
            var traceId = activity is null || activity.TraceId == default
                ? exception is null ? null : ActivityTraceId.CreateRandom().ToHexString()
                : activity.TraceId.ToHexString();
            queue.TryWrite(
                new AppLogWrite(
                    DateTime.UtcNow,
                    logLevel.ToString(),
                    category,
                    eventId.Id == 0 ? null : eventId.Id,
                    formatter(state, exception),
                    exception?.ToString(),
                    traceId,
                    activity is null || activity.SpanId == default ? null : activity.SpanId.ToHexString(),
                    exception
                )
            );
        }
    }
}

/// <summary>
/// Drains <see cref="DbLogQueue"/> into <c>app_log</c> every two seconds in multi-row inserts, follows
/// <see cref="SiteSettings.AppLogMinLevel"/>, prunes past <see cref="SiteSettings.AppLogRetentionDays"/> hourly, and copies
/// warnings and errors that carry an exception into <see cref="ErrorLog"/> (except the framework's own report of an
/// unhandled request exception, which the error middleware already recorded). Never throws.
/// </summary>
public sealed class DbLogWriter(DbLogQueue queue, IMySqlDb db, ISiteSettingsService settings, TimeProvider time, ErrorLog errors)
    : BackgroundService
{
    public const int BatchSize = 500;
    private const int MaxMessage = 2000;
    private const int MaxException = 8000;
    private static readonly TimeSpan FlushEvery = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan PruneEvery = TimeSpan.FromHours(1);

    /// <summary>Categories whose exceptions are request failures already in error_log.</summary>
    private static readonly string[] RequestFailureCategories = ["Microsoft.AspNetCore.Diagnostics", "Microsoft.AspNetCore.Server"];

    private readonly SemaphoreSlim _gate = new(1, 1);
    private DateTime _lastPrune = DateTime.MinValue;

    protected override Task ExecuteAsync(CancellationToken stoppingToken) => DbLane.RunInBackgroundAsync(() => WriteLoopAsync(stoppingToken));

    private async Task WriteLoopAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(FlushEvery, time);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                try
                {
                    await FlushAsync(stoppingToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                {
                    // Not through ILogger (that would feed this same writer); the next tick tries again.
                    Console.Error.WriteLine($"DbLogWriter: a flush failed ({ex.GetType().Name}: {ex.Message}); it will retry at the next tick");
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }

        await FlushAsync(CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>Refreshes the level from settings and saves everything queued so far. Safe to call from anywhere.</summary>
    public async Task FlushAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            SiteSettings? s = null;
            try
            {
                s = await settings.GetAsync(ct).ConfigureAwait(false);
                queue.MinLevel = Enum.TryParse<LogLevel>(s.AppLogMinLevel, true, out var level) ? level : LogLevel.Warning;
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { }

            var batch = new List<AppLogWrite>(BatchSize);
            while (queue.TryRead(out var entry))
            {
                batch.Add(entry);
                if (batch.Count == BatchSize)
                {
                    await WriteAsync(batch).ConfigureAwait(false);
                    batch.Clear();
                }
            }

            if (batch.Count > 0)
                await WriteAsync(batch).ConfigureAwait(false);
            if (s is not null)
                await PruneIfDueAsync(s).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task WriteAsync(List<AppLogWrite> batch)
    {
        try
        {
            var sql = new StringBuilder(
                "INSERT INTO app_log (utc, level, category, event_id, message, exception, trace_id, span_id) VALUES "
            );
            var args = new Dapper.DynamicParameters();
            for (var i = 0; i < batch.Count; i++)
            {
                var e = batch[i];
                if (i > 0)
                    sql.Append(',');
                sql.Append($"(@u{i},@l{i},@c{i},@e{i},@m{i},@x{i},@t{i},@s{i})");
                args.Add($"u{i}", e.Utc);
                args.Add($"l{i}", e.Level);
                args.Add($"c{i}", Cap(e.Category, 200));
                args.Add($"e{i}", e.EventId);
                args.Add($"m{i}", Cap(Redact.Text(e.Message), MaxMessage));
                args.Add($"x{i}", e.Exception is null ? null : Cap(Redact.Text(e.Exception), MaxException));
                args.Add($"t{i}", e.TraceId);
                args.Add($"s{i}", e.SpanId);
            }

            await db.ExecuteAsync(sql.ToString(), args, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // The console logger already printed these events. The database is down: copying each error into
            // error_log would wait out one connection timeout per entry and stall every later flush, so skip it.
            return;
        }

        foreach (var e in batch)
        {
            if (e.Error is null || RequestFailureCategories.Any(c => e.Category.StartsWith(c, StringComparison.Ordinal)))
                continue;
            await errors.RecordAsync(e.Error, e.TraceId ?? new string('0', 32), e.Category, null, CancellationToken.None).ConfigureAwait(false);
        }
    }

    private async Task PruneIfDueAsync(SiteSettings s)
    {
        var now = time.GetUtcNow().UtcDateTime;
        if (now - _lastPrune < PruneEvery)
            return;
        _lastPrune = now;
        if (s.AppLogRetentionDays <= 0)
            return;
        try
        {
            await db.ExecuteAsync(
                    "DELETE FROM app_log WHERE utc < @cutoff",
                    new { cutoff = now - TimeSpan.FromDays(s.AppLogRetentionDays) },
                    CancellationToken.None
                )
                .ConfigureAwait(false);
        }
        catch (Exception) { }
    }

    private static string Cap(string s, int max) => s.Length <= max ? s : s[..max];
}
